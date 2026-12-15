using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using FarmMonitoring.Domain.Constants;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class EquipmentRepository(AppDbContext db) : IEquipmentRepository
{
    private async Task<bool> IsAdminAsync(int actorId, CancellationToken ct)
    {
        var roles = await db.UserRoles.Where(x => x.UserId == actorId && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
        if (!roles.Contains(RoleNames.FarmAdministrator) && !roles.Contains(RoleNames.FarmOwner)) throw new AccessDeniedException("Bạn không có quyền truy cập thiết bị này.");
        return roles.Contains(RoleNames.FarmAdministrator);
    }
    private IQueryable<RentalDeviceAssignment> Rentals(int actorId, bool admin) =>
        FarmAccessQuery.RentalAssignments(db, new(actorId, admin)).AsNoTracking();
    private IQueryable<ElectronicRentalZone> ElectronicSensorGatewayTerms(int actorId, bool admin, DateTimeOffset now, int deviceId)
    {
        var installed = FarmAccessQuery.ElectronicEquipment(db, new(actorId, admin), now)
            .Where(x => x.Setup.GatewayId == deviceId);
        return db.Set<ElectronicRentalZone>().Where(x => installed.Any(i => i.RentalZoneId == x.Id));
    }
    public async Task<EquipmentRental?> ReadRentalAsync(int deviceId, bool uav, int actorId, DateTimeOffset now, CancellationToken ct)
    {
        var admin = await IsAdminAsync(actorId, ct);
        var rental = await Rentals(actorId, admin).Where(x => uav ? x.UavId == deviceId : x.GatewayId == deviceId)
            .Select(x => new EquipmentRental(x.Contract.FarmId, x.Contract.StartAt, x.Contract.EndAt,
                x.Contract.Status == RentalStatus.ACTIVE && x.Contract.EndAt <= now ? "EXPIRED" : x.Contract.Status.ToString())).SingleOrDefaultAsync(ct);
        var scope = new FarmAccessScope(actorId, admin);
        var farmSerials = FarmAccessQuery.ElectronicFarmSerials(db, scope, now)
            .Where(x => uav ? x.Setup.UavId == deviceId : x.Setup.GatewayId == deviceId);
        rental ??= await farmSerials.OrderByDescending(x => x.Rental.RentalContract!.EndAt)
            .Select(x => new EquipmentRental(x.Rental.RentalContract!.FarmId, x.Rental.RentalContract.StartAt,
                x.Rental.RentalContract.EndAt, "ACTIVE")).FirstOrDefaultAsync(ct);
        var legacyFarmSerials = FarmAccessQuery.ElectronicFarmLegacySerials(db, scope, now)
            .Where(x => uav ? x.Setup.UavId == deviceId : x.Setup.GatewayId == deviceId);
        rental ??= await db.Set<ElectronicRentalZone>().Where(z => legacyFarmSerials.Any(x => x.RentalZoneId == z.Id))
            .OrderByDescending(z => z.Rental.RentalContract!.EndAt)
            .Select(z => new EquipmentRental(z.Rental.RentalContract!.FarmId, z.Rental.RentalContract.StartAt,
                z.Rental.RentalContract.EndAt, "ACTIVE")).FirstOrDefaultAsync(ct);
        if (!uav && rental is null && !await db.Gateways.AnyAsync(x => x.Id == deviceId && x.GatewayType == "UAV_GATEWAY", ct))
        {
            rental = await ElectronicSensorGatewayTerms(actorId, admin, now, deviceId).OrderByDescending(x => x.EndsAt)
                .Select(x => new EquipmentRental(x.Rental.RentalContract!.FarmId, x.StartsAt, x.EndsAt, "ACTIVE"))
                .FirstOrDefaultAsync(ct);
        }
        if (!admin && rental is null) throw new AccessDeniedException("Thiết bị này chưa được gán cho hợp đồng thuê của bạn.");
        return rental;
    }
    public async Task<PagedResult<UavResponse>> ListUavsAsync(PageQuery query, int actorId, DateTimeOffset now, CancellationToken ct)
    {
        var admin = await IsAdminAsync(actorId, ct);
        var rentals = Rentals(actorId, admin);
        var electronic = FarmAccessQuery.ElectronicEquipment(db, new(actorId, admin), now);
        var scope = new FarmAccessScope(actorId, admin);
        var farmElectronic = FarmAccessQuery.ElectronicFarmSerials(db, scope, now);
        var legacyFarmElectronic = FarmAccessQuery.ElectronicFarmLegacySerials(db, scope, now);
        var zones = db.Set<ElectronicRentalZone>();
        var rows = db.Uavs.AsNoTracking();
        if (!admin) rows = rows.Where(x => rentals.Any(r => r.UavId == x.Id) ||
            farmElectronic.Any(e => e.Setup.UavId == x.Id) || legacyFarmElectronic.Any(e => e.Setup.UavId == x.Id));
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            rows = rows.Where(x => x.Code.ToLower().Contains(term) || x.Name.ToLower().Contains(term));
        }
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderBy(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new UavResponse(x.Id, x.Code, x.Name, x.Model, x.Status, x.BatteryPercent, x.LastSeenAt,
                x.IsActive, x.CreatedAt, x.UpdatedAt, rentals.Where(r => r.UavId == x.Id).Select(r => new EquipmentRental(r.Contract.FarmId,
                    r.Contract.StartAt, r.Contract.EndAt, r.Contract.Status == RentalStatus.ACTIVE && r.Contract.EndAt <= now ? "EXPIRED" : r.Contract.Status.ToString())).FirstOrDefault()
                ?? farmElectronic.Where(e => e.Setup.UavId == x.Id).OrderByDescending(e => e.Rental.RentalContract!.EndAt)
                    .Select(e => new EquipmentRental(e.Rental.RentalContract!.FarmId, e.Rental.RentalContract.StartAt,
                        e.Rental.RentalContract.EndAt, "ACTIVE")).FirstOrDefault()
                ?? zones.Where(z => legacyFarmElectronic.Any(e => e.RentalZoneId == z.Id && e.Setup.UavId == x.Id)).OrderByDescending(z => z.Rental.RentalContract!.EndAt)
                    .Select(z => new EquipmentRental(z.Rental.RentalContract!.FarmId, z.Rental.RentalContract.StartAt,
                        z.Rental.RentalContract.EndAt, "ACTIVE")).FirstOrDefault(), x.SerialNumber, x.Manufacturer, x.CommissionedAt, x.WarrantyUntil, x.WarrantyNotes)).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }
    public async Task<PagedResult<GatewayResponse>> ListGatewaysAsync(GatewayQuery query, int actorId, DateTimeOffset now, CancellationToken ct)
    {
        var admin = await IsAdminAsync(actorId, ct);
        var rentals = Rentals(actorId, admin);
        var electronic = FarmAccessQuery.ElectronicEquipment(db, new(actorId, admin), now);
        var scope = new FarmAccessScope(actorId, admin);
        var farmElectronic = FarmAccessQuery.ElectronicFarmSerials(db, scope, now);
        var legacyFarmElectronic = FarmAccessQuery.ElectronicFarmLegacySerials(db, scope, now);
        var zones = db.Set<ElectronicRentalZone>();
        var rows = db.Gateways.AsNoTracking();
        if (query.GatewayType is not null) rows = rows.Where(x => x.GatewayType == query.GatewayType);
        if (!admin) rows = rows.Where(x => rentals.Any(r => r.GatewayId == x.Id) ||
            x.GatewayType == "UAV_GATEWAY" && (farmElectronic.Any(e => e.Setup.GatewayId == x.Id) || legacyFarmElectronic.Any(e => e.Setup.GatewayId == x.Id)) ||
            x.GatewayType != "UAV_GATEWAY" && electronic.Any(e => e.Setup.GatewayId == x.Id));
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            rows = rows.Where(x => x.Code.ToLower().Contains(term) || x.Name.ToLower().Contains(term));
        }
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderBy(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new GatewayResponse(x.Id, x.Code, x.Name, x.GatewayType, x.Status, x.UavId, x.BatteryPercent,
                x.LastSeenAt, x.FirmwareVersion, x.IsActive, x.CreatedAt, x.UpdatedAt, rentals.Where(r => r.GatewayId == x.Id).Select(r => new EquipmentRental(r.Contract.FarmId,
                    r.Contract.StartAt, r.Contract.EndAt, r.Contract.Status == RentalStatus.ACTIVE && r.Contract.EndAt <= now ? "EXPIRED" : r.Contract.Status.ToString())).FirstOrDefault()
                ?? farmElectronic.Where(e => e.Setup.GatewayId == x.Id).OrderByDescending(e => e.Rental.RentalContract!.EndAt)
                    .Select(e => new EquipmentRental(e.Rental.RentalContract!.FarmId, e.Rental.RentalContract.StartAt,
                        e.Rental.RentalContract.EndAt, "ACTIVE")).FirstOrDefault()
                ?? zones.Where(z => legacyFarmElectronic.Any(e => e.RentalZoneId == z.Id && e.Setup.GatewayId == x.Id)).OrderByDescending(z => z.Rental.RentalContract!.EndAt)
                    .Select(z => new EquipmentRental(z.Rental.RentalContract!.FarmId, z.Rental.RentalContract.StartAt,
                        z.Rental.RentalContract.EndAt, "ACTIVE")).FirstOrDefault()
                ?? zones.Where(z => x.GatewayType != "UAV_GATEWAY" && electronic.Any(e => e.RentalZoneId == z.Id && e.Setup.GatewayId == x.Id)).OrderByDescending(z => z.EndsAt)
                    .Select(z => new EquipmentRental(z.Rental.RentalContract!.FarmId, z.StartsAt, z.EndsAt, "ACTIVE")).FirstOrDefault(),
                x.SerialNumber, x.Manufacturer, x.CommissionedAt, x.WarrantyUntil, x.WarrantyNotes, x.HardwareType, x.HardwareModel,
                x.LegacyGatewayType)).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }
    public Task<Uav?> FindUavAsync(int id, CancellationToken ct) => db.Uavs.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<Gateway?> FindGatewayAsync(int id, CancellationToken ct) => db.Gateways.SingleOrDefaultAsync(x => x.Id == id, ct);
    // Contact updates do not edit equipment or interfere with flight reservations.
    public async Task<bool> RecordHeartbeatAsync(int id, DateTimeOffset receivedAt, CancellationToken ct) =>
        await db.Gateways.Where(x => x.Id == id && x.IsActive)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastSeenAt,
                x => x.LastSeenAt == null || x.LastSeenAt < receivedAt ? receivedAt : x.LastSeenAt), ct) == 1;
    public void AddHistory(AssetHistory history) => db.Set<AssetHistory>().Add(history);
    public Task<IReadOnlyList<FarmMonitoring.Application.Features.Equipment.AssetHistoryResponse>> ReadHistoryAsync(int id, string kind, CancellationToken ct) =>
        AssetHistoryQuery.ReadAsync(db, id, kind, ct);
    public async Task SaveAsync(CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        await ProtectInventoryIdentitiesAsync(ct);
        await SaveEquipmentAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task SaveEquipmentAsync(CancellationToken ct)
    {
        // Read the reservations under the same lock used by create/claim/mission transitions.
        foreach (var entry in db.ChangeTracker.Entries<Gateway>().Where(x => x.State is EntityState.Modified or EntityState.Added))
        {
            if (await FlightReservation.Active(db, DateTimeOffset.UtcNow).AnyAsync(x => x.GatewayId == entry.Entity.Id || x.UavId == entry.Entity.UavId, ct))
                throw new ConflictException("Bộ thu hoặc UAV được gán đã được giữ cho chuyến bay thử.");
            if (entry.Entity.UavId is int assignedUav && (entry.State == EntityState.Added || entry.Property(x => x.UavId).IsModified))
            {
                var active = await db.Uavs.Where(x => x.Id == assignedUav).Select(x => (bool?)x.IsActive).SingleOrDefaultAsync(ct);
                if (active is null) throw new NotFoundException("Không tìm thấy UAV.");
                if (active == false) throw new ConflictException("Không thể gán UAV đã ngừng hoạt động cho bộ thu.");
            }
            if (entry.State == EntityState.Modified && entry.Property(x => x.GatewayType).IsModified)
            {
                var id = entry.Entity.Id;
                if (entry.Property(x => x.UavId).OriginalValue.HasValue && entry.Entity.GatewayType == GatewayTypes.Sensor)
                    throw new ConflictException("Gỡ UAV đang được gán trước khi đổi loại bộ thu.");
                if (await db.Missions.AnyAsync(x => x.GatewayId == id && (x.Status == MissionStatus.PENDING ||
                    x.Status == MissionStatus.SCHEDULED || x.Status == MissionStatus.RUNNING), ct)
                    || await FlightReservation.Services(db).AnyAsync(x => x.GatewayId == id, ct))
                    throw new ConflictException("Không thể đổi loại bộ thu đang được gán cho nhiệm vụ hoặc dịch vụ UAV chưa kết thúc.");
                if (await db.RentalDeviceAssignments.AnyAsync(x => x.GatewayId == id && x.ReturnedAt == null, ct)
                    || await db.InstallationDeviceAllocations.AnyAsync(x => x.GatewayId == id && x.ReleasedAt == null, ct))
                    throw new ConflictException("Trả thiết bị thuê hoặc giải phóng phân công lắp đặt trước khi đổi loại bộ thu.");
            }
        }
        foreach (var entry in db.ChangeTracker.Entries<Uav>().Where(x => x.State == EntityState.Modified))
            if (await FlightReservation.Active(db, DateTimeOffset.UtcNow).AnyAsync(x => x.UavId == entry.Entity.Id, ct))
                throw new ConflictException("UAV đã được giữ cho chuyến bay thử.");
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        { throw new ConflictException("Phân công thiết bị đã thay đổi. Vui lòng tải lại thông tin bộ thu và thử lại."); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
            && pg.ConstraintName is "IX_uavs_code" or "IX_gateways_code")
        { throw new ConflictException("Mã thiết bị đã được đăng ký."); }
    }
}
