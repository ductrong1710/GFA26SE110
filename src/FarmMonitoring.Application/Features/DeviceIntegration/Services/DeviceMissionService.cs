using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Missions;

public sealed class DeviceMissionService(IMissionRepository repository, MissionLifecycle lifecycle, IValidator<MissionActionRequest> actions, TimeProvider clock)
{
    private static void CheckIdentity(int gatewayId, int authenticatedGateway)
    {
        if (gatewayId != authenticatedGateway) throw new AccessDeniedException("Danh tính bộ thu không khớp với đường dẫn.");
    }
    public async Task<DeviceMissionResponse?> GetNextForGatewayAsync(int gatewayId, int authenticatedGateway, CancellationToken ct)
    {
        CheckIdentity(gatewayId, authenticatedGateway);
        var mission = await repository.GetNextScheduledForGatewayAsync(gatewayId, ct);
        return mission is null ? null : new(mission.Id, mission.Name, mission.Status.ToString(), mission.GatewayId, mission.UavId,
            mission.ScheduledStartAt, mission.ScheduledEndAt,
            mission.Waypoints.OrderBy(w => w.SequenceNo).Select(w => new WaypointResponse(w.Id, w.SequenceNo, w.Latitude, w.Longitude, w.LocalX, w.LocalY, w.AltitudeM, w.ActionType, w.PlannedHoldSeconds)).ToArray(),
            mission.Targets.OrderBy(t => t.SequenceNo).Select(t => new DeviceMissionTargetResponse(t.Id, t.SensorNodeId, t.SensorNode.DeviceCode,
                t.WaypointId, mission.Waypoints.SingleOrDefault(w => w.Id == t.WaypointId)?.SequenceNo, t.SequenceNo, t.Status.ToString())).ToArray(), mission.PlanRevision, mission.ExecutionMode.ToString());
    }
    public async Task<DeviceMissionStateResponse> MarkDownloadedAsync(int gatewayId, int authenticatedGateway, int missionId, CancellationToken ct, DeviceMissionRevisionRequest? request = null)
    {
        CheckIdentity(gatewayId, authenticatedGateway);
        return await repository.InTransactionAsync(async () =>
        {
            var mission = await FindAssigned(missionId, gatewayId, ct);
            await LockEquipment(mission, gatewayId, ct);
            if (mission.ExecutionMode == MissionExecutionMode.GROUND_COLLECTION) GroundMissionRules.RequireRevision(mission, request?.PlanRevision);
            var downloaded = mission.ExecutionMode == MissionExecutionMode.GROUND_COLLECTION
                ? mission.DownloadedPlanRevision == mission.PlanRevision
                : await repository.HasDeviceLogAsync(missionId, gatewayId, "DOWNLOADED", ct);
            if (mission.Status != MissionStatus.SCHEDULED && !(mission.Status == MissionStatus.RUNNING && downloaded))
                throw new ConflictException("Chỉ có thể xác nhận tải xuống nhiệm vụ đã lên lịch hoặc nhiệm vụ đang chạy đã từng tải xuống.");
            if (!downloaded)
            {
                await lifecycle.ValidateRental(mission, ct);
                if (mission.ExecutionMode == MissionExecutionMode.GROUND_COLLECTION) mission.DownloadedPlanRevision = mission.PlanRevision;
                lifecycle.Log(mission, null, gatewayId, "DOWNLOADED", "Bộ thu đã xác minh và lưu nhiệm vụ tải xuống.");
                await repository.SaveAsync(ct);
            }
            return State(mission);
        }, ct);
    }
    public Task<DeviceMissionStateResponse> StartAsync(int gatewayId, int authenticatedGateway, int missionId, CancellationToken ct) =>
        Transition(gatewayId, authenticatedGateway, missionId, MissionStatus.RUNNING, new(null, null, null, null), ct);
    public Task<DeviceMissionStateResponse> CompleteAsync(int gatewayId, int authenticatedGateway, int missionId, CancellationToken ct, DeviceMissionRevisionRequest? request = null) =>
        Transition(gatewayId, authenticatedGateway, missionId, MissionStatus.COMPLETED, new(null, null, null, null), ct, request?.PlanRevision);

    public async Task<DeviceMissionStateResponse> GetStateAsync(int gatewayId, int authenticatedGateway, int missionId, CancellationToken ct)
    {
        CheckIdentity(gatewayId, authenticatedGateway);
        var mission = await repository.FindAsync(missionId, false, ct) ?? throw new NotFoundException("Không tìm thấy nhiệm vụ.");
        if (mission.GatewayId != gatewayId) throw new AccessDeniedException("Bộ thu không được gán cho nhiệm vụ này.");
        return State(mission);
    }

    public Task<DeviceMissionStateResponse> StartGroundAsync(int gatewayId, int authenticatedGateway, int missionId,
        DeviceMissionRevisionRequest request, CancellationToken ct) => repository.InTransactionAsync(async () =>
    {
        CheckIdentity(gatewayId, authenticatedGateway);
        var mission = await FindAssigned(missionId, gatewayId, ct);
        await LockEquipment(mission, gatewayId, ct);
        GroundMissionRules.ValidateStart(mission, request.PlanRevision, clock.GetUtcNow());
        await lifecycle.ValidateResources(mission, true, ct);
        if (mission.Status == MissionStatus.RUNNING) return State(mission);
        await lifecycle.ChangeStatusAsync(mission, MissionStatus.RUNNING, new(null, null, null, null), null, gatewayId, ct);
        await repository.SaveAsync(ct);
        return State(mission);
    }, ct);
    public Task<DeviceMissionStateResponse> FailAsync(int gatewayId, int authenticatedGateway, int missionId, DeviceMissionFailureRequest request, CancellationToken ct) =>
        Transition(gatewayId, authenticatedGateway, missionId, MissionStatus.FAILED, new(null, request.FailureReason, request.Note, null), ct, request.PlanRevision);
    public Task<DeviceMissionStateResponse> CancelAsync(int gatewayId, int authenticatedGateway, int missionId, DeviceMissionCancelRequest request, CancellationToken ct) =>
        Transition(gatewayId, authenticatedGateway, missionId, MissionStatus.CANCELLED, new(null, null, null, request.Reason), ct, request.PlanRevision);

    private async Task<DeviceMissionStateResponse> Transition(int gatewayId, int authenticatedGateway, int missionId,
        MissionStatus status, MissionActionRequest request, CancellationToken ct, int? planRevision = null)
    {
        CheckIdentity(gatewayId, authenticatedGateway);
        return await repository.InTransactionAsync(async () =>
        {
            var mission = await FindAssigned(missionId, gatewayId, ct);
            if (mission.ExecutionMode == MissionExecutionMode.GROUND_COLLECTION)
            {
                GroundMissionRules.RequireRevision(mission, planRevision);
                if (status == MissionStatus.RUNNING) throw new ConflictException("Dùng API ground/start cho nhiệm vụ mặt đất.");
                if (status == MissionStatus.COMPLETED)
                {
                    GroundMissionRules.RequireRevision(mission, planRevision);
                    if (mission.Status is MissionStatus.COMPLETED or MissionStatus.FAILED &&
                        await repository.HasDeviceLogAsync(missionId, gatewayId, "GROUND_FINISHED", ct)) return State(mission);
                    if (mission.Status != MissionStatus.RUNNING) throw new ConflictException("Nhiệm vụ mặt đất chưa chạy hoặc đã dừng.");
                    var successful = await repository.GroundCompletionAsync(mission, ct);
                    if (!successful)
                    {
                        status = MissionStatus.FAILED;
                        request = new(null, "GROUND_TARGETS_NOT_SUCCESSFUL", null, null);
                    }
                    lifecycle.Log(mission, null, gatewayId, "GROUND_FINISHED", "Bộ thu hoàn tất đối soát dữ liệu và kết quả của mọi mục tiêu.");
                }
            }
            await actions.ValidateAndThrowAsync(request, ct);
            if (status == MissionStatus.FAILED && string.IsNullOrWhiteSpace(request.FailureReason)) throw new ValidationException("Vui lòng nhập lý do thất bại.");
            await LockEquipment(mission, gatewayId, ct);
            if (status == MissionStatus.RUNNING && TelloMissionRules.Applies(mission) &&
                !await repository.HasDeviceLogAsync(missionId, gatewayId, "DOWNLOADED", ct))
                throw new ConflictException("Bộ thu phải xác nhận đã tải nhiệm vụ Tello trước khi bắt đầu.");
            if (mission.Status == status)
            {
                if (status == MissionStatus.FAILED && mission.FailureReason != request.FailureReason!.Trim())
                    throw new ConflictException("Nhiệm vụ đã được ghi nhận thất bại với lý do khác.");
                return State(mission);
            }
            if (status == MissionStatus.RUNNING && mission.RentalRetrievalId != null)
                throw new ConflictException("Chuyến bay kỹ thuật phải khởi hành qua phiên đã được phê duyệt của bộ thu.");
            await lifecycle.ChangeStatusAsync(mission, status, request, null, gatewayId, ct);
            await repository.SaveAsync(ct);
            return State(mission);
        }, ct);
    }
    private async Task<Mission> FindAssigned(int missionId, int gatewayId, CancellationToken ct)
    {
        var mission = await repository.FindAsync(missionId, true, ct) ?? throw new NotFoundException("Không tìm thấy nhiệm vụ.");
        if (mission.GatewayId != gatewayId) throw new AccessDeniedException("Bộ thu không được gán cho nhiệm vụ này.");
        return mission;
    }
    private async Task LockEquipment(Mission mission, int gatewayId, CancellationToken ct)
    {
        // Match SyncService and human transitions: mission -> UAV -> gateway.
        if (mission.UavId is int uavId) mission.Uav = await repository.LockUavAsync(uavId, ct);
        if (await repository.LockGatewayAsync(gatewayId, ct) is not { IsActive: true, GatewayType: GatewayTypes.Uav }) throw new AccessDeniedException("Cần một bộ thu UAV đang hoạt động.");
    }
    private static DeviceMissionStateResponse State(Mission m) => new(m.Id, m.Status.ToString(), m.StartedAt, m.CompletedAt, m.FailureReason, m.PlanRevision, m.ExecutionMode.ToString());
}
