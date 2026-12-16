using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Missions;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class MissionRepository(AppDbContext db, IRentalEntitlementService entitlements,
    IGatewaySensorRegistrationRepository gatewayRegistrations, TimeProvider? clock = null) : IMissionRepository
{
    public async Task EnsureNoServicePlanChangeAsync(int missionId, CancellationToken ct)
    {
        if (await FlightReservation.Services(db).AnyAsync(x => x.MissionId == missionId, ct))
            throw new ConflictException("Nhiệm vụ này liên kết với dịch vụ UAV đã lên lịch. Hãy đổi kế hoạch bay trong quy trình dịch vụ.");
    }
    public async Task<MissionDataTransfer> DataTransferAsync(int missionId, CancellationToken ct)
    {
        var collected = await db.CollectionAttempts.Where(x => x.MissionId == missionId).GroupBy(x => x.MissionId)
            .Select(group => (long?)group.Sum(x => (long)x.RecordsReceived)).SingleOrDefaultAsync(ct);
        var readings = db.SensorReadings.Where(x => x.MissionId == missionId && x.Purpose == SensorReadingPurpose.Operational);
        var ground = await db.Missions.AnyAsync(x => x.Id == missionId && x.ExecutionMode == MissionExecutionMode.GROUND_COLLECTION, ct);
        var synced = ground ? await readings.Select(x => new { NodeId = x.HistoricalSensorNodeId ?? x.SensorChannel.SensorNodeId, x.SourceRecordKey })
            .Union(db.ArchivedSensorRecords.Where(x => x.MissionId == missionId).Select(x => new { NodeId = x.SensorNodeId, x.SourceRecordKey })).LongCountAsync(ct)
            : await readings.LongCountAsync(ct);
        var last = await readings.MaxAsync(x => (DateTimeOffset?)x.ReceivedAt, ct);
        string? syncStatus = null;
        if (ground)
        {
            var partial = await db.SyncBatches.AnyAsync(x => x.MissionId == missionId && x.Status != SyncBatchStatuses.Completed, ct);
            var pending = await db.MissionTargets.AnyAsync(x => x.MissionId == missionId && x.Status == MissionTargetStatus.PENDING, ct);
            syncStatus = partial ? "REJECTED" : pending || collected is null || synced < collected ? "PENDING" : "ACKNOWLEDGED";
        }
        return new(collected, synced, last, syncStatus);
    }
    public async Task<bool> GroundCompletionAsync(Mission mission, CancellationToken ct)
    {
        if (mission.Targets.Count == 0 || mission.Targets.Any(x => x.Status == MissionTargetStatus.PENDING))
            throw new ConflictException("Mọi mục tiêu mặt đất phải có kết quả đã đồng bộ.");
        if (await db.SyncBatches.AnyAsync(x => x.MissionId == mission.Id && x.Status != SyncBatchStatuses.Completed, ct))
            throw new ConflictException("Còn lô đồng bộ có dữ liệu bị từ chối hoặc chưa được ghi nhận đầy đủ.");
        var attempts = await db.CollectionAttempts.Where(x => x.MissionId == mission.Id).ToListAsync(ct);
        foreach (var target in mission.Targets)
        {
            var targetAttempts = attempts.Where(x => x.MissionTargetId == target.Id).ToArray();
            if (targetAttempts.Length == 0 || targetAttempts.Any(x => x.FinishedAt is null))
                throw new ConflictException("Còn mục tiêu chưa có lần thu thập hoàn tất.");
            var readings = db.SensorReadings.Where(x => x.MissionId == mission.Id && x.HistoricalSensorNodeId == target.SensorNodeId && x.Purpose == SensorReadingPurpose.Operational);
            var physical = readings.Select(x => x.SourceRecordKey).Union(db.ArchivedSensorRecords
                .Where(x => x.MissionId == mission.Id && x.SensorNodeId == target.SensorNodeId).Select(x => x.SourceRecordKey));
            if (await physical.LongCountAsync(ct) < targetAttempts.Sum(x => (long)x.RecordsReceived))
                throw new ConflictException("Chưa ghi nhận đủ bản ghi của cảm biến theo các kết quả đã báo.");
            if (target.Status == MissionTargetStatus.COLLECTED &&
                (targetAttempts.MaxBy(x => x.AttemptNo) is not { Status: CollectionStatuses.Success, RecordsReceived: > 0 } || !await readings.AnyAsync(ct)))
                throw new ConflictException("Kết quả thành công phải có số đo cảm biến đã được chấp nhận.");
        }
        return mission.Targets.All(x => x.Status == MissionTargetStatus.COLLECTED);
    }
    public async Task EnsureRentalAsync(Mission mission, DateTimeOffset now, CancellationToken ct)
    {
        if (mission.ExecutionMode == MissionExecutionMode.UAV_FLIGHT && mission.Status == MissionStatus.SCHEDULED &&
            !await db.Gateways.AnyAsync(g => g.Id == mission.GatewayId && g.IsActive && g.GatewayType == GatewayTypes.Uav &&
                g.Uav != null && g.Uav.IsActive && g.UavId == mission.UavId, ct))
            throw new BusinessRuleException("Cần xác nhận bộ thu đã gắn đúng UAV trước khi bay.");
        if (mission.UavId is null && mission.GatewayId is null) return;
        var start = mission.ScheduledStartAt is { } scheduledStart && scheduledStart > now ? scheduledStart : now;
        var end = mission.ScheduledEndAt is { } scheduledEnd && scheduledEnd > now ? scheduledEnd : now;
        var entitlementUser = mission.RentalRetrievalId is null ? mission.CreatedByUserId :
            await RentalRetrievalRepository.RequireFlightTermAsync(db, mission, now, ct);
        async Task Require(RentalEntitlementResource resource, int id, int? zoneId = null)
        {
            var decision = await entitlements.AuthorizeAsync(new(mission.FarmId, entitlementUser, resource, id, zoneId, now), ct);
            if (!decision.Allowed || decision.EffectiveFrom is null || decision.EffectiveFrom > start ||
                decision.EffectiveUntil is null || decision.EffectiveUntil < end)
                throw new BusinessRuleException($"Quyền thuê {resource} của nhiệm vụ không còn hiệu lực hoặc không bao phủ thời gian đã lên lịch ({decision.ReasonCode}).");
        }

        if (mission.UavId is int uav) await Require(RentalEntitlementResource.Uav, uav);
        if (mission.GatewayId is int gateway) await Require(RentalEntitlementResource.UavGateway, gateway);

        var targetIds = mission.Targets.Select(x => x.SensorNodeId).Distinct().ToArray();
        if (targetIds.Length == 0) return;
        var targetZones = await db.SensorNodes.Where(x => targetIds.Contains(x.Id))
            .Select(x => new { x.Id, x.ZoneId }).ToDictionaryAsync(x => x.Id, x => x.ZoneId, ct);
        if (targetZones.Count != targetIds.Length)
            throw new BusinessRuleException("Mọi cảm biến mục tiêu phải vẫn tồn tại trong khu vực cho thuê.");

        // Draft missions may be prepared before installation registration. A scheduled mission must
        // have an active explicit Gateway -> Sensor Gateway -> SensorNode mapping for every target.
        if (mission.ScheduledStartAt is not null && mission.GatewayId is int uavGatewayId)
        {
            var registeredNodeIds = await db.GatewaySensorRegistrations.AsNoTracking()
                .Where(x => x.UavGatewayId == uavGatewayId && x.RevokedAt == null && targetIds.Contains(x.SensorNodeId))
                .Select(x => x.SensorNodeId).Distinct().ToArrayAsync(ct);
            if (registeredNodeIds.Length != targetIds.Length)
                throw new BusinessRuleException("Mỗi mục tiêu đã lên lịch phải được liên kết với bộ thu cảm biến đang đăng ký.");

            var registrations = await db.GatewaySensorRegistrations.AsNoTracking()
                .Where(x => x.UavGatewayId == uavGatewayId && x.RevokedAt == null && targetIds.Contains(x.SensorNodeId))
                .Select(x => new { x.SensorGatewayId, x.SensorNodeId }).ToArrayAsync(ct);
            foreach (var registration in registrations)
            {
                if (!await gatewayRegistrations.IsSensorGatewayInstalledInZoneAsync(registration.SensorGatewayId,
                        mission.FarmId, targetZones[registration.SensorNodeId], ct))
                    throw new BusinessRuleException("Mỗi mục tiêu đã lên lịch phải dùng bộ thu cảm biến lắp trong cùng nông trại và khu vực, có số sê-ri đã duyệt và đã cấp.");
                await Require(RentalEntitlementResource.SensorGateway, registration.SensorGatewayId,
                    targetZones[registration.SensorNodeId]);
                await Require(RentalEntitlementResource.SensorNode, registration.SensorNodeId,
                    targetZones[registration.SensorNodeId]);
            }
        }
        else if (mission.ScheduledStartAt is not null)
        {
            throw new BusinessRuleException("Nhiệm vụ đã lên lịch cần bộ thu UAV tương ứng.");
        }
    }
    public async Task<T> InTransactionAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        var result = await action();
        await transaction.CommitAsync(ct);
        return result;
    }
    public async Task<Mission?> FindAsync(int id, bool forUpdate, CancellationToken ct)
    {
        if (forUpdate)
        {
            // Lock before loading the graph so concurrent transitions see the committed predecessor state.
            var locked = await db.Missions.FromSqlInterpolated($"SELECT * FROM missions WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct);
            if (locked is null) return null;
            await db.Entry(locked).ReloadAsync(ct);
        }
        var query = db.Missions.AsQueryable();
        if (!forUpdate) query = query.AsNoTracking();
        return await query.Include(x => x.Farm).Include(x => x.Zone).Include(x => x.Uav).Include(x => x.Gateway)
            .Include(x => x.Targets).ThenInclude(x => x.SensorNode).ThenInclude(x => x.Zone).Include(x => x.Waypoints)
            .AsSplitQuery().SingleOrDefaultAsync(x => x.Id == id, ct);
    }
    public async Task<Mission?> GetNextScheduledForGatewayAsync(int gatewayId, CancellationToken ct)
    {
        // All split-query SELECTs must see the same plan even during a web update.
        await using var snapshot = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        if (!await db.Gateways.AnyAsync(g => g.Id == gatewayId && g.IsActive && g.GatewayType == GatewayTypes.Uav, ct))
            throw new AccessDeniedException("Cần một bộ thu UAV đang hoạt động.");
        var mission = await db.Missions.AsNoTracking().Where(x => x.GatewayId == gatewayId && x.Status == MissionStatus.SCHEDULED)
            .OrderBy(x => x.ScheduledStartAt).ThenBy(x => x.Id)
            .Include(x => x.Gateway).Include(x => x.Uav).Include(x => x.Waypoints)
            .Include(x => x.Targets).ThenInclude(x => x.SensorNode)
            .AsSplitQuery().FirstOrDefaultAsync(ct);
        if (mission is not null)
        {
            if (mission.ExecutionMode == MissionExecutionMode.UAV_FLIGHT && (mission.Uav is not { IsActive: true } || mission.Gateway?.UavId != mission.UavId))
                throw new BusinessRuleException("Thiết bị bay theo lịch đã ngừng hoạt động hoặc được phân công lại.");
            await EnsureRentalAsync(mission, (clock ?? TimeProvider.System).GetUtcNow(), ct);
        }
        await snapshot.CommitAsync(ct);
        return mission;
    }
    public Task<bool> HasDeviceLogAsync(int missionId, int gatewayId, string logType, CancellationToken ct) =>
        db.MissionLogs.AnyAsync(x => x.MissionId == missionId && x.GatewayId == gatewayId && x.UserId == null && x.LogType == logType, ct);
    public Task<Zone?> GetZoneAsync(int id, CancellationToken ct) => db.Zones.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<Farm?> GetFarmAsync(int id, CancellationToken ct) => db.Farms.SingleOrDefaultAsync(x => x.Id == id, ct);
    public async Task<IReadOnlyList<SensorNode>> GetSensorsAsync(int[] ids, CancellationToken ct)
    {
        var nodes = await db.SensorNodes.FromSqlInterpolated($"SELECT * FROM sensor_nodes WHERE id = ANY ({ids}) ORDER BY id FOR UPDATE").ToListAsync(ct);
        foreach (var node in nodes)
        {
            await db.Entry(node).ReloadAsync(ct);
            node.Zone = await db.Zones.SingleAsync(x => x.Id == node.ZoneId, ct);
        }
        return nodes;
    }
    public async Task<Uav?> LockUavAsync(int id, CancellationToken ct)
    {
        var uav = await db.Uavs.FromSqlInterpolated($"SELECT * FROM uavs WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (uav is not null) await db.Entry(uav).ReloadAsync(ct);
        return uav;
    }
    public async Task<Gateway?> LockGatewayAsync(int id, CancellationToken ct)
    {
        var gateway = await db.Gateways.FromSqlInterpolated($"SELECT * FROM gateways WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (gateway is not null) await db.Entry(gateway).ReloadAsync(ct);
        return gateway;
    }
    public async Task<IReadOnlyList<string>> ReservationConflictsAsync(Mission mission, bool starting, FarmAccessScope? scope, CancellationToken ct, int? excludeServiceId = null)
    {
        var rows = db.Missions.AsNoTracking().Where(x =>
        x.Id != mission.Id && (x.Status == MissionStatus.SCHEDULED || x.Status == MissionStatus.RUNNING) &&
        ((mission.UavId != null && x.UavId == mission.UavId) || (mission.GatewayId != null && x.GatewayId == mission.GatewayId)) &&
        ((starting && x.Status == MissionStatus.RUNNING) || (x.ScheduledStartAt < mission.ScheduledEndAt && x.ScheduledEndAt > mission.ScheduledStartAt)));
        var visible = scope is null ? rows.Where(x => x.GatewayId == mission.GatewayId) : rows.ForFarms(db, scope, x => x.FarmId);
        var details = await visible.OrderBy(x => x.Id).Take(10).Select(x => new {
            x.Id, x.Name, x.Status, x.UavId, x.GatewayId, x.ScheduledStartAt, x.ScheduledEndAt }).ToArrayAsync(ct);
        var messages = details.Select(x => $"Nhiệm vụ #{x.Id} '{x.Name}' [{x.Status}] đang giữ " +
            Resources(x.UavId, x.GatewayId, mission) + $" (UTC: {x.ScheduledStartAt:yyyy-MM-dd HH:mm} đến {x.ScheduledEndAt:yyyy-MM-dd HH:mm})").ToList();
        if (await rows.CountAsync(ct) > details.Length)
            messages.Add("Còn có các lượt giữ thiết bị khác. Một số thông tin cần quyền quản trị viên để xem.");
        var tests = FlightReservation.Active(db, DateTimeOffset.UtcNow)
            .Where(x => x.UavId == mission.UavId || x.GatewayId == mission.GatewayId);
        // Flight-test management is administrator-only. Devices see only their own tests.
        if (scope is { IsAdministrator: true } || scope is null)
        {
            var allowedTests = scope is null ? tests.Where(x => x.GatewayId == mission.GatewayId) : tests;
            var testDetails = await allowedTests.OrderBy(x => x.Id).Take(10).ToArrayAsync(ct);
            messages.AddRange(testDetails.Select(x => $"Chuyến bay thử #{x.Id} [{x.Status}] đang giữ " + Resources(x.UavId, x.GatewayId, mission)));
            if (await tests.CountAsync(ct) > testDetails.Length) messages.Add("Còn có các lượt giữ thiết bị bay thử cần quản trị viên xem xét.");
        }
        else if (await tests.AnyAsync(ct)) messages.Add("Thiết bị đã được giữ cho chuyến bay thử đang hoạt động. Vui lòng liên hệ quản trị viên để biết chi tiết.");
        var services = FlightReservation.Services(db).Where(x => x.MissionId != mission.Id && x.Id != excludeServiceId &&
            ((mission.UavId != null && x.UavId == mission.UavId) || (mission.GatewayId != null && x.GatewayId == mission.GatewayId)) &&
            ((starting && (x.MissionId == null ? x.FlightStatus == "RUNNING" : db.Missions.Any(m => m.Id == x.MissionId && m.Status == MissionStatus.RUNNING))) ||
                (x.StartAt < mission.ScheduledEndAt && x.EndAt > mission.ScheduledStartAt)));
        if (await services.AnyAsync(ct))
            messages.Add("Thiết bị đã được giữ cho dịch vụ UAV đã lên lịch hoặc đang chạy. Vui lòng liên hệ quản trị viên để biết chi tiết.");
        return messages;
    }
    private static string Resources(int? uavId, int? gatewayId, Mission mission) => string.Join(" và ",
        new[] { uavId.HasValue && uavId == mission.UavId ? $"UAV #{uavId}" : null,
            gatewayId.HasValue && gatewayId == mission.GatewayId ? $"Bộ thu #{gatewayId}" : null }.Where(x => x is not null));
    public async Task ReplacePlanAsync(Mission mission, IReadOnlyList<MissionTarget> targets, IReadOnlyList<MissionWaypoint> waypoints, CancellationToken ct)
    {
        if (mission.Id != 0)
        {
            db.MissionTargets.RemoveRange(mission.Targets);
            db.MissionWaypoints.RemoveRange(mission.Waypoints);
            await db.SaveChangesAsync(ct);
        }
        mission.Targets = targets.ToList();
        mission.Waypoints = waypoints.ToList();
    }
    public void Add(Mission mission) => db.Missions.Add(mission);
    public void AddLog(MissionLog log) => db.MissionLogs.Add(log);
    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
    public async Task<PagedResult<MissionSummary>> ListAsync(MissionQuery query, FarmAccessScope scope, CancellationToken ct)
    {
        var missions = FarmAccessQuery.VisibleMissions(db, scope);
        if (query.FarmId.HasValue) missions = missions.Where(x => x.FarmId == query.FarmId);
        if (query.UavId.HasValue) missions = missions.Where(x => x.UavId == query.UavId);
        if (query.GatewayId.HasValue) missions = missions.Where(x => x.GatewayId == query.GatewayId);
        if (query.Status is not null) { var status = Enum.Parse<MissionStatus>(query.Status); missions = missions.Where(x => x.Status == status); }
        if (query.ScheduledFrom.HasValue) { var from = query.ScheduledFrom.Value.ToUniversalTime(); missions = missions.Where(x => x.ScheduledStartAt >= from); }
        if (query.ScheduledTo.HasValue) { var to = query.ScheduledTo.Value.ToUniversalTime(); missions = missions.Where(x => x.ScheduledStartAt <= to); }
        if (!string.IsNullOrWhiteSpace(query.Search)) missions = missions.Where(x => x.Name.Contains(query.Search.Trim()));
        var count = await missions.CountAsync(ct);
        var items = await missions.OrderByDescending(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new MissionSummary(x.Id, x.Name, x.FarmId, x.UavId, x.GatewayId, x.Status.ToString(), x.ScheduledStartAt, x.ScheduledEndAt, x.StartedAt, x.CompletedAt, x.ZoneId, x.CreatedByUserId, x.ExecutionMode.ToString())).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }
    public async Task<PagedResult<MissionLogResponse>> LogsAsync(int id, PageQuery query, CancellationToken ct)
    {
        var logs = db.MissionLogs.AsNoTracking().Where(x => x.MissionId == id);
        if (!string.IsNullOrWhiteSpace(query.Search)) logs = logs.Where(x => x.Message.Contains(query.Search.Trim()));
        var count = await logs.CountAsync(ct);
        var items = await logs.OrderByDescending(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new MissionLogResponse(x.Id, x.MissionId, x.UserId, x.GatewayId, x.LogType, x.Message, x.CreatedAt, x.Images.Count)).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }
    public async Task<EvidenceImageData[]> NoteImagesAsync(int missionId, int noteId, CancellationToken ct)
    {
        var note = await db.MissionLogs.AsNoTracking().Include(x => x.Images)
            .SingleOrDefaultAsync(x => x.Id == noteId && x.MissionId == missionId && x.LogType == "OPERATIONAL_NOTE", ct)
            ?? throw new NotFoundException("Không tìm thấy ghi chú nhiệm vụ.");
        return EvidenceImages.Encode(note.Images);
    }
}
