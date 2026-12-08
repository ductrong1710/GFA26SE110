using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static class RentalStock
{
    internal sealed class Balance
    {
        public int TypeId { get; init; }
        public int Held { get; init; }
        public int Available { get; init; }
    }

    internal static IQueryable<Balance> Balances(AppDbContext db) =>
        from type in db.Set<InventoryDeviceType>()
        let physical = db.Set<InventoryDevice>().Count(device =>
            device.ProductId == type.Id && device.Status == InventoryDeviceStatus.Available)
        let quantityHeld = db.Set<RentalStockHoldLine>()
            .Where(line => line.InventoryDeviceTypeId == type.Id &&
                (line.Hold.Status == RentalStockHoldStatus.Temporary || line.Hold.Status == RentalStockHoldStatus.Confirmed))
            .Sum(line => (int?)line.Quantity) ?? 0
        // Active main serials replace the matching quantity reservation. Pending serials still sit on the shelf.
        let mainSerials = db.Set<InstallationStockSerial>().Count(line => line.ReleasedAt == null && line.FieldUnavailableAt == null &&
            line.Device.ProductId == type.Id && (line.ProposalLineId != null || line.RentalSupplementLineId != null || line.CropConversionLineNo != null) &&
            !db.Set<InstallationDeviceFault>().Any(fault => fault.StockSerialId == line.Id) &&
            (line.Report.Hold.Status == RentalStockHoldStatus.Temporary || line.Report.Hold.Status == RentalStockHoldStatus.Confirmed))
        // A failed unit still consumes its original rental reservation until a replacement is granted.
        let unreservedFaults = (from fault in db.Set<InstallationDeviceFault>()
                               join line in db.Set<InstallationStockSerial>() on fault.StockSerialId equals line.Id
                               where line.Device.ProductId == type.Id && line.Report.Hold.Status == RentalStockHoldStatus.Confirmed &&
                                   fault.ReplacementStockSerialId == null && fault.SupplementReservedAt == null
                               select fault.Id).Count()
        let pendingSerials = db.Set<InstallationStockSerial>().Count(line => line.ReleasedAt == null &&
            line.Device.ProductId == type.Id && line.Device.Status == InventoryDeviceStatus.Available)
        let spareQuantityHeld = db.Set<InstallationStockSpareQuantity>()
            .Where(line => line.TypeId == type.Id && line.Report.Status == InstallationStockReportStatus.QuantityApproved &&
                line.Report.Hold.Status == RentalStockHoldStatus.Confirmed &&
                !db.Set<InstallationStockReport>().Any(issued => issued.JobId == line.Report.JobId &&
                    (issued.Status == InstallationStockReportStatus.Pending || issued.Status == InstallationStockReportStatus.Approved) &&
                    issued.TripId == line.Report.TripId))
            .Sum(line => (int?)line.Quantity) ?? 0
        let serviceQuantityHeld = (from line in db.Set<ServiceMaterialLine>()
            join request in db.Set<ServiceMaterialRequest>() on line.RequestId equals request.Id
            where line.ProductId == type.Id && (request.Status == ServiceMaterialStatus.QuantityApproved ||
                request.Status == ServiceMaterialStatus.IssuePending || request.Status == ServiceMaterialStatus.IssueReturned) &&
                !db.Set<ServiceMaterialVersion>().Any(v => v.RequestId == line.RequestId && v.Version > line.Version)
            select (int?)line.Quantity).Sum() ?? 0
        let held = quantityHeld - mainSerials - unreservedFaults + pendingSerials + spareQuantityHeld + serviceQuantityHeld
        select new Balance { TypeId = type.Id, Held = held, Available = Math.Max(0, physical - held) };

    internal static IQueryable<int> ClaimedDeviceIds(AppDbContext db, int? installationReportId = null, int? serviceRequestId = null) =>
        db.Set<InstallationStockSerial>().Where(x => x.ReleasedAt == null && x.ReportId != installationReportId)
            .Select(x => x.InventoryDeviceId)
            .Concat(db.Set<ServiceMaterialSerial>().Where(x => x.ReleasedAt == null && x.RequestId != serviceRequestId)
                .Select(x => x.InventoryDeviceId));

    internal static Task<List<InventoryDeviceType>> LockTypesAsync(AppDbContext db, int[] ids, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Cần giao dịch đang hoạt động để khóa tồn kho.");
        return db.Set<InventoryDeviceType>().FromSqlInterpolated(
            $"""SELECT * FROM inventory_device_types WHERE "Id" = ANY({ids}) ORDER BY "Id" FOR UPDATE""")
            .AsNoTracking().ToListAsync(ct);
    }

    internal static ConflictException Shortage(string title, string? sku, int requested, int available) =>
        new($"Kho không đủ {title} (SKU {sku ?? "chưa có"}): cần {requested}, khả dụng {available}, thiếu {requested - available}.");

    internal static async Task GrantInstallationSupplementsAsync(AppDbContext db, int[] typeIds, DateTimeOffset now, CancellationToken ct)
    {
        var availability = await Balances(db).Where(x => typeIds.Contains(x.TypeId)).ToDictionaryAsync(x => x.TypeId, x => x.Available, ct);
        var pending = await (from fault in db.Set<InstallationDeviceFault>()
                             join serial in db.Set<InstallationStockSerial>() on fault.StockSerialId equals serial.Id
                             where typeIds.Contains(serial.Device.ProductId) && fault.SupplementRequestedAt != null &&
                                 fault.SupplementReservedAt == null && fault.ReplacementStockSerialId == null
                             orderby fault.SupplementRequestedAt, fault.Id
                             select new { Fault = fault, serial.Device.ProductId }).ToArrayAsync(ct);
        foreach (var group in pending.GroupBy(x => x.ProductId))
            foreach (var row in group.Take(availability.GetValueOrDefault(group.Key)))
                row.Fault.SupplementReservedAt = now;
        await db.SaveChangesAsync(ct);
    }

    internal static async Task<RentalStockHold> HoldAsync(AppDbContext db, DeviceProposal proposal,
        IEnumerable<ApprovedRentalZone> zones, DateTimeOffset now, CancellationToken ct, ApprovedRentalFarm? farm = null)
    {
        var devices = zones.SelectMany(zone => zone.Devices).Concat(farm?.Devices ?? [])
            .Select(device => device.Snapshot).ToArray();
        if (devices.Length == 0 || devices.Any(device => device.InventoryDeviceTypeId is not > 0 || device.Quantity <= 0))
            throw new ConflictException("Snapshot phương án thiếu loại hoặc số lượng thiết bị để giữ kho.");
        var demand = devices.GroupBy(device => device.InventoryDeviceTypeId!.Value)
            .ToDictionary(group => group.Key, group => group.Sum(device => device.Quantity));
        return await HoldAsync(db, new RentalStockHold { Proposal = proposal }, demand, now, ct);
    }

    internal static async Task<RentalStockHold> HoldAsync(AppDbContext db, RentalStockHold hold,
        IReadOnlyDictionary<int, int> demand, DateTimeOffset now, CancellationToken ct)
    {
        var types = await CheckDemandAsync(db, demand, ct);
        hold.Status = RentalStockHoldStatus.Temporary;
        hold.CreatedAt = now;
        hold.Lines = types.Select(type => new RentalStockHoldLine
        {
            InventoryDeviceTypeId = type.Id, Sku = type.Sku, Quantity = demand[type.Id]
        }).ToList();
        return db.Add(hold).Entity;
    }

    internal static async Task<List<InventoryDeviceType>> CheckDemandAsync(AppDbContext db,
        IReadOnlyDictionary<int, int> demand, CancellationToken ct)
    {
        var ids = demand.Keys.ToArray();
        var types = await LockTypesAsync(db, ids, ct);
        if (types.Count != ids.Length) throw new ConflictException("Không tìm thấy loại thiết bị trong snapshot.");
        var balances = await Balances(db).Where(balance => ids.Contains(balance.TypeId))
            .ToDictionaryAsync(balance => balance.TypeId, ct);
        foreach (var type in types)
        {
            var available = type.Active ? balances[type.Id].Available : 0;
            if (demand[type.Id] > available) throw Shortage(type.Title, type.Sku, demand[type.Id], available);
        }
        return types;
    }
}
