using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static class ReportableRentalEquipment
{
    internal static IQueryable<RentalContract> LegacyContracts(AppDbContext db, int ownerId)
    {
        var farms = FarmAccessQuery.AssignedFarmIds(db, ownerId);
        return db.RentalContracts.AsNoTracking().Where(x =>
            x.OwnerId == ownerId && farms.Contains(x.FarmId) && x.InstallationJob.InstallationRequest.Farm.IsActive &&
            x.Status != RentalStatus.ENDED &&
            !db.Set<ElectronicRental>().Any(r => r.RentalContractId == x.Id));
    }

    internal static IQueryable<RentalDeviceAssignment> UnclaimedLegacyDevices(AppDbContext db)
    {
        var claims = FarmAccessQuery.Mf01ClaimedSetups(db);
        return from assignment in db.RentalDeviceAssignments.AsNoTracking()
               join allocation in db.InstallationDeviceAllocations on assignment.InstallationAllocationId equals allocation.Id
               where assignment.ReturnedAt == null && allocation.ReleasedAt == null &&
                   !claims.Any(s => (s.ReleasedAt == null || allocation.AllocatedAt <= s.ReleasedAt) &&
                       (assignment.UavId != null && s.UavId == assignment.UavId ||
                        assignment.GatewayId != null && s.GatewayId == assignment.GatewayId ||
                        assignment.SensorNodeId != null && s.SensorNodeId == assignment.SensorNodeId))
               select assignment;
    }

    internal static IQueryable<RentalDeviceAssignment> EligibleServiceAssignments(AppDbContext db, int farmId) =>
        UnclaimedLegacyDevices(db).Where(x => x.Contract.FarmId == farmId && x.Contract.Status != RentalStatus.ENDED &&
            !db.Set<ElectronicRental>().Any(r => r.RentalContractId == x.ContractId));

    internal sealed class ElectronicDevice
    {
        public int ElectronicRentalId { get; init; }
        public int SetupId { get; init; }
        public int StockSerialId { get; init; }
        public int FarmId { get; init; }
        public int? ZoneId { get; init; }
        public ReportableDevice Device { get; init; } = null!;
    }

    internal static IQueryable<ElectronicDevice> ElectronicDevices(AppDbContext db, int ownerId, int contractId, DateTimeOffset now)
    {
        var contracts = FarmAccessQuery.ActiveElectronicRentals(db, new FarmAccessScope(ownerId, false), now);
        var heartbeatCutoff = now.AddSeconds(-GatewayPresence.TimeoutSeconds);
        return from rental in contracts.AsNoTracking()
               where rental.RentalContractId == contractId
               let farm = rental.Request!.Farm
               from setup in db.Set<InstallationDeviceSetup>().AsNoTracking()
               let source = setup.StockSerial.Report.Job.InstallationRequest
               where setup.ReleasedAt == null && setup.StockSerial.ReleasedAt == null &&
                   (setup.StockSerial.Device.Status == InventoryDeviceStatus.Issued ||
                    setup.StockSerial.Device.Status == InventoryDeviceStatus.Damaged ||
                    setup.StockSerial.Device.Status == InventoryDeviceStatus.WaitingRepair) &&
                   (setup.ServicePlanId != null ? setup.ServicePlan!.Job.Incident!.ElectronicRentalId == rental.Id : source.FarmId == farm.Id && source.OwnerId == ownerId) && rental.RentalContract!.FarmId == farm.Id
               join type in db.Set<InventoryDeviceType>() on setup.StockSerial.Device.ProductId equals type.Id
               join uav in db.Uavs on setup.UavId equals (int?)uav.Id into uavs
               from uav in uavs.DefaultIfEmpty()
               join gateway in db.Gateways on setup.GatewayId equals (int?)gateway.Id into gateways
               from gateway in gateways.DefaultIfEmpty()
               join node in db.SensorNodes on setup.SensorNodeId equals (int?)node.Id into nodes
               from node in nodes.DefaultIfEmpty()
               join zone in db.Zones on setup.ZoneId equals (int?)zone.Id into zones
               from zone in zones.DefaultIfEmpty()
               let farmScoped = uav != null || gateway != null && gateway.GatewayType == GatewayTypes.Uav
               let zoneMatches = zone != null && zone.FarmId == farm.Id
               where farmScoped
                   ? setup.EquipmentScope == "FARM" && setup.FarmId == farm.Id && setup.ZoneId == null &&
                       rental.FarmSerials.Any(x => x.SetupId == setup.Id) ||
                     setup.EquipmentScope == "ZONE" && zoneMatches &&
                       rental.Zones.Any(z => z.ZoneId == setup.ZoneId && z.Serials.Any(x => x.SetupId == setup.Id))
                   : setup.EquipmentScope == "ZONE" && zoneMatches &&
                       (gateway != null && gateway.GatewayType == GatewayTypes.Sensor ||
                        node != null && node.ZoneId == setup.ZoneId && node.PendingRentalSupplementId == null) &&
                       rental.Zones.Any(z => z.ZoneId == setup.ZoneId && z.StartsAt <= now && now < z.EndsAt &&
                           z.Serials.Any(x => x.SetupId == setup.Id))
               let state = uav != null ? uav.Status : node != null ? node.Status :
                   gateway!.IsActive && gateway.LastSeenAt >= heartbeatCutoff && gateway.LastSeenAt <= now ? "ONLINE" : "OFFLINE"
               let active = uav != null ? uav.IsActive : node != null ? node.IsActive : gateway!.IsActive
               select new ElectronicDevice
               {
                   ElectronicRentalId = rental.Id,
                   SetupId = setup.Id,
                   StockSerialId = setup.StockSerialId,
                   FarmId = farm.Id,
                   ZoneId = farmScoped ? null : setup.ZoneId,
                   Device = new ReportableDevice(setup.StockSerialId, type.Title, type.Sku, setup.StockSerial.Device.DeviceCode,
                       setup.StockSerial.Device.Status == InventoryDeviceStatus.Damaged || !setup.FunctionalCheck ? "FAULTY" :
                       setup.StockSerial.Device.Status == InventoryDeviceStatus.WaitingRepair ? "WAITING_REPAIR" :
                       !active && state == "ONLINE" ? "OFFLINE" : state, farm.Id, farm.Name,
                       farmScoped ? null : setup.ZoneId, farmScoped ? null : zone!.Name,
                       uav != null ? "UAV" : gateway != null ? gateway.GatewayType : "SENSOR",
                       setup.UavId, setup.GatewayId, setup.SensorNodeId, null)
               };
    }

    internal static async Task RequireCurrentAsync(AppDbContext db, DeviceIncident incident, DateTimeOffset now, CancellationToken ct)
    {
        var contractId = await db.Set<ElectronicRental>().Where(x => x.Id == incident.ElectronicRentalId)
            .Select(x => x.RentalContractId).SingleAsync(ct);
        if (contractId is null || !await ElectronicDevices(db, incident.ReporterId, contractId.Value, now)
                .AnyAsync(x => x.SetupId == incident.InstallationSetupId && x.FarmId == incident.FarmId &&
                    x.ZoneId == incident.InstalledZoneId, ct))
            throw new BusinessRuleException("Thiết bị không còn thuộc phạm vi thuê của yêu cầu này.");
    }

    internal static Task<IncidentInstalledDevice?> IncidentDeviceAsync(AppDbContext db, int incidentId, CancellationToken ct) =>
        (from incident in db.DeviceIncidents.AsNoTracking()
         where incident.Id == incidentId && incident.InstallationSetupId != null
         join farm in db.Farms on incident.FarmId equals farm.Id
         join type in db.Set<InventoryDeviceType>() on incident.InstallationSetup!.StockSerial.Device.ProductId equals type.Id
         select new IncidentInstalledDevice(incident.ElectronicRental!.RentalContractId!.Value, incident.ElectronicRentalId!.Value,
             incident.InstallationSetup!.StockSerialId, type.Title, type.Sku, incident.DeviceCode,
             farm.Name, incident.InstalledZoneId, incident.InstalledZone == null ? null : incident.InstalledZone.Name,
             incident.InstallationSetup.SensorNodeId != null ? "SENSOR" : incident.InstallationSetup.UavId != null ? "UAV" : "GATEWAY"))
        .SingleOrDefaultAsync(ct);
}
