using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Alerts;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Missions;

// Callers own authentication, transaction and mission row lock. Both actor types share these rules.
public sealed class MissionLifecycle(IMissionRepository repository, TimeProvider clock, AlertService alerts,
    FarmAccessService access, ICurrentUser currentUser)
{
    public async Task ChangeStatusAsync(Mission mission, MissionStatus status, MissionActionRequest request,
        int? userId, int? gatewayId, CancellationToken ct)
    {
        if (mission.ExecutionMode == MissionExecutionMode.GROUND_COLLECTION &&
            (status == MissionStatus.RUNNING || status == MissionStatus.COMPLETED) && gatewayId is null)
            throw new ConflictException("Nhiệm vụ mặt đất chỉ bắt đầu và hoàn tất qua bộ thu được phân công.");
        if (!MissionRules.CanTransition(mission.Status, status))
            throw new ConflictException($"Không thể chuyển nhiệm vụ từ {mission.Status} sang {status}.");
        if (mission.RentalRetrievalId != null && status == MissionStatus.COMPLETED && (gatewayId is null || request.ManualCompletion))
            throw new ConflictException("Chuyến bay kỹ thuật cần kết quả xác thực từ Gateway.");
        if (request.ManualCompletion && (status != MissionStatus.COMPLETED || userId == null || gatewayId != null ||
            string.IsNullOrWhiteSpace(request.Note)))
            throw new ValidationException("Để hoàn tất thủ công, người vận hành phải nhập xác nhận và thực hiện thao tác bằng tài khoản đã xác thực.");
        if (status is MissionStatus.SCHEDULED or MissionStatus.RUNNING)
        {
            await ValidateResources(mission, true, ct);
            if (status == MissionStatus.RUNNING && gatewayId is null && TelloMissionRules.Applies(mission))
                throw new ConflictException("Xác nhận chuyến bay Tello đã lên lịch trong chi tiết nhiệm vụ hoặc khởi động tại bộ thu được phân công. Thao tác cập nhật trạng thái không thể khởi động UAV.");
            if (mission.ScheduledStartAt is null || mission.ScheduledEndAt is null || mission.ScheduledEndAt <= mission.ScheduledStartAt)
                throw new BusinessRuleException("Cần thời điểm bắt đầu và kết thúc theo lịch hợp lệ.");
            if (status == MissionStatus.SCHEDULED) ValidateFutureSchedule(mission);
            await CheckOverlap(mission, status == MissionStatus.RUNNING, ct);
        }
        if (status == MissionStatus.COMPLETED && !request.ManualCompletion && (mission.Targets.Count == 0 || mission.Targets.Any(x => x.Status == MissionTargetStatus.PENDING)))
            throw new BusinessRuleException("Mọi mục tiêu phải có kết quả thu thập trước khi hoàn tất nhiệm vụ.");
        if (status == MissionStatus.FAILED)
        {
            var reason = request.FailureReason ?? request.Reason ?? request.Note;
            if (string.IsNullOrWhiteSpace(reason)) throw new ValidationException("Vui lòng nhập lý do thất bại.");
            mission.FailureReason = reason.Trim();
            await alerts.RaiseAsync(new(AlertType.MISSION_ERROR, AlertSeverity.CRITICAL, null, null, mission.GatewayId, mission.UavId, mission.Id,
                "Nhiệm vụ thất bại: " + mission.FailureReason, null), ct);
        }
        if (status == MissionStatus.PENDING)
        {
            MissionLaunchRules.Invalidate(mission);
            mission.ScheduledStartAt = null;
            mission.ScheduledEndAt = null;
        }
        if (status == MissionStatus.RUNNING) mission.StartedAt = Timestamp();
        if (status is MissionStatus.COMPLETED or MissionStatus.FAILED or MissionStatus.CANCELLED)
            mission.CompletedAt = Timestamp();
        if (request.ManualCompletion)
            Log(mission, userId, null, "MANUAL_COMPLETION", request.Note!);
        mission.Status = status;
        mission.UpdatedAt = Timestamp();
        if (request.OperatorNotes is not null) mission.OperatorNotes = request.OperatorNotes.Trim();
        Log(mission, userId, gatewayId, status == MissionStatus.RUNNING ? "STARTED" : status.ToString(),
            request.FailureReason ?? request.Reason ?? request.Note ?? request.OperatorNotes ?? $"Nhiệm vụ đã chuyển sang trạng thái {status}.");
    }

    public async Task ValidateResources(Mission mission, bool ready, CancellationToken ct)
    {
        mission.Farm = await repository.GetFarmAsync(mission.FarmId, ct) ?? throw new NotFoundException("Không tìm thấy nông trại.");
        if (!mission.Farm.IsActive) throw new BusinessRuleException("Nông trại của nhiệm vụ phải đang hoạt động.");
        // Resource locks follow mission, UAV, gateway, nodes, channels across ingestion and planning.
        mission.Uav = mission.UavId is int uavId ? await repository.LockUavAsync(uavId, ct) ?? throw new NotFoundException("Không tìm thấy UAV.") : null;
        mission.Gateway = mission.GatewayId is int gatewayId ? await repository.LockGatewayAsync(gatewayId, ct) ?? throw new NotFoundException("Không tìm thấy bộ thu.") : null;
        if (mission.Gateway is { } gateway)
        {
            if (gateway.GatewayType != GatewayTypes.Uav) throw new BusinessRuleException("Nhiệm vụ bay cần bộ thu UAV.");
            if (gateway.UavId.HasValue && mission.UavId.HasValue && gateway.UavId != mission.UavId)
                throw new BusinessRuleException("Bộ thu đang được gán cho UAV khác.");
        }
        var sensors = await repository.GetSensorsAsync(mission.Targets.Select(x => x.SensorNodeId).ToArray(), ct);
        if (sensors.Count != mission.Targets.Count) throw new NotFoundException("Không tìm thấy một trong các cảm biến đã chọn.");
        if (sensors.Any(x => x.Zone.FarmId != mission.FarmId)) throw new BusinessRuleException("Mọi cảm biến mục tiêu phải thuộc nông trại của nhiệm vụ.");
        if (mission.ZoneId is int zoneId)
        {
            mission.Zone = await repository.GetZoneAsync(zoneId, ct) ?? throw new NotFoundException("Không tìm thấy khu vực của nhiệm vụ.");
            if (mission.Zone.FarmId != mission.FarmId || sensors.Any(x => x.ZoneId != zoneId))
                throw new BusinessRuleException("Khu vực đã chọn phải thuộc nông trại của nhiệm vụ và chứa tất cả cảm biến mục tiêu.");
        }
        foreach (var target in mission.Targets) target.SensorNode = sensors.Single(x => x.Id == target.SensorNodeId);
        if (mission.Uav is { IsActive: false } || mission.Gateway is { IsActive: false })
            throw new BusinessRuleException("UAV và bộ thu được phân công phải đang hoạt động.");
        await ValidateRental(mission, ct);
        if (mission.ExecutionMode == MissionExecutionMode.GROUND_COLLECTION)
        {
            if (mission.UavId is not null || mission.Waypoints.Count != 0 || mission.RentalRetrievalId is not null)
                throw new BusinessRuleException("Nhiệm vụ mặt đất không chứa UAV, điểm bay hoặc chuyến thu hồi kỹ thuật.");
            if (mission.Gateway is null || mission.Targets.Count == 0 || sensors.Any(x => !x.IsActive))
                throw new BusinessRuleException("Nhiệm vụ mặt đất cần bộ thu hợp lệ và ít nhất một cảm biến đang hoạt động.");
            return;
        }
        if (ready && (mission.Uav is null || mission.Gateway is null || mission.Targets.Count == 0 || mission.Waypoints.Count == 0))
            throw new BusinessRuleException("Để lên lịch hoặc bắt đầu, cần UAV, bộ thu, ít nhất một mục tiêu và một điểm hành trình.");
        if (ready && mission.Gateway!.UavId != mission.UavId)
            throw new BusinessRuleException("Cần xác nhận bộ thu đã gắn đúng UAV trước khi lên lịch hoặc bay.");
        if (ready && mission.Targets.Any(t => t.Waypoint is null || !mission.Waypoints.Contains(t.Waypoint)))
            throw new BusinessRuleException("Gán từng mục tiêu cho một điểm hành trình của nhiệm vụ trước khi lên lịch hoặc bắt đầu.");
        if (ready && sensors.Any(x => !x.IsActive)) throw new BusinessRuleException("Các cảm biến mục tiêu phải đang hoạt động.");
        if (ready) TelloMissionRules.ValidateAndNormalize(mission);
    }

    public void ValidateFutureSchedule(Mission mission)
    {
        if (mission.ScheduledStartAt <= clock.GetUtcNow()) throw new BusinessRuleException("Thời điểm bắt đầu theo lịch phải ở tương lai.");
    }
    public Task ValidateRental(Mission mission, CancellationToken ct) => repository.EnsureRentalAsync(mission, clock.GetUtcNow(), ct);
    public async Task CheckOverlap(Mission mission, bool starting, CancellationToken ct)
    {
        var scope = mission.RentalRetrievalId is null && currentUser.UserId.HasValue ? await access.GetScopeAsync(ct) : null;
        var conflicts = await repository.ReservationConflictsAsync(mission, starting, scope, ct);
        if (conflicts.Count > 0)
            throw new ConflictException("UAV hoặc bộ thu đã được đặt trước. " + string.Join("; ", conflicts));
    }
    // PostgreSQL timestamps have microsecond precision; first response and retries must agree.
    private DateTimeOffset Timestamp()
    {
        var now = clock.GetUtcNow();
        return new DateTimeOffset(now.UtcTicks - now.UtcTicks % 10, TimeSpan.Zero);
    }
    public void Log(Mission mission, int? userId, int? gatewayId, string type, string message) => repository.AddLog(new MissionLog
    { Mission = mission, UserId = userId, GatewayId = gatewayId, LogType = type, Message = message.Trim(), CreatedAt = clock.GetUtcNow() });
}
