using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static partial class ElectronicServiceReplacement
{
    internal static IQueryable<ReplacementOption> Options(AppDbContext db, ServiceJob job) =>
        from incident in db.DeviceIncidents
        from claim in db.Set<ServiceMaterialSerial>()
        join request in db.Set<ServiceMaterialRequest>() on claim.RequestId equals request.Id
        join device in db.Set<InventoryDevice>() on claim.InventoryDeviceId equals device.Id
        join product in db.Set<InventoryDeviceType>() on device.ProductId equals product.Id
        where job.ElectronicAcceptance && incident.Id == job.IncidentId && incident.InstallationSetupId != null &&
            incident.InstallationSetup!.StockSerial.Device.ProductId == product.Id && device.Id != incident.InstallationSetup!.StockSerial.InventoryDeviceId &&
            request.JobId == job.Id && request.VisitNumber == job.VisitNumber && request.Status == ServiceMaterialStatus.Issued && claim.SelectedById == job.TechnicianId &&
            claim.ProductId == product.Id && claim.ReleasedAt == null && device.Status == InventoryDeviceStatus.Issued &&
            db.Set<StockMovement>().Any(m => m.ServiceMaterialSerialId == claim.Id && m.Device.Id == device.Id && m.Status == InventoryDeviceStatus.Issued) &&
            !db.Set<InstallationStockSerial>().Any(s => s.InventoryDeviceId == device.Id && s.ReleasedAt == null)
        select new ReplacementOption { MaterialSerialId = claim.Id, Code = device.DeviceCode, Name = product.Title };

    internal static async Task<DeviceIncident> RequireScopeAsync(AppDbContext db, ServiceJob job, DateTimeOffset now, CancellationToken ct)
    {
        var incident = await db.DeviceIncidents.Include(x => x.InstallationSetup!).ThenInclude(s => s.StockSerial).ThenInclude(s => s.Device)
            .Include(x => x.InstallationSetup!).ThenInclude(s => s.Channels).SingleAsync(x => x.Id == job.IncidentId, ct);
        var rentals = FarmAccessQuery.ActiveElectronicRentals(db, new FarmAccessScope(incident.ReporterId, false), now);
        if (!await rentals.AnyAsync(r => r.Id == incident.ElectronicRentalId && r.RentalContract!.FarmId == incident.FarmId &&
            (incident.InstalledZoneId == null ? r.FarmSerials.Any(s => s.SetupId == incident.InstallationSetupId) ||
                r.Zones.Any(z => z.Serials.Any(s => s.SetupId == incident.InstallationSetupId)) :
             r.Zones.Any(z => z.ZoneId == incident.InstalledZoneId && z.StartsAt <= now && now < z.EndsAt &&
                 z.Serials.Any(s => s.SetupId == incident.InstallationSetupId))), ct))
            throw new ConflictException("Quyền thuê hoặc liên kết thiết bị tại nông trại đã thay đổi.");
        return incident;
    }

    internal static async Task<string> AdvanceAsync(AppDbContext db, ServiceJob job, ServicePlan plan, ExecuteServicePlan input,
        int actor, DateTimeOffset now, CancellationToken ct)
    {
        var incident = await RequireScopeAsync(db, job, now, ct);
        var old = incident.InstallationSetup!;
        var note = input.FieldNote?.Trim();
        if (job.VisitNumber > 1 && plan.InstalledAt == null && input.ReplacementStep is "remove" or "install")
        {
            // A returned spare can be issued again on a later visit under a new claim for the same physical device.
            var currentClaim = await Options(db, job).Where(o => o.Code == plan.SpareCode)
                .Select(o => o.MaterialSerialId).SingleOrDefaultAsync(ct);
            if (currentClaim.HasValue) plan.MaterialSerialId = currentClaim;
        }
        if (input.ReplacementStep == "remove" && plan.RemovedAt == null)
        {
            await ServiceJobRental.CheckInstalledEquipmentAsync(db, job, now, ct);
            if (note is not { Length: > 0 and <= 2000 })
                throw new BusinessRuleException("Ghi tình trạng, vị trí và người đang giữ thiết bị tháo.");
            if (await db.Set<RentalRetrievalItem>().AnyAsync(x => x.SetupId == old.Id && x.Open, ct) ||
                !await Options(db, job).AnyAsync(x => x.MaterialSerialId == plan.MaterialSerialId, ct))
                throw new ConflictException("Thiết bị đang thu hồi hoặc spare không còn đủ điều kiện.");
            await GuardTestFlightAsync(db, old, ct);
            plan.EvidenceJson = await CaptureNetworkAsync(db, old, incident, now, ct);
            await RentalRetrievalRepository.ReleaseSetupAsync(db, old, actor, now, ct, replaceGatewayAcrossZones: true);
            plan.RemovedAt = now;
            plan.RemovalNote = note;
            return $"Đã tháo {old.StockSerial.Device.DeviceCode}. {note}";
        }
        if (plan.RemovedAt == null || old.ReleasedAt != plan.RemovedAt)
            throw new ConflictException("Cần ghi nhận tháo đúng serial trên phương án.");
        if (input.ReplacementStep == "install" && plan.InstalledAt == null)
        {
            if (!await Options(db, job).AnyAsync(x => x.MaterialSerialId == plan.MaterialSerialId, ct))
                throw new ConflictException("Spare không còn thuộc phiếu xuất của công việc.");
            var claim = await db.Set<ServiceMaterialSerial>().SingleAsync(x => x.Id == plan.MaterialSerialId, ct);
            var stock = new InstallationStockSerial { ServiceMaterialSerialId = claim.Id, InventoryDeviceId = claim.InventoryDeviceId };
            if (input.Latitude.HasValue != input.Longitude.HasValue || input.Latitude is < -90 or > 90 || input.Longitude is < -180 or > 180)
                throw new BusinessRuleException("Tọa độ lắp đặt không hợp lệ.");
            var setup = new InstallationDeviceSetup { StockSerial = stock, ServicePlanId = plan.Id, ZoneId = old.ZoneId, FarmId = old.FarmId,
                EquipmentScope = old.EquipmentScope, Latitude = input.Latitude ?? old.Latitude, Longitude = input.Longitude ?? old.Longitude,
                ProposedPointKey = old.ProposedPointKey, ConfirmedByUserId = actor, ConfiguredAt = now };
            if (old.SensorNodeId != null)
                await BindSensorAsync(db, old, setup, plan, actor, now, ct);
            else
            {
                var hardware = input.HardwareCode?.Trim();
                if (string.IsNullOrEmpty(hardware) || hardware.Length > 100)
                    throw new BusinessRuleException("Nhập mã phần cứng đã đăng ký của thiết bị mới.");
                if (old.GatewayId != null)
                {
                    var kind = await db.Gateways.Where(g => g.Id == old.GatewayId).Select(g => g.GatewayType).SingleAsync(ct);
                    setup.GatewayId = await db.Gateways.Where(g => g.Code == hardware && g.IsActive && g.GatewayType == kind &&
                        g.Id != old.GatewayId && (g.SerialNumber == null || g.SerialNumber == plan.SpareCode)).Select(g => (int?)g.Id).SingleOrDefaultAsync(ct);
                }
                else setup.UavId = await db.Uavs.Where(u => u.Code == hardware && u.IsActive && u.Id != old.UavId &&
                    (u.SerialNumber == null || u.SerialNumber == plan.SpareCode)).Select(u => (int?)u.Id).SingleOrDefaultAsync(ct);
                if (setup.GatewayId == null && setup.UavId == null ||
                    await db.Set<InstallationDeviceSetup>().AnyAsync(s => s.ReleasedAt == null && (setup.UavId != null && s.UavId == setup.UavId ||
                        setup.GatewayId != null && s.GatewayId == setup.GatewayId), ct) ||
                    await db.RentalDeviceAssignments.AnyAsync(s => s.ReturnedAt == null && (setup.UavId != null && s.UavId == setup.UavId ||
                        setup.GatewayId != null && s.GatewayId == setup.GatewayId), ct) ||
                    await db.InstallationDeviceAllocations.AnyAsync(s => s.ReleasedAt == null && (setup.UavId != null && s.UavId == setup.UavId ||
                        setup.GatewayId != null && s.GatewayId == setup.GatewayId), ct))
                    throw new ConflictException("Phần cứng sai loại, sai serial hoặc đang được cấp phát.");
                await RentalRetrievalRepository.GuardFlightAvailabilityAsync(db, setup.GatewayId, setup.UavId, null, now, ct);
                await GuardTestFlightAsync(db, setup, ct);
                db.Add(setup);
                await db.SaveChangesAsync(ct);
                await TransferNetworkAsync(db, old, setup, plan, actor, now, ct);
            }
            plan.InstalledAt = now;
            return $"Đã lắp {plan.SpareCode} theo phiếu vật tư #{claim.RequestId}.";
        }
        var next = await db.Set<InstallationDeviceSetup>().Include(s => s.StockSerial).ThenInclude(s => s.Device)
            .SingleOrDefaultAsync(s => s.ServicePlanId == plan.Id && s.ReleasedAt == null, ct)
            ?? throw new ConflictException("Cần ghi nhận lắp spare trước khi kiểm tra.");
        if (input.ReplacementStep == "test" && await HasSensorTestAsync(db, next, ct))
            return await PrepareTestAsync(db, plan, next, incident, actor, now, ct);
        if (input.ReplacementStep != "verify" || note is not { Length: > 0 and <= 2000 })
            throw new BusinessRuleException("Ghi bằng chứng kiểm tra MF02/KTV cho serial đã lắp.");
        await CheckEvidenceAsync(db, plan, next, ct);
        plan.CheckedAt = now;
        plan.VerifiedById = actor;
        plan.FieldVerification = note;
        plan.Status = ServicePlanStatus.EXECUTED;
        return $"Đã xác minh {plan.SpareCode}. {note}";
    }

    internal static async Task<InstallationDeviceSetup> ValidateAsync(AppDbContext db, ServiceJob job, ServicePlan plan, DateTimeOffset now, CancellationToken ct)
    {
        var incident = await RequireScopeAsync(db, job, now, ct);
        var setup = await db.Set<InstallationDeviceSetup>().Include(s => s.StockSerial).ThenInclude(s => s.Device)
            .SingleOrDefaultAsync(s => s.ServicePlanId == plan.Id && s.ReleasedAt == null && s.StockSerial.ReleasedAt == null &&
                s.StockSerial.Device.Status == InventoryDeviceStatus.Issued && s.StockSerial.ServiceMaterialSerialId == plan.MaterialSerialId, ct);
        if (setup == null || plan.CheckedAt == null || incident.InstallationSetup!.ReleasedAt != plan.RemovedAt ||
            setup.StockSerial.Device.ProductId != incident.InstallationSetup.StockSerial.Device.ProductId ||
            setup.StockSerial.Device.DeviceCode != plan.SpareCode || setup.ZoneId != incident.InstallationSetup.ZoneId ||
            setup.FarmId != incident.InstallationSetup.FarmId || (setup.GatewayId != null && !await db.Gateways.AnyAsync(g => g.Id == setup.GatewayId && g.IsActive, ct)) ||
            (setup.UavId != null && !await db.Uavs.AnyAsync(u => u.Id == setup.UavId && u.IsActive, ct)))
            throw new ConflictException("Liên kết serial hoặc kết quả kiểm thực địa đã thay đổi.");
        await CheckEvidenceAsync(db, plan, setup, ct);
        return setup;
    }

    internal static async Task ActivateAsync(AppDbContext db, ServiceJob job, ServicePlan plan, int actor, DateTimeOffset now, CancellationToken ct)
    {
        var setup = await ValidateAsync(db, job, plan, now, ct);
        var oldId = await db.DeviceIncidents.Where(i => i.Id == job.IncidentId).Select(i => i.InstallationSetupId).SingleAsync(ct);
        var zones = await db.Set<RentalInstalledSerial>().Where(s => s.SetupId == oldId)
            .Select(s => new { s.RentalZoneId, s.RentalSupplementId }).ToArrayAsync(ct);
        foreach (var zone in zones)
            db.Add(new RentalInstalledSerial { SetupId = setup.Id, RentalZoneId = zone.RentalZoneId, RentalSupplementId = zone.RentalSupplementId, EffectiveAt = now });
        var farm = await db.Set<ElectronicRentalFarmSerial>().Where(s => s.SetupId == oldId).Select(s => (int?)s.ElectronicRentalId).SingleOrDefaultAsync(ct);
        if (farm != null) db.Add(new ElectronicRentalFarmSerial { SetupId = setup.Id, ElectronicRentalId = farm.Value, EffectiveAt = now });
        setup.FunctionalCheck = true;
        var contract = await ServiceJobRental.ContractFor(db, job.Id).SingleAsync(ct);
        db.Add(new RentalHistory { ContractId = contract.Id, StartAt = contract.StartAt, EndAt = contract.EndAt,
            CreatedAt = now, Action = "DEVICE_REPLACED", UserId = actor, Note = $"Đã mở quyền cho {plan.SpareCode} theo công việc #{job.Id}." });
    }
}
