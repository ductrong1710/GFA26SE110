using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

/// <summary>Reads entitlement evidence from the MF01 and MF02 records without creating a third contract store.</summary>
public sealed class RentalEntitlementRepository(AppDbContext db) : IRentalEntitlementRepository
{
    public async Task<RentalEntitlementFacts> ReadFactsAsync(RentalEntitlementRequest request, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var owner = await db.Users.AsNoTracking().Where(x => x.Id == request.OwnerId)
            .Select(x => new { x.IsActive, IsOwner = x.UserRoles.Any(r => r.Role.Name == RoleNames.FarmOwner) }).SingleOrDefaultAsync(ct);
        var farm = await db.Farms.AsNoTracking().Where(x => x.Id == request.FarmId).Select(x => x.IsActive).SingleOrDefaultAsync(ct);
        var ownerOfFarm = owner is { IsActive: true, IsOwner: true } && await db.UserFarms.AnyAsync(x =>
            x.UserId == request.OwnerId && x.FarmId == request.FarmId, ct);

        var (resourceExists, _, resourceActive, zoneId) = await ReadResourceAsync(request, ct);
        if (!resourceExists)
            return new(farm, owner?.IsActive == true, ownerOfFarm, false, false, []);
        var facts = new List<RentalEntitlementEvidence>();
        var farmScoped = request.Resource is RentalEntitlementResource.Uav or RentalEntitlementResource.UavGateway;
        var gaps = db.Set<RentalRenewal>().Where(x => x.Status == RentalRenewalStatus.Completed &&
            x.OldEndsAt <= request.At && x.EffectiveFrom > request.At);
        var farmWithRights = db.Set<ElectronicRentalZone>().Where(z => z.StartsAt <= request.At && z.EndsAt > request.At &&
            !gaps.Any(gap => gap.RentalZoneId == z.Id)).Select(z => z.ElectronicRentalId);
        var mf01Rows = from rentalZone in db.Set<ElectronicRentalZone>().AsNoTracking()
                       from installed in rentalZone.Serials
                       let setup = installed.Setup
                       where (installed.EffectiveAt == null || installed.EffectiveAt <= request.At) && setup.ReleasedAt == null && setup.FunctionalCheck && setup.StockSerial.ReleasedAt == null &&
                           setup.StockSerial.Device.Status == InventoryDeviceStatus.Issued &&
                           rentalZone.Rental.ActivatedAt != null && rentalZone.Rental.RentalContract != null &&
                           (rentalZone.Rental.RentalContract.Status == RentalStatus.ACTIVE || rentalZone.Rental.RentalContract.Status == RentalStatus.EXPIRED && rentalZone.Rental.RentalContract.EndAt <= now) &&
                           rentalZone.Rental.RentalContract.FarmId == request.FarmId &&
                           rentalZone.Rental.RentalContract.OwnerId == request.OwnerId &&
                           rentalZone.Rental.RentalContract.InstallationJob.InstallationRequest.Farm.IsActive &&
                           (farmScoped
                               ? !gaps.Any(gap => gap.ElectronicRentalId == rentalZone.ElectronicRentalId) ||
                                 farmWithRights.Contains(rentalZone.ElectronicRentalId)
                               : !gaps.Any(gap => gap.RentalZoneId == rentalZone.Id)) &&
                           (request.Resource == RentalEntitlementResource.Uav && setup.UavId == request.ResourceId ||
                            (request.Resource == RentalEntitlementResource.UavGateway || request.Resource == RentalEntitlementResource.SensorGateway) && setup.GatewayId == request.ResourceId ||
                            request.Resource == RentalEntitlementResource.SensorNode && setup.SensorNodeId == request.ResourceId ||
                            request.Resource == RentalEntitlementResource.SensorChannel && setup.Channels.Any(c => c.SensorChannelId == request.ResourceId && c.ReleasedAt == null) ||
                            request.Resource == RentalEntitlementResource.DeviceSerial && setup.StockSerialId == request.ResourceId)
                       select new { RentalZone = rentalZone, Setup = setup, installed.EffectiveAt };

        var activeMf01 = await mf01Rows.Select(x => new RentalEntitlementEvidence(
            RentalEntitlementSource.Mf01,
            x.RentalZone.Rental.RentalContract!.FarmId,
            x.RentalZone.Rental.RentalContract.OwnerId,
            x.EffectiveAt > x.RentalZone.Rental.RentalContract.StartAt ? x.EffectiveAt.Value : x.RentalZone.Rental.RentalContract.StartAt,
            x.RentalZone.Rental.RentalContract.EndAt,
            x.RentalZone.Rental.RentalContract.Status == RentalStatus.ACTIVE || x.RentalZone.Rental.RentalContract.Status == RentalStatus.EXPIRED && x.RentalZone.Rental.RentalContract.EndAt <= now,
            x.RentalZone.Rental.ActivatedAt != null,
            resourceActive,
            x.Setup.ReleasedAt != null || x.Setup.StockSerial.ReleasedAt != null || x.Setup.StockSerial.Device.Status != InventoryDeviceStatus.Issued,
            x.Setup.FunctionalCheck,
            x.Setup.StockSerial.Device.Status == InventoryDeviceStatus.Issued,
            x.RentalZone.ZoneId,
            x.EffectiveAt ?? x.RentalZone.StartsAt,
            x.RentalZone.EndsAt,
            request.Resource != RentalEntitlementResource.SensorChannel || x.Setup.Channels.Any(c => c.SensorChannelId == request.ResourceId && c.ReleasedAt == null &&
                db.SensorChannels.Any(sc => sc.Id == c.SensorChannelId && sc.IsActive)),
            request.Resource == RentalEntitlementResource.SensorChannel && x.Setup.Channels.Any(c => c.SensorChannelId == request.ResourceId &&
                    db.SensorChannels.Any(sc => sc.Id == c.SensorChannelId && (sc.PendingRentalSupplementId != null || sc.PendingCropConversionId != null))),
            x.RentalZone.Rental.RentalContract!.Id,
            x.Setup.Id,
            x.Setup.StockSerialId,
            request.Resource == RentalEntitlementResource.SensorChannel ? x.Setup.StockSerial.Device.DeviceCode : null)).ToListAsync(ct);
        facts.AddRange(activeMf01);

        var farmMf01Rows = db.Set<ElectronicRentalFarmSerial>().AsNoTracking().Where(x =>
            x.Rental.ActivatedAt != null && x.Rental.RentalContract != null &&
            (!gaps.Any(gap => gap.ElectronicRentalId == x.ElectronicRentalId) || farmWithRights.Contains(x.ElectronicRentalId)) &&
            (x.Rental.RentalContract.Status == RentalStatus.ACTIVE || x.Rental.RentalContract.Status == RentalStatus.EXPIRED && x.Rental.RentalContract.EndAt <= now) &&
            x.Rental.RentalContract.FarmId == request.FarmId &&
            x.Rental.RentalContract.OwnerId == request.OwnerId && x.Rental.Request!.Farm.IsActive &&
            x.Setup.ReleasedAt == null && x.Setup.FunctionalCheck && x.Setup.StockSerial.ReleasedAt == null &&
            x.Setup.StockSerial.Device.Status == InventoryDeviceStatus.Issued &&
            (request.Resource == RentalEntitlementResource.Uav && x.Setup.UavId == request.ResourceId ||
             request.Resource == RentalEntitlementResource.UavGateway && x.Setup.GatewayId == request.ResourceId));
        var activeFarmMf01 = await farmMf01Rows.Where(x => x.EffectiveAt == null || x.EffectiveAt <= request.At).Select(x => new RentalEntitlementEvidence(
            RentalEntitlementSource.Mf01,
            x.Rental.RentalContract!.FarmId,
            x.Rental.RentalContract.OwnerId,
            x.EffectiveAt > x.Rental.RentalContract.StartAt ? x.EffectiveAt.Value : x.Rental.RentalContract.StartAt,
            x.Rental.RentalContract.EndAt,
            x.Rental.RentalContract.Status == RentalStatus.ACTIVE || x.Rental.RentalContract.Status == RentalStatus.EXPIRED && x.Rental.RentalContract.EndAt <= now,
            x.Rental.ActivatedAt != null,
            resourceActive,
            x.Setup.ReleasedAt != null || x.Setup.StockSerial.ReleasedAt != null || x.Setup.StockSerial.Device.Status != InventoryDeviceStatus.Issued,
            x.Setup.FunctionalCheck,
            x.Setup.StockSerial.Device.Status == InventoryDeviceStatus.Issued,
            null,
            x.EffectiveAt,
            null,
            true,
            false,
            x.Rental.RentalContract!.Id,
            x.Setup.Id,
            x.Setup.StockSerialId, null)).ToListAsync(ct);
        facts.AddRange(activeFarmMf01);

        // A pending setup also claims the asset; it cannot fall through to a broader legacy assignment.
        var pendingMf01Claim = await db.Set<InstallationDeviceSetup>().AsNoTracking().AnyAsync(s =>
            s.ReleasedAt == null && s.StockSerial.ReleasedAt == null &&
            (request.Resource == RentalEntitlementResource.Uav && s.UavId == request.ResourceId ||
             (request.Resource == RentalEntitlementResource.UavGateway || request.Resource == RentalEntitlementResource.SensorGateway) && s.GatewayId == request.ResourceId ||
             request.Resource == RentalEntitlementResource.SensorNode && s.SensorNodeId == request.ResourceId ||
             request.Resource == RentalEntitlementResource.SensorChannel && s.Channels.Any(c => c.SensorChannelId == request.ResourceId) ||
             request.Resource == RentalEntitlementResource.DeviceSerial && s.StockSerialId == request.ResourceId) &&
            (s.ServicePlanId != null || s.StockSerial.Report.Job.InstallationRequest.RentalSupplementId != null ||
             s.StockSerial.Report.Job.InstallationRequest.CropConversionEstimateId != null ||
             db.Set<ElectronicRental>().Any(r => r.ProposalId == s.StockSerial.Report.Job.InstallationRequest.ProposalId) ||
             db.Set<RentalZoneExpansion>().Any(e => e.ProposalId == s.StockSerial.Report.Job.InstallationRequest.ProposalId)), ct);
        var linkedZoneMf01Claim = await (from rentalZone in db.Set<ElectronicRentalZone>()
            from x in rentalZone.Serials
            select x).AnyAsync(x => x.Setup.ReleasedAt == null &&
            (request.Resource == RentalEntitlementResource.Uav && x.Setup.UavId == request.ResourceId ||
             (request.Resource == RentalEntitlementResource.UavGateway || request.Resource == RentalEntitlementResource.SensorGateway) && x.Setup.GatewayId == request.ResourceId ||
             request.Resource == RentalEntitlementResource.SensorNode && x.Setup.SensorNodeId == request.ResourceId ||
             request.Resource == RentalEntitlementResource.SensorChannel && x.Setup.Channels.Any(c => c.SensorChannelId == request.ResourceId) ||
             request.Resource == RentalEntitlementResource.DeviceSerial && x.Setup.StockSerialId == request.ResourceId), ct);
        var linkedFarmMf01Claim = (request.Resource is RentalEntitlementResource.Uav or RentalEntitlementResource.UavGateway) &&
            await db.Set<ElectronicRentalFarmSerial>().AnyAsync(x => x.Setup.ReleasedAt == null &&
                (request.Resource == RentalEntitlementResource.Uav && x.Setup.UavId == request.ResourceId ||
                 request.Resource == RentalEntitlementResource.UavGateway && x.Setup.GatewayId == request.ResourceId), ct);
        var linkedMf01Claim = linkedZoneMf01Claim || linkedFarmMf01Claim;

        var mf02Rows = db.RentalDeviceAssignments.AsNoTracking().Where(x => x.ReturnedAt == null &&
            (x.Contract.Status == RentalStatus.ACTIVE || x.Contract.Status == RentalStatus.EXPIRED && x.Contract.EndAt <= now) &&
            x.Contract.FarmId == request.FarmId && x.Contract.OwnerId == request.OwnerId &&
            x.Contract.InstallationJob.InstallationRequest.Farm.IsActive &&
            db.InstallationDeviceAllocations.Any(a => a.Id == x.InstallationAllocationId && a.ReleasedAt == null) &&
            (request.Resource == RentalEntitlementResource.Uav && x.UavId == request.ResourceId ||
             (request.Resource == RentalEntitlementResource.UavGateway || request.Resource == RentalEntitlementResource.SensorGateway) && x.GatewayId == request.ResourceId ||
             request.Resource == RentalEntitlementResource.SensorNode && x.SensorNodeId == request.ResourceId ||
             request.Resource == RentalEntitlementResource.SensorChannel && db.SensorChannels.Any(channel =>
                 channel.Id == request.ResourceId && channel.SensorNodeId == x.SensorNodeId && channel.IsActive)));
        var mf02 = await mf02Rows.Select(x => new RentalEntitlementEvidence(
            RentalEntitlementSource.Mf02, x.Contract.FarmId, x.Contract.OwnerId, x.Contract.StartAt, x.Contract.EndAt,
            x.Contract.Status == RentalStatus.ACTIVE || x.Contract.Status == RentalStatus.EXPIRED && x.Contract.EndAt <= now, true,
            resourceActive,
            false, true, true,
            request.Resource == RentalEntitlementResource.SensorNode || request.Resource == RentalEntitlementResource.SensorGateway ||
                request.Resource == RentalEntitlementResource.SensorChannel ? zoneId : null,
            x.Contract.StartAt, x.Contract.EndAt, true, false, x.ContractId,
            null, null, null)).ToListAsync(ct);
        facts.AddRange(mf02);

        var resourceFarmMatches = resourceExists && (farmScoped
            ? facts.Any(x => x.FarmId == request.FarmId) || await db.RentalDeviceAssignments.AnyAsync(x => x.ReturnedAt == null && x.Contract.FarmId == request.FarmId &&
                (request.Resource == RentalEntitlementResource.Uav ? x.UavId == request.ResourceId : x.GatewayId == request.ResourceId), ct) ||
                await db.Set<InstallationDeviceSetup>().AnyAsync(s => s.ReleasedAt == null && db.Zones.Any(z => z.Id == s.ZoneId && z.FarmId == request.FarmId) &&
                    (request.Resource == RentalEntitlementResource.Uav ? s.UavId == request.ResourceId : s.GatewayId == request.ResourceId), ct)
            : zoneId is int z && await db.Zones.AnyAsync(x => x.Id == z && x.FarmId == request.FarmId, ct));

        var pendingNode = request.Resource == RentalEntitlementResource.SensorNode
            ? await db.SensorNodes.AnyAsync(x => x.Id == request.ResourceId && (x.PendingRentalSupplementId != null || x.PendingCropConversionId != null), ct)
            : request.Resource == RentalEntitlementResource.SensorChannel
                ? await db.SensorChannels.AnyAsync(x => x.Id == request.ResourceId && (x.PendingRentalSupplementId != null ||
                    x.SensorNode.PendingRentalSupplementId != null || x.PendingCropConversionId != null || x.SensorNode.PendingCropConversionId != null), ct)
                : false;
        return new(farm, owner?.IsActive == true, ownerOfFarm, resourceFarmMatches,
            pendingMf01Claim || linkedMf01Claim || pendingNode, facts, zoneId);
    }

    private async Task<(bool Exists, bool FarmMatches, bool Active, int? ZoneId)> ReadResourceAsync(RentalEntitlementRequest request, CancellationToken ct)
    {
        switch (request.Resource)
        {
            case RentalEntitlementResource.Uav:
                var uav = await db.Uavs.AsNoTracking().Where(x => x.Id == request.ResourceId).Select(x => new { x.IsActive }).SingleOrDefaultAsync(ct);
                return (uav is not null, true, uav?.IsActive == true, null);
            case RentalEntitlementResource.UavGateway:
            case RentalEntitlementResource.SensorGateway:
                var gateway = await db.Gateways.AsNoTracking().Where(x => x.Id == request.ResourceId).Select(x => new
                {
                    x.IsActive,
                    x.GatewayType,
                    ZoneId = db.Set<InstallationDeviceSetup>().Where(s => s.GatewayId == x.Id && s.ReleasedAt == null).Select(s => (int?)s.ZoneId).FirstOrDefault()
                }).SingleOrDefaultAsync(ct);
                var gatewayTypeOkay = gateway is not null && (request.Resource == RentalEntitlementResource.UavGateway
                    ? gateway.GatewayType == "UAV_GATEWAY" : gateway.GatewayType == "SENSOR_GATEWAY");
                return (gatewayTypeOkay, true, gatewayTypeOkay && gateway!.IsActive,
                    request.Resource == RentalEntitlementResource.SensorGateway ? gateway?.ZoneId : null);
            case RentalEntitlementResource.SensorNode:
                var node = await db.SensorNodes.AsNoTracking().Where(x => x.Id == request.ResourceId).Select(x => new { x.IsActive, x.ZoneId, FarmId = x.Zone.FarmId }).SingleOrDefaultAsync(ct);
                return (node is not null, node?.FarmId == request.FarmId, node?.IsActive == true, node?.ZoneId);
            case RentalEntitlementResource.SensorChannel:
                var channel = await db.SensorChannels.AsNoTracking().Where(x => x.Id == request.ResourceId).Select(x => new
                {
                    ChannelActive = x.IsActive,
                    NodeActive = x.SensorNode.IsActive,
                    x.SensorNode.ZoneId,
                    FarmId = x.SensorNode.Zone.FarmId
                }).SingleOrDefaultAsync(ct);
                return (channel is not null, channel?.FarmId == request.FarmId, channel is { ChannelActive: true, NodeActive: true }, channel?.ZoneId);
            case RentalEntitlementResource.DeviceSerial:
                var serial = await db.Set<InstallationStockSerial>().AsNoTracking().Where(x => x.Id == request.ResourceId).Select(x => new
                {
                    Released = x.ReleasedAt != null,
                    x.Device.Status,
                    FarmId = x.ServiceMaterialSerialId == null ? (int?)x.Report.Job.InstallationRequest.FarmId : db.Set<InstallationDeviceSetup>().Where(s => s.StockSerialId == x.Id).Select(s => (int?)s.ServicePlan!.Job.Incident!.FarmId).SingleOrDefault(),
                    ZoneId = db.Set<InstallationDeviceSetup>().Where(s => s.StockSerialId == x.Id && s.ReleasedAt == null).Select(s => (int?)s.ZoneId).FirstOrDefault()
                }).SingleOrDefaultAsync(ct);
                return (serial is not null, serial?.FarmId == request.FarmId, serial?.Status == InventoryDeviceStatus.Issued && serial.Released == false, serial?.ZoneId);
            default:
                return (false, false, false, null);
        }
    }
}
