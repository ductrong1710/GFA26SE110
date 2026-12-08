using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Missions;

public sealed class MissionService(FarmAccessService access, IMissionRepository repository, IValidator<MissionRequest> plans,
    IValidator<ScheduleMissionRequest> schedules, IValidator<MissionActionRequest> actions,
    IValidator<MissionQuery> queries, IValidator<PageQuery> pages, TimeProvider clock, MissionLifecycle lifecycle)
{
    public async Task<PagedResult<MissionSummary>> ListAsync(MissionQuery query, CancellationToken ct)
    {
        await queries.ValidateAndThrowAsync(query, ct);
        await access.CheckFilterAsync(FarmResource.Farm, query.FarmId, ct);
        return await repository.ListAsync(query, await access.GetScopeAsync(ct), ct);
    }

    public async Task<MissionResponse> GetAsync(int id, CancellationToken ct) => await MapAsync(await Find(id, false, ct), ct);

    public async Task<MissionResponse> CreateAsync(MissionRequest request, int actor, CancellationToken ct)
    {
        await plans.ValidateAndThrowAsync(request, ct);
        return await repository.InTransactionAsync(async () =>
        {
            var mission = new Mission { CreatedByUserId = actor, CreatedAt = clock.GetUtcNow() };
            await ApplyPlan(mission, request, ct);
            repository.Add(mission);
            Log(mission, actor, "CREATED", "Đã tạo nhiệm vụ.");
            await repository.SaveAsync(ct);
            return await MapAsync(mission, ct);
        }, ct);
    }

    public Task<int> CreateRetrievalAsync(int retrievalId, MissionRequest request, int actor,
        Func<CancellationToken, Task> authorize, CancellationToken ct) => repository.InTransactionAsync(async () =>
    {
        var workPlan = request with { Purpose = "RENTAL_RETRIEVAL_CHECK" };
        await plans.ValidateAndThrowAsync(workPlan, ct);
        await authorize(ct);
        var mission = new Mission { RentalRetrievalId = retrievalId, CreatedByUserId = actor, CreatedAt = clock.GetUtcNow() };
        await ApplyPlan(mission, workPlan, ct);
        repository.Add(mission);
        Log(mission, actor, "CREATED", $"Chuyến bay kỹ thuật cho yêu cầu thu hồi thiết bị #{retrievalId}.");
        await repository.SaveAsync(ct);
        return mission.Id;
    }, ct);

    public Task CancelRetrievalAsync(int id, int retrieval, int actor, string? reason, CancellationToken ct) =>
        repository.InTransactionAsync(async () =>
        {
            var mission = await repository.FindAsync(id, true, ct) ?? throw new NotFoundException("Không tìm thấy chuyến bay.");
            if (mission.RentalRetrievalId != retrieval || mission.CreatedByUserId != actor)
                throw AccessDeniedException.OutsideScope();
            if (mission.Status != MissionStatus.SCHEDULED)
                throw new ConflictException("Chỉ hủy được chuyến bay chưa cất cánh.");
            await lifecycle.ChangeStatusAsync(mission, MissionStatus.CANCELLED, new(null, null, reason, null), actor, null, ct);
            await repository.SaveAsync(ct);
            return true;
        }, ct);

    public async Task<MissionResponse> UpdateAsync(int id, MissionRequest request, int actor, CancellationToken ct)
    {
        await plans.ValidateAndThrowAsync(request, ct);
        return await repository.InTransactionAsync(async () =>
        {
            var mission = await Find(id, true, ct);
            if (mission.Status is not (MissionStatus.PENDING or MissionStatus.SCHEDULED))
                throw new ConflictException("Chỉ được chỉnh sửa nhiệm vụ đang chờ hoặc đã lên lịch.");
            await repository.EnsureNoServicePlanChangeAsync(id, ct);
            await ApplyPlan(mission, request, ct);
            mission.UpdatedAt = clock.GetUtcNow();
            Log(mission, actor, "UPDATED", "Đã cập nhật kế hoạch nhiệm vụ.");
            await repository.SaveAsync(ct);
            return await MapAsync(mission, ct);
        }, ct);
    }

    private async Task ApplyPlan(Mission mission, MissionRequest request, CancellationToken ct)
    {
        if (mission.RentalRetrievalId is null)
        {
            await access.EnsureFarmAccessAsync(request.FarmId, ct);
            await access.CheckFilterAsync(FarmResource.Zone, request.ZoneId, ct);
            await access.EnsureManyAsync(FarmResource.SensorNode, request.TargetSensorIds(), ct);
        }
        // Validate and reserve resources before mutating the tracked plan or flushing child replacements.
        var candidate = new Mission
        {
            Id = mission.Id, RentalRetrievalId = mission.RentalRetrievalId, CreatedByUserId = mission.CreatedByUserId,
            Name = request.Name.Trim(), FarmId = request.FarmId, ZoneId = request.ZoneId,
            ExecutionMode = Enum.Parse<MissionExecutionMode>(request.ExecutionMode),
            UavId = request.UavId, GatewayId = request.GatewayId, OperatorNotes = request.OperatorNotes?.Trim(),
            ScheduledStartAt = request.ScheduledStartAt?.ToUniversalTime(), ScheduledEndAt = request.ScheduledEndAt?.ToUniversalTime()
        };
        var waypoints = request.Waypoints.Select(x => new MissionWaypoint
        {
            SequenceNo = x.SequenceNo, Latitude = x.Latitude, Longitude = x.Longitude, LocalX = x.LocalX,
            LocalY = x.LocalY, AltitudeM = x.AltitudeM, ActionType = x.ActionType?.Trim(), PlannedHoldSeconds = x.PlannedHoldSeconds
        }).ToArray();
        var targets = request.TargetAssignments is { } assignments
            ? assignments.Select(x => new MissionTarget { SensorNodeId = x.SensorNodeId, SequenceNo = x.SequenceNo,
                Waypoint = waypoints.Single(w => w.SequenceNo == x.WaypointSequenceNo) }).ToArray()
            : request.TargetSensorIds().Select((id, index) => new MissionTarget { SensorNodeId = id, SequenceNo = index + 1 }).ToArray();
        candidate.Targets = targets.ToList();
        candidate.Waypoints = waypoints.ToList();
        await lifecycle.ValidateResources(candidate, request.ScheduledStartAt.HasValue, ct);
        if (request.ScheduledStartAt.HasValue)
        {
            lifecycle.ValidateFutureSchedule(candidate);
            await lifecycle.CheckOverlap(candidate, false, ct);
            candidate.Status = MissionStatus.SCHEDULED;
        }
        mission.ExecutionMode = candidate.ExecutionMode;
        mission.Name = candidate.Name;
        mission.FarmId = candidate.FarmId;
        mission.Farm = candidate.Farm;
        mission.ZoneId = candidate.ZoneId;
        mission.Zone = candidate.Zone;
        mission.UavId = candidate.UavId;
        mission.Uav = candidate.Uav;
        mission.GatewayId = candidate.GatewayId;
        mission.Gateway = candidate.Gateway;
        mission.Purpose = string.IsNullOrWhiteSpace(request.Purpose) ? null : request.Purpose.Trim();
        mission.OperatorNotes = candidate.OperatorNotes;
        mission.ScheduledStartAt = candidate.ScheduledStartAt;
        mission.ScheduledEndAt = candidate.ScheduledEndAt;
        mission.Status = candidate.Status;
        await repository.ReplacePlanAsync(mission, targets, waypoints, ct);
        MissionLaunchRules.Invalidate(mission);
    }

    public async Task<MissionResponse> ScheduleAsync(int id, ScheduleMissionRequest request, int actor, CancellationToken ct)
    {
        await schedules.ValidateAndThrowAsync(request, ct);
        return await repository.InTransactionAsync(async () =>
        {
            var mission = await Find(id, true, ct);
            if (mission.Status is not (MissionStatus.PENDING or MissionStatus.SCHEDULED))
                throw new ConflictException("Chỉ được xếp lịch cho nhiệm vụ đang chờ hoặc đã lên lịch.");
            await repository.EnsureNoServicePlanChangeAsync(id, ct);
            mission.ScheduledStartAt = request.ScheduledStartAt.ToUniversalTime();
            mission.ScheduledEndAt = request.ScheduledEndAt.ToUniversalTime();
            lifecycle.ValidateFutureSchedule(mission);
            await lifecycle.ValidateResources(mission, true, ct);
            await lifecycle.CheckOverlap(mission, false, ct);
            mission.Status = MissionStatus.SCHEDULED;
            MissionLaunchRules.Invalidate(mission);
            mission.UpdatedAt = clock.GetUtcNow();
            Log(mission, actor, "SCHEDULED", "Đã lên lịch nhiệm vụ.");
            await repository.SaveAsync(ct);
            return await MapAsync(mission, ct);
        }, ct);
    }

    public async Task AddNoteAsync(int id, MissionNoteRequest request, int actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Note) || request.Note.Length > 2000)
            throw new ValidationException("Nhập ghi chú vận hành tối đa 2.000 ký tự.");
        var images = EvidenceImages.Decode(request.Images);
        await repository.InTransactionAsync(async () =>
        {
            var mission = await Find(id, true, ct);
            repository.AddLog(new MissionLog { Mission = mission, UserId = actor, LogType = "OPERATIONAL_NOTE",
                Message = request.Note.Trim(), CreatedAt = clock.GetUtcNow(), Images = images });
            await repository.SaveAsync(ct);
            return true;
        }, ct);
    }

    public async Task<EvidenceImageData[]> NoteImagesAsync(int id, int noteId, CancellationToken ct)
    {
        await Find(id, false, ct);
        return await repository.NoteImagesAsync(id, noteId, ct);
    }

    public async Task<MissionResponse> ChangeStatusAsync(int id, MissionStatus status, MissionActionRequest request, int actor, CancellationToken ct)
    {
        await actions.ValidateAndThrowAsync(request, ct);
        return await repository.InTransactionAsync(async () =>
        {
            var mission = await Find(id, true, ct);
            if (status == MissionStatus.PENDING) await repository.EnsureNoServicePlanChangeAsync(id, ct);
            await lifecycle.ChangeStatusAsync(mission, status, request, actor, null, ct);
            await repository.SaveAsync(ct);
            return await MapAsync(mission, ct);
        }, ct);
    }

    public Task<MissionResponse> PatchStatusAsync(int id, MissionStatusRequest request, int actor, CancellationToken ct)
    {
        if (!Enum.GetNames<MissionStatus>().Contains(request.Status)) throw new ValidationException("Trạng thái nhiệm vụ không hợp lệ.");
        return ChangeStatusAsync(id, Enum.Parse<MissionStatus>(request.Status), new(null, null, request.Note, null), actor, ct);
    }

    private async Task<Mission> Find(int id, bool write, CancellationToken ct)
    {
        var mission = await repository.FindAsync(id, write, ct) ?? throw new NotFoundException("Không tìm thấy nhiệm vụ.");
        await access.EnsureAsync(FarmResource.Mission, id, ct);
        if (write && (mission.RentalRetrievalId != null || mission.CreatedByUserId != (await access.GetScopeAsync(ct)).UserId))
            throw new AccessDeniedException("Chỉ chủ nhiệm vụ mới được thay đổi nhiệm vụ này.");
        return mission;
    }
    private void Log(Mission mission, int actor, string type, string message) => repository.AddLog(new MissionLog
    { Mission = mission, UserId = actor, LogType = type, Message = message.Trim(), CreatedAt = clock.GetUtcNow() });

    public async Task<MissionResults> ResultsAsync(int id, CancellationToken ct)
    {
        var mission = await Find(id, false, ct);
        var p = Progress(mission);
        return new(id, mission.Status.ToString(), p.TotalTargets, p.SuccessfulTargets, p.FailedTargets, p.SkippedTargets, p.PendingTargets, await TargetsAsync(mission, ct), await repository.DataTransferAsync(id, ct));
    }
    public async Task<IReadOnlyList<WaypointResponse>> WaypointsAsync(int id, CancellationToken ct) => Waypoints(await Find(id, false, ct));
    public async Task<PagedResult<MissionLogResponse>> LogsAsync(int id, PageQuery query, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(query, ct);
        await Find(id, false, ct);
        return await repository.LogsAsync(id, query, ct);
    }
    private static MissionProgress Progress(Mission x) => new(x.Targets.Count, x.Targets.Count(t => t.Status == MissionTargetStatus.COLLECTED),
        x.Targets.Count(t => t.Status == MissionTargetStatus.FAILED), x.Targets.Count(t => t.Status == MissionTargetStatus.SKIPPED), x.Targets.Count(t => t.Status == MissionTargetStatus.PENDING));
    private async Task<TargetResponse[]> TargetsAsync(Mission mission, CancellationToken ct)
    {
        var scope = await access.GetScopeAsync(ct);
        var allowed = scope.IsAdministrator ? null : (await access.GetAccessibleFarmIdsAsync(ct)).ToHashSet();
        // Historical target identities remain part of the mission; live metadata follows the sensor's current farm.
        return mission.Targets.OrderBy(t => t.SequenceNo).Select(t => new TargetResponse(t.Id, t.SensorNodeId,
            scope.IsAdministrator || allowed!.Contains(t.SensorNode.Zone.FarmId) ? t.SensorNode.Name : null,
            t.WaypointId, t.SequenceNo, t.Status.ToString())).ToArray();
    }
    private static WaypointResponse[] Waypoints(Mission x) => x.Waypoints.OrderBy(w => w.SequenceNo).Select(w => new WaypointResponse(w.Id, w.SequenceNo, w.Latitude, w.Longitude, w.LocalX, w.LocalY, w.AltitudeM, w.ActionType, w.PlannedHoldSeconds)).ToArray();
    private async Task<MissionResponse> MapAsync(Mission x, CancellationToken ct) => new(x.Id, x.Name, x.Status.ToString(), new(x.FarmId, x.Farm.Name),
        x.Uav is null ? null : new(x.Uav.Id, x.Uav.Name), x.Gateway is null ? null : new(x.Gateway.Id, x.Gateway.Name),
        x.ScheduledStartAt, x.ScheduledEndAt, x.StartedAt, x.CompletedAt, x.CreatedByUserId, x.OperatorNotes, x.FailureReason,
        x.CreatedAt, x.UpdatedAt, await TargetsAsync(x, ct), Waypoints(x), Progress(x), x.PlanRevision, x.Purpose, x.Zone is null ? null : new(x.Zone.Id, x.Zone.Name), await repository.DataTransferAsync(x.Id, ct), x.ExecutionMode.ToString());
}
