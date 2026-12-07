using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static class CropConversionInstallation
{
    internal const string SharedGatewayConflict = "Gateway còn phục vụ Zone đang thuê khác. Giữ thiết bị và các liên kết đang hoạt động.";

    internal sealed record Work(CropConversionEstimate Estimate, CropConversionPlanSnapshot Plan, bool HasOwnerAccess = true)
    {
        internal CropConversion Conversion => Estimate.Conversion;
        internal (int Key, CropConversionPlanItem Item)[] NewEquipment =>
            Plan.Items.Select((item, index) => (Key: -(index + 1), Item: item)).Where(x => x.Item.NewDevice is not null).ToArray();
    }

    internal static async Task LockForJobAsync(AppDbContext db, int jobId, CancellationToken ct)
    {
        var requestId = await db.InstallationJobs.Where(x => x.Id == jobId).Select(x => (int?)x.InstallationRequestId).SingleOrDefaultAsync(ct);
        if (requestId.HasValue) await LockForRequestAsync(db, requestId.Value, ct);
    }

    internal static async Task LockForRequestAsync(AppDbContext db, int requestId, CancellationToken ct)
    {
        var zone = await (from request in db.InstallationRequests
                          join estimate in db.Set<CropConversionEstimate>() on request.CropConversionEstimateId equals (int?)estimate.Id
                          where request.Id == requestId
                          select (int?)estimate.Conversion.ZoneId).SingleOrDefaultAsync(ct);
        if (zone is int id)
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM zones WHERE id = {id} FOR UPDATE", ct);
    }

    internal static async Task<Work> LoadAsync(AppDbContext db, InstallationRequest request, CancellationToken ct)
    {
        var estimate = await db.Set<CropConversionEstimate>().AsNoTracking().Include(x => x.Hold).ThenInclude(x => x!.Lines)
            .Include(x => x.Conversion).ThenInclude(x => x.Consultation)
            .Include(x => x.Conversion).ThenInclude(x => x.RentalZone).ThenInclude(x => x.Rental).ThenInclude(x => x.RentalContract)
            .SingleAsync(x => x.Id == request.CropConversionEstimateId, ct);
        var approved = CropConversionRepository.ReadEstimate(estimate).Plan;
        if (!approved.RequiresFieldWork || estimate.AcceptedById != request.OwnerId ||
            estimate.Conversion.Consultation.FarmId != request.FarmId ||
            ZoneExpansionRepository.Hash(estimate.SnapshotJson) != estimate.Sha256)
            throw new ConflictException("Công tác không khớp với báo giá đã được xác nhận.");
        var activeFarm = await db.Farms.AnyAsync(x => x.Id == request.FarmId && x.IsActive, ct) &&
            await FarmAccessQuery.AssignedFarmIds(db, request.OwnerId).ContainsAsync(request.FarmId, ct);
        return new(estimate, approved, activeFarm);
    }

    internal static void RequireReady(Work work, DateTimeOffset now)
    {
        if (!IsReady(work, now))
            throw new ConflictException("Công tác chuyển đổi đã hết hạn hoặc không còn đủ điều kiện thực hiện.");
    }

    internal static bool IsReady(Work work, DateTimeOffset now)
    {
        var row = work.Conversion;
        var term = row.RentalZone;
        return work.HasOwnerAccess && work.Estimate.Status == CropConversionEstimateStatus.Accepted &&
            row.Status == CropConversionStatus.ReadyForFieldWork && row.ExecutionDeadlineAt > now &&
            term.Rental.RentalContract is { Status: RentalStatus.ACTIVE } contract &&
            contract.OwnerId == row.OwnerId && contract.FarmId == row.Consultation.FarmId &&
            contract.EndAt > now && term.EndsAt > now && term.StartsAt <= now &&
            term.Rental.ActivatedAt is not null && term.ZoneId == row.ZoneId &&
            work.Plan.ZoneEndsAt == (term.EndsAt < contract.EndAt ? term.EndsAt : contract.EndAt);
    }

    internal static async Task RequireZoneEquipmentAsync(AppDbContext db, int zoneId,
        IEnumerable<int> affectedSetupIds, DateTimeOffset now, CancellationToken ct)
    {
        if (await HasSharedGatewayAsync(db, zoneId, affectedSetupIds, now, ct))
            throw new ConflictException(SharedGatewayConflict);
    }

    internal static IEnumerable<int> AffectedSetups(IEnumerable<CropConversionPlanItem> items) =>
        items.Where(x => x.Before is not null && x.Action is CropConversionAction.Remove or CropConversionAction.Replace or CropConversionAction.Relocate)
            .Select(x => x.Before!.SetupId);

    internal static async Task<bool> HasSharedGatewayAsync(AppDbContext db, int zoneId,
        IEnumerable<int> affectedSetupIds, DateTimeOffset now, CancellationToken ct)
    {
        var setupIds = affectedSetupIds.Distinct().ToArray();
        if (setupIds.Length == 0) return false;
        var assets = await db.Set<InstallationDeviceSetup>().Where(x => setupIds.Contains(x.Id))
            .Select(x => new { x.GatewayId, x.UavId }).ToArrayAsync(ct);
        var uavs = assets.Select(x => x.UavId).OfType<int>().Distinct().ToArray();
        var gateways = assets.Select(x => x.GatewayId).OfType<int>().ToHashSet();
        if (uavs.Length > 0)
            gateways.UnionWith(await db.Gateways.Where(x => x.UavId != null && uavs.Contains(x.UavId.Value))
                .Select(x => x.Id).ToArrayAsync(ct));
        if (gateways.Count == 0 && uavs.Length == 0) return false;
        var gatewayIds = gateways.ToArray();
        var registrations = db.GatewaySensorRegistrations.Where(x => x.RevokedAt == null && x.SensorNode.ZoneId != zoneId &&
            (gatewayIds.Contains(x.UavGatewayId) || gatewayIds.Contains(x.SensorGatewayId)));
        var otherZones = db.Set<ElectronicRentalZone>().Where(x => x.ZoneId != zoneId &&
            x.StartsAt <= now && x.EndsAt > now && x.Rental.ActivatedAt <= now &&
            x.Rental.RentalContract!.Status == RentalStatus.ACTIVE && x.Rental.RentalContract.StartAt <= now &&
            x.Rental.RentalContract.EndAt > now && x.Rental.Request!.Farm.IsActive);
        var linkedSetups = db.Set<InstallationDeviceSetup>().Where(x => x.ReleasedAt == null && x.StockSerial.ReleasedAt == null &&
            (x.GatewayId.HasValue && gatewayIds.Contains(x.GatewayId.Value) || x.UavId.HasValue && uavs.Contains(x.UavId.Value)));
        if (await otherZones.AnyAsync(x => registrations.Any(reg => reg.SensorNode.ZoneId == x.ZoneId) ||
            x.Serials.Any(link => (link.EffectiveAt == null || link.EffectiveAt <= now) && linkedSetups.Any(setup => setup.Id == link.SetupId)) ||
            db.Set<ElectronicRentalFarmSerial>().Any(link => link.ElectronicRentalId == x.ElectronicRentalId &&
                linkedSetups.Any(setup => setup.Id == link.SetupId)), ct))
            return true;

        // A legacy MF02 assignment can cover a registered node that has no MF01 lease row of its own.
        return await db.RentalDeviceAssignments.AnyAsync(x => x.ReturnedAt == null && x.Contract.Status == RentalStatus.ACTIVE &&
            x.Contract.StartAt <= now && x.Contract.EndAt > now && x.Contract.InstallationJob.InstallationRequest.Farm.IsActive &&
            db.InstallationDeviceAllocations.Any(a => a.Id == x.InstallationAllocationId && a.ReleasedAt == null) &&
            registrations.Any(reg => reg.SensorNode.Zone.FarmId == x.Contract.FarmId && reg.SensorNodeId == x.SensorNodeId &&
                !db.Set<ElectronicRentalZone>().Any(zone => zone.ZoneId == reg.SensorNode.ZoneId)), ct);
    }

    internal static async Task<bool> ConfigurationReadyAsync(AppDbContext db, Work work, int[] serialIds,
        CropFieldAction[] actions, CancellationToken ct)
    {
        var targets = await (from setup in db.Set<InstallationDeviceSetup>().AsNoTracking()
                             join type in db.Set<InventoryDeviceType>() on setup.StockSerial.Device.ProductId equals type.Id
                             where serialIds.Contains(setup.StockSerialId) && setup.ReleasedAt == null &&
                                 (type.DriverCode != null || type.DeploymentRole == "SENSOR_GATEWAY")
                             select new { setup.Id, type.DeploymentRole }).ToArrayAsync(ct);
        var removed = work.Plan.Items.Where(x => x.Action is CropConversionAction.Remove or CropConversionAction.Replace)
            .Select(x => x.Before!.SetupId).ToHashSet();
        var relocations = actions.Where(x => x.Latitude.HasValue && x.Longitude.HasValue).ToDictionary(x => x.SetupId);
        if (!work.Plan.Input.ConfigureZone && targets.Length == 0 && removed.Count == 0 && relocations.Count == 0) return true;
        var configurations = await db.Set<InstallationGatewayConfiguration>().AsNoTracking()
            .Where(x => x.Job.InstallationRequest.CropConversionEstimateId == work.Estimate.Id &&
                x.SupersededAt == null && x.HardwareInvalidatedAt == null && x.Registration.RevokedAt == null &&
                x.SensorGatewayAcknowledgedAt != null && x.UavGatewayAcknowledgedAt != null).ToArrayAsync(ct);
        var evidence = configurations.Select(x => (x.SensorGatewaySetupId, x.PayloadHash, Payload: System.Text.Json.JsonSerializer
                .Deserialize<FieldClusterConfiguration>(x.PayloadJson, ElectronicRentalFlow.Json)!))
            .Where(x => string.Equals(ZoneExpansionRepository.Hash(System.Text.Json.JsonSerializer.Serialize(x.Payload, ElectronicRentalFlow.Json)),
                x.PayloadHash, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (removed.Count > 0 || relocations.Count > 0)
        {
            var existing = await db.Set<InstallationGatewayConfiguration>().AsNoTracking()
                .Where(x => x.Job.InstallationRequest.CropConversionEstimateId != work.Estimate.Id &&
                    x.Registration.SensorNode.ZoneId == work.Conversion.ZoneId && x.Registration.RevokedAt == null &&
                    x.SupersededAt == null && x.HardwareInvalidatedAt == null)
                .Select(x => new { x.SensorGatewaySetupId, x.UavGatewaySetupId, x.PayloadJson }).ToArrayAsync(ct);
            foreach (var config in existing)
            {
                var payload = System.Text.Json.JsonSerializer.Deserialize<FieldClusterConfiguration>(config.PayloadJson, ElectronicRentalFlow.Json)!;
                var remaining = payload.Sensors.Where(sensor => !removed.Contains(sensor.SetupId)).Select(sensor => sensor.SetupId).ToArray();
                if (remaining.Length > 0 && (removed.Contains(config.SensorGatewaySetupId) || removed.Contains(config.UavGatewaySetupId) ||
                    payload.Sensors.Any(sensor => removed.Contains(sensor.SetupId))) &&
                    !evidence.Any(next => remaining.All(id => next.Payload.Sensors.Any(sensor => sensor.SetupId == id))))
                    return false;
                if (relocations.TryGetValue(config.SensorGatewaySetupId, out var movedGateway) &&
                    !evidence.Any(next => next.SensorGatewaySetupId == config.SensorGatewaySetupId &&
                        next.Payload.Latitude == movedGateway.Latitude && next.Payload.Longitude == movedGateway.Longitude))
                    return false;
                foreach (var sensor in payload.Sensors.Where(sensor => relocations.ContainsKey(sensor.SetupId)))
                {
                    var moved = relocations[sensor.SetupId];
                    if (!evidence.Any(next => next.Payload.Sensors.Any(revised => revised.SetupId == sensor.SetupId &&
                        revised.Latitude == moved.Latitude && revised.Longitude == moved.Longitude))) return false;
                }
            }
        }
        return (!work.Plan.Input.ConfigureZone || evidence.Any(x => x.Payload.WiringValidated)) && targets.All(target => evidence.Any(config =>
            target.DeploymentRole == "SENSOR_GATEWAY" ? config.SensorGatewaySetupId == target.Id :
                config.Payload.Sensors.Any(sensor => sensor.SetupId == target.Id)));
    }
}
