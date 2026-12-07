using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Missions;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class RentalRetrievalRepository
{
    public sealed record FlightTarget(int Id, string Name);
    public sealed record FlightEquipment(int UavId, string Uav, int GatewayId, string Gateway, FlightTarget[] Targets);

    private IQueryable<ElectronicRentalZone> SharedFlightZones(int farm, DateTimeOffset now) =>
        CurrentTerms(farm, now).Where(t => t.StartsAt <= now && db.GatewaySensorRegistrations.Any(r => r.RevokedAt == null &&
            r.SensorNode.ZoneId == t.ZoneId && r.SensorNode.IsActive &&
            db.Set<InstallationDeviceSetup>().Any(s => s.EquipmentScope == "FARM" &&
                s.FarmId == farm && s.ReleasedAt == null && s.GatewayId == r.UavGatewayId)));

    private async Task<TermView[]> RequiredFlightsAsync(RentalZoneRetrieval row, DateTimeOffset now, CancellationToken ct)
    {
        if (!row.Items.Any(x => x.ZoneId != null && x.RemovedAt != null)) return [];
        var history = await db.Set<RentalRetrievalEvent>().AsNoTracking().Where(x => x.RetrievalId == row.Id &&
            x.Action == "serial-outcome" && x.PayloadJson != null).Select(x => x.PayloadJson!).ToArrayAsync(ct);
        var pinned = history.SelectMany(x => Read<FlightRequirements>(x).RequiredFlightZones ?? []).Distinct().ToArray();
        var sharedZones = SharedFlightZones(row.FarmId, now).Select(x => x.ZoneId);
        var zones = from t in CurrentTerms(row.FarmId, now)
                    join z in db.Zones on t.ZoneId equals z.Id
                    where t.StartsAt <= now && (pinned.Contains(t.ZoneId) || sharedZones.Contains(t.ZoneId))
                    orderby z.Name
                    select new TermView(z.Id, z.Name, t.EndsAt, null, false);
        return (await zones.ToArrayAsync(ct)).DistinctBy(x => x.ZoneId).ToArray();
    }

    private sealed record FlightRequirements(int[]? RequiredFlightZones);

    public async Task<FlightEquipment[]> FlightEquipmentAsync(int id, int zoneId, int actor, CancellationToken ct)
    {
        var admin = await AuthorizeAsync(actor, false, ct);
        var row = await LoadAsync(id, ct);
        if (!admin && row.Trip.TechnicianId != actor) throw AccessDeniedException.OutsideScope();
        if (!(await RequiredFlightsAsync(row, clock.GetUtcNow(), ct)).Any(z => z.ZoneId == zoneId)) return [];
        return await FlightEquipmentAsync(row.FarmId, zoneId, ct);
    }

    private async Task<FlightEquipment[]> FlightEquipmentAsync(int farm, int zone, CancellationToken ct)
    {
        var registrations = await (from r in db.GatewaySensorRegistrations.AsNoTracking()
            join g in db.Gateways on r.UavGatewayId equals g.Id
            join u in db.Uavs on g.UavId equals (int?)u.Id
            where r.RevokedAt == null && g.IsActive && u.IsActive && r.SensorNode.IsActive && r.SensorNode.ZoneId == zone &&
                db.Set<InstallationDeviceSetup>().Any(s => s.FarmId == farm && s.GatewayId == g.Id && s.ReleasedAt == null)
            select new { UavId = u.Id, UavName = u.Name, GatewayId = g.Id, GatewayName = g.Name, SensorId = r.SensorNodeId, SensorName = r.SensorNode.Name })
            .ToArrayAsync(ct);
        return registrations.GroupBy(x => new { x.UavId, x.UavName, x.GatewayId, x.GatewayName })
            .Select(g => new FlightEquipment(g.Key.UavId, g.Key.UavName, g.Key.GatewayId, g.Key.GatewayName,
                g.DistinctBy(x => x.SensorId).OrderBy(x => x.SensorId).Select(x => new FlightTarget(x.SensorId, x.SensorName)).ToArray())).ToArray();
    }

    public async Task AuthorizeFlightPlanAsync(int id, int actor, MissionRequest plan, CancellationToken ct)
    {
        if (await AuthorizeAsync(actor, false, ct)) throw AccessDeniedException.OutsideScope();
        var row = await LoadAsync(id, ct);
        if (row.Trip.TechnicianId != actor) throw AccessDeniedException.OutsideScope();
        var now = clock.GetUtcNow();
        if (row.Status is not (RentalRetrievalStatus.OnSite or RentalRetrievalStatus.RevisionRequested) ||
            row.Trip.ReturnStartedAt != null || row.Items.Any(x => x.Outcome == RentalRetrievalOutcome.Pending) ||
            row.FarmId != plan.FarmId || plan.ZoneId is not int zone || plan.ScheduledStartAt is null || plan.ScheduledEndAt is null ||
            plan.ScheduledEndAt > row.TripEndAt || !(await RequiredFlightsAsync(row, now, ct)).Any(z => z.ZoneId == zone))
            throw new ConflictException("Chỉ lập chuyến kiểm tra Zone còn thuê sau khi đã ghi nhận từng serial, trong giờ công tác.");
        var equipment = (await FlightEquipmentAsync(row.FarmId, zone, ct)).SingleOrDefault(x => x.UavId == plan.UavId && x.GatewayId == plan.GatewayId);
        var targets = plan.TargetSensorIds();
        if (equipment is null || targets.Length == 0 || !targets.All(id => equipment.Targets.Any(t => t.Id == id)))
            throw new ConflictException("Chọn UAV/Gateway hợp lệ và các cảm biến đã đăng ký của Zone.");
    }

    internal static async Task<int> RequireFlightTermAsync(AppDbContext store, Mission mission, DateTimeOffset now, CancellationToken ct)
    {
        if (mission.ZoneId is not int zone || mission.RentalRetrievalId is not int retrieval ||
            !await store.Set<RentalZoneRetrieval>().AnyAsync(x => x.Id == retrieval && x.FarmId == mission.FarmId &&
                x.Trip.TechnicianId == mission.CreatedByUserId && x.Trip.InstallationStartedAt != null && x.Trip.ReturnStartedAt == null &&
                (x.Status == RentalRetrievalStatus.OnSite || x.Status == RentalRetrievalStatus.RevisionRequested), ct) ||
            !await store.UserRoles.AnyAsync(x => x.UserId == mission.CreatedByUserId && x.User.IsActive && x.Role.Name == RoleNames.Technician, ct))
            throw new ConflictException("Chuyến bay kỹ thuật không còn thuộc công tác hiện trường hợp lệ.");
        return await store.Set<ElectronicRentalZone>().Where(x => x.ZoneId == zone && x.StartsAt <= now && x.EndsAt > now &&
            x.Rental.ActivatedAt != null && x.Rental.CancellationJson == null && x.Rental.RentalContract!.FarmId == mission.FarmId &&
            x.Rental.RentalContract.Status == RentalStatus.ACTIVE)
            .OrderByDescending(x => x.EndsAt).Select(x => (int?)x.Rental.RentalContract!.OwnerId)
            .FirstOrDefaultAsync(ct) ?? throw new ConflictException("Zone kiểm tra không còn kỳ thuê hoạt động.");
    }

    private async Task RequireFlightsPassedAsync(RentalZoneRetrieval row, DateTimeOffset now, CancellationToken ct)
    {
        var after = row.Items.Max(x => x.RemovedAt);
        foreach (var zone in await RequiredFlightsAsync(row, now, ct))
        {
            var equipment = await FlightEquipmentAsync(row.FarmId, zone.ZoneId, ct);
            var expected = equipment.SelectMany(e => e.Targets).Select(t => t.Id).Distinct().ToArray();
            var passed = await db.MissionTargets.AsNoTracking().Where(t => t.Mission.RentalRetrievalId == row.Id &&
                t.Mission.ZoneId == zone.ZoneId && t.Mission.Status == MissionStatus.COMPLETED && t.Mission.StartedAt >= after &&
                t.Status == MissionTargetStatus.COLLECTED &&
                !t.Mission.Targets.Any(failed => failed.Status != MissionTargetStatus.COLLECTED) &&
                db.SensorReadings.Any(s => s.MissionId == t.MissionId && s.HistoricalZoneId == zone.ZoneId &&
                    s.Purpose == SensorReadingPurpose.Operational && s.IsValid && s.MeasuredAt >= t.Mission.StartedAt &&
                    s.HistoricalSensorNodeId == t.SensorNodeId)).Select(t => t.SensorNodeId).Distinct().ToArrayAsync(ct);
            if (expected.Length == 0 || !expected.All(passed.Contains))
                throw new ConflictException($"Thiếu kết quả bay hoặc số đo hợp lệ sau thu hồi tại {zone.Name}.");
        }
    }
}
