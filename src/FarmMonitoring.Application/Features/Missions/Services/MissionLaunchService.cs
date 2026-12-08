using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Missions;

public sealed class MissionLaunchService(IMissionRepository repository, FarmAccessService access,
    MissionLifecycle lifecycle, TimeProvider clock)
{
    private MissionLaunchResponse View(Mission m) => new(MissionLaunchRules.State(m, clock.GetUtcNow()),
        m.PlanRevision, m.ScheduledStartAt, MissionLaunchRules.ExpiresAt(m), m.LaunchReadyAt, m.LaunchApprovedAt, m.LaunchSession);

    public async Task<MissionLaunchResponse> GetAsync(int id, CancellationToken ct)
    {
        var m = await repository.FindAsync(id, false, ct) ?? throw new NotFoundException("Không tìm thấy nhiệm vụ.");
        await access.EnsureAsync(FarmResource.Mission, id, ct);
        return View(m);
    }

    public Task<MissionLaunchResponse> ApproveAsync(int id, ApproveMissionLaunchRequest request, int actor, CancellationToken ct) =>
        ApproveAsync(id, request, actor, null, ct);

    public async Task<MissionLaunchResponse> GetRetrievalAsync(int id, int retrieval, int actor, CancellationToken ct)
    {
        var mission = await repository.FindAsync(id, false, ct) ?? throw new NotFoundException("Không tìm thấy chuyến bay.");
        if (mission.RentalRetrievalId != retrieval || mission.CreatedByUserId != actor) throw AccessDeniedException.OutsideScope();
        return View(mission);
    }

    public Task<MissionLaunchResponse> ApproveRetrievalAsync(int id, int retrieval, ApproveMissionLaunchRequest request,
        int actor, CancellationToken ct) => ApproveAsync(id, request, actor, retrieval, ct);

    private Task<MissionLaunchResponse> ApproveAsync(int id, ApproveMissionLaunchRequest request, int actor,
        int? retrieval, CancellationToken ct) =>
        repository.InTransactionAsync(async () =>
        {
            var m = await repository.FindAsync(id, true, ct) ?? throw new NotFoundException("Không tìm thấy nhiệm vụ.");
            if (retrieval is null) await access.EnsureFarmAccessAsync(m.FarmId, ct);
            if (m.RentalRetrievalId != retrieval || m.CreatedByUserId != actor)
                throw new AccessDeniedException("Chỉ chủ nhiệm vụ mới được phê duyệt khởi hành.");
            if (m.Gateway is not { IsActive: true, GatewayType: GatewayTypes.Uav })
                throw new BusinessRuleException("Phê duyệt khởi hành cần bộ thu UAV đang hoạt động.");
            if (request.PlanRevision != m.PlanRevision || request.Session != m.LaunchSession)
                throw new ConflictException("Kế hoạch hoặc phiên của bộ thu đã thay đổi. Kiểm tra kế hoạch hiện tại và xác nhận lại.");
            if (!request.ConfirmAircraftReady || !request.ConfirmAreaClear)
                throw new ValidationException("Xác nhận máy bay đã sẵn sàng trên mặt đất và khu vực bay thông thoáng.");
            var now = clock.GetUtcNow();
            if (!MissionLaunchRules.RequiresGatewayConfirmation(m) || m.Status != MissionStatus.SCHEDULED ||
                m.ScheduledStartAt is null || now < m.ScheduledStartAt.Value.AddMinutes(-10) || now >= MissionLaunchRules.ExpiresAt(m))
                throw new ConflictException("Xác nhận trong vòng 10 phút trước giờ khởi hành theo lịch và trước khi hết thời hạn khởi hành.");
            if (MissionLaunchRules.State(m, now) is not ("AWAITING_CONFIRMATION" or "WAITING_FOR_TIME" or "READY_TO_START"))
                throw new ConflictException("Bộ thu phải báo đã tải kế hoạch mới nhất trước khi xác nhận.");
            m.LaunchApprovedAt = now;
            await lifecycle.ValidateRental(m, ct);
            lifecycle.Log(m, actor, null, "LAUNCH_APPROVED", "Đã xác nhận máy bay sẵn sàng và khu vực bay thông thoáng cho phiên hiện tại của bộ thu.");
            await repository.SaveAsync(ct);
            return View(m);
        }, ct);

    public Task<MissionLaunchResponse> DeviceAsync(int id, int gatewayId, int authenticatedGateway,
        MissionLaunchRequest request, bool consume, CancellationToken ct) => repository.InTransactionAsync(async () =>
        {
            if (gatewayId != authenticatedGateway) throw new AccessDeniedException("Danh tính bộ thu không khớp với đường dẫn.");
            if (request.Session is null || request.Session.Length != 32 || request.Session.Any(c => !Uri.IsHexDigit(c)))
                throw new ValidationException("Mã phiên khởi động phải gồm 32 ký tự thập lục phân.");
            var m = await repository.FindAsync(id, true, ct) ?? throw new NotFoundException("Không tìm thấy nhiệm vụ.");
            if (m.GatewayId != gatewayId) throw new AccessDeniedException("Bộ thu không được gán cho nhiệm vụ này.");
            if (m.UavId is int uavId) m.Uav = await repository.LockUavAsync(uavId, ct);
            if (await repository.LockGatewayAsync(gatewayId, ct) is not { IsActive: true, GatewayType: GatewayTypes.Uav })
                throw new AccessDeniedException("Cần một bộ thu UAV đang hoạt động.");
            if (m.ExecutionMode != MissionExecutionMode.UAV_FLIGHT) throw new ConflictException("Nhiệm vụ mặt đất không có phiên khởi hành UAV.");
            if (request.PlanRevision != m.PlanRevision) throw new ConflictException("PLAN_CHANGED_DOWNLOAD_AGAIN");
            if (m.Status != MissionStatus.SCHEDULED || m.LaunchConsumedAt.HasValue)
                return View(m); // A consumed launch is never returned as executable, even on retry.
            if (!MissionLaunchRules.RequiresGatewayConfirmation(m) || !await repository.HasDeviceLogAsync(id, gatewayId, "DOWNLOADED", ct))
                throw new ConflictException("Bộ thu phải xác nhận đã tải kế hoạch khởi hành.");
            var now = clock.GetUtcNow();
            if (consume)
            {
                if (m.LaunchSession != request.Session || MissionLaunchRules.State(m, now) != "READY_TO_START")
                    throw new ConflictException("Chưa được phép khởi hành, chưa đến giờ, đã hết hạn hoặc phiên khởi hành thuộc bộ thu khác.");
                await lifecycle.ChangeStatusAsync(m, MissionStatus.RUNNING, new(null, null, null, null), null, gatewayId, ct);
                m.LaunchConsumedAt = now;
                lifecycle.Log(m, null, gatewayId, "LAUNCH_CONSUMED", "Bộ thu đã tiếp nhận lệnh khởi hành theo lịch một lần. Chưa xác nhận cất cánh.");
                await repository.SaveAsync(ct);
                return View(m) with { State = "START_ACCEPTED" };
            }
            if (now >= MissionLaunchRules.ExpiresAt(m))
            {
                await lifecycle.ChangeStatusAsync(m, MissionStatus.CANCELLED, new(null, null, null, "MISSED_LAUNCH_WINDOW"), null, gatewayId, ct);
                await repository.SaveAsync(ct);
                return View(m) with { State = "MISSED" };
            }
            if (m.LaunchSession != request.Session)
            {
                m.LaunchApprovedAt = null;
                m.LaunchSession = request.Session;
            }
            m.LaunchReadyAt = now;
            await lifecycle.ValidateRental(m, ct);
            await repository.SaveAsync(ct);
            return View(m);
        }, ct);
}
