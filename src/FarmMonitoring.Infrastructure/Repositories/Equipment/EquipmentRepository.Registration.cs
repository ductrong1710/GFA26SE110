using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class EquipmentRepository
{
    private IQueryable<InstallationStockSerial> IssuedForInstallation() =>
        db.Set<InstallationStockSerial>().Where(s => s.ReportId != null &&
            s.Report.Status == InstallationStockReportStatus.Approved && s.ReleasedAt == null &&
            s.FieldUnavailableAt == null && s.Device.Status == InventoryDeviceStatus.Issued &&
            (s.ProposalLineId != null || s.RentalSupplementLineId != null || s.CropConversionLineNo != null) &&
            (s.Report.Job.Status == InstallationJobStatus.READY_TO_TRAVEL ||
             s.Report.Job.Status == InstallationJobStatus.TRAVELING || s.Report.Job.Status == InstallationJobStatus.AT_FARM ||
             s.Report.Job.Status == InstallationJobStatus.IN_PROGRESS || s.Report.Job.Status == InstallationJobStatus.REWORK) &&
            !db.Set<InstallationDeviceFault>().Any(f => f.StockSerialId == s.Id));

    private IQueryable<InventoryDevice> Eligible(string role)
    {
        var issued = IssuedForInstallation();
        var claimed = RentalStock.ClaimedDeviceIds(db);
        return db.Set<InventoryDevice>().Where(d =>
            ((d.Status == InventoryDeviceStatus.Available && !claimed.Contains(d.Id)) ||
             (d.Status == InventoryDeviceStatus.Issued && issued.Any(s => s.InventoryDeviceId == d.Id))) &&
            db.Set<InventoryDeviceType>().Any(p => p.Id == d.ProductId && p.Active && p.Sku != null &&
                p.DeploymentRole == role && (role != GatewayTypes.Sensor || p.SensorBoardCode == null ||
                p.SensorBoardCode.Trim() == "" || p.SensorBoardCode == InstallationHardwareCatalog.NodeMcu)));
    }

    public async Task<PagedResult<RegistrationCandidate>> RegistrationCandidatesAsync(string role, PageQuery query, CancellationToken ct)
    {
        var rows = from d in Eligible(role)
                   join p in db.Set<InventoryDeviceType>() on d.ProductId equals p.Id
                   where !db.Uavs.Any(u => u.SerialNumber != null && u.SerialNumber.Trim().ToUpper() == d.DeviceCode.ToUpper())
                      && !db.Gateways.Any(g => g.SerialNumber != null && g.SerialNumber.Trim().ToUpper() == d.DeviceCode.ToUpper())
                   select new { d, p };
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            rows = rows.Where(r => r.d.DeviceCode.ToLower().Contains(term) || r.p.Sku!.ToLower().Contains(term) ||
                r.p.Title.ToLower().Contains(term) || r.d.BatchCode != null && r.d.BatchCode.ToLower().Contains(term));
        }
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderBy(r => r.d.DeviceCode).ThenBy(r => r.d.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(r => new RegistrationCandidate(r.d.Id, r.d.DeviceCode, r.p.Sku!, r.p.Title, role,
                r.d.BatchCode, r.d.ImportDate, r.p.TechnicalSpecifications,
                InstallationHardwareCatalog.DefaultBoard(role, r.p.SensorBoardCode),
                r.d.Status == InventoryDeviceStatus.Issued)).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }

    public async Task<int> RegisterAsync(AssetHistory registration, int? inventoryDeviceId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Serialize with MF01 farm linking and Zone setup, then lock the SKU before checking stock again.
        await FlightReservation.LockAsync(db, ct);
        var uav = registration.Uav;
        var gateway = registration.Gateway;
        var role = gateway?.GatewayType ?? "UAV";
        var serial = (gateway?.SerialNumber ?? uav?.SerialNumber)?.Trim().ToUpperInvariant();
        var code = gateway?.Code ?? uav!.Code;
        if (inventoryDeviceId == null && !string.IsNullOrEmpty(serial))
            inventoryDeviceId = await db.Set<InventoryDevice>().Where(d => d.DeviceCode.ToUpper() == serial)
                .Select(d => (int?)d.Id).SingleOrDefaultAsync(ct);
        if (inventoryDeviceId is int id)
        {
            var product = await db.Set<InventoryDevice>().Where(d => d.Id == id).Select(d => (int?)d.ProductId)
                .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy thiết bị trong kho.");
            await RentalStock.LockTypesAsync(db, [product], ct);
            var device = await Eligible(role).SingleOrDefaultAsync(d => d.Id == id && d.ProductId == product, ct);
            if (device == null || device.DeviceCode.ToUpperInvariant() != serial)
                throw new ConflictException("Thiết bị không khớp loại, số sê-ri hoặc không còn đủ điều kiện đăng ký.");
            var aircraft = await db.Uavs.Where(x => x.SerialNumber != null && x.SerialNumber.Trim().ToUpper() == serial)
                .Select(x => new { x.Id, x.Code, x.IsActive }).ToArrayAsync(ct);
            var receivers = await db.Gateways.Where(x => x.SerialNumber != null && x.SerialNumber.Trim().ToUpper() == serial)
                .Select(x => new { x.Id, x.Code, x.IsActive, x.GatewayType, x.UavId }).ToArrayAsync(ct);
            if (aircraft.Length + receivers.Length != 0)
            {
                if (uav != null && receivers.Length == 0 && aircraft.Length == 1 && aircraft[0].IsActive && aircraft[0].Code == code)
                    return aircraft[0].Id;
                if (gateway != null && aircraft.Length == 0 && receivers.Length == 1 && receivers[0].IsActive &&
                    receivers[0].Code == code && receivers[0].GatewayType == role && receivers[0].UavId == gateway.UavId)
                    return receivers[0].Id;
                throw new ConflictException("Số sê-ri đã đăng ký. Hãy kiểm tra thiết bị hiện có.");
            }
            if (await db.Uavs.AnyAsync(x => x.Code.ToUpper() == code.ToUpper(), ct) ||
                await db.Gateways.AnyAsync(x => x.Code.ToUpper() == code.ToUpper(), ct))
                throw new ConflictException("Mã giao tiếp IoT đã được sử dụng.");
            if (gateway != null)
            {
                if (gateway.UavId is int assigned)
                {
                    var issued = IssuedForInstallation();
                    var assignedSerial = await db.Uavs.Where(x => x.Id == assigned).Select(x => x.SerialNumber).SingleOrDefaultAsync(ct);
                    if (await db.Gateways.AnyAsync(x => x.IsActive && x.UavId == assigned, ct) ||
                        (device.Status == InventoryDeviceStatus.Issued
                            ? !await issued.AnyAsync(s => s.InventoryDeviceId == id && issued.Any(other =>
                                other.Report.JobId == s.Report.JobId && other.Device.DeviceCode == assignedSerial), ct)
                            : await issued.AnyAsync(s => s.Device.DeviceCode == assignedSerial, ct)))
                        throw new ConflictException("UAV đã có bộ thu hoặc không cùng phạm vi cấp phát.");
                }
                gateway.SerialNumber = device.DeviceCode;
                var hardware = role == GatewayTypes.Sensor ? GatewayHardwareTypes.Esp8266 : GatewayHardwareTypes.RaspberryPi;
                if (gateway.HardwareType != null && gateway.HardwareType != hardware)
                    throw new ConflictException("Phần cứng không khớp vai trò thiết bị trong kho.");
                gateway.HardwareType = hardware;
                gateway.Status = "OFFLINE";
                gateway.LastSeenAt = null;
            }
            else
            {
                uav!.SerialNumber = device.DeviceCode;
                uav.Status = "OFFLINE";
                uav.LastSeenAt = null;
            }
        }
        AddHistory(registration);
        await SaveEquipmentAsync(ct);
        await transaction.CommitAsync(ct);
        return gateway?.Id ?? uav!.Id;
    }

    private async Task ProtectInventoryIdentitiesAsync(CancellationToken ct)
    {
        foreach (var entry in db.ChangeTracker.Entries().Where(e => e.State == EntityState.Modified &&
                     (e.Entity is Uav || e.Entity is Gateway)))
        {
            var serial = entry.Property(nameof(Uav.SerialNumber));
            if (!serial.IsModified && !(entry.Entity is Gateway && entry.Property(nameof(Gateway.GatewayType)).IsModified)) continue;
            var previous = (serial.OriginalValue as string)?.Trim().ToUpperInvariant();
            var next = (serial.CurrentValue as string)?.Trim().ToUpperInvariant();
            if (await db.Set<InventoryDevice>().AnyAsync(d => d.DeviceCode.ToUpper() == previous || d.DeviceCode.ToUpper() == next, ct))
                throw new ConflictException("Không thể đổi số sê-ri hoặc loại thiết bị liên kết với kho.");
        }
    }
}
