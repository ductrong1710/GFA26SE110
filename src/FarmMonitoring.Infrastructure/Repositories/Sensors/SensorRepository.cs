using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Sensors;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class SensorRepository(AppDbContext db, TimeProvider clock) : ISensorRepository
{
    public async Task<T> InTransactionAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var result = await action();
        await transaction.CommitAsync(ct);
        return result;
    }
    public async Task<SensorNode?> LockNodeAsync(int id, CancellationToken ct)
    {
        var node = await db.SensorNodes.FromSqlInterpolated($"SELECT * FROM sensor_nodes WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (node is not null) await db.Entry(node).ReloadAsync(ct);
        return node;
    }
    public async Task<SensorChannel?> LockChannelAsync(int id, CancellationToken ct)
    {
        var channel = await db.SensorChannels.FromSqlInterpolated($"SELECT * FROM sensor_channels WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (channel is not null) await db.Entry(channel).ReloadAsync(ct);
        return channel;
    }
    public Task<bool> ConflictsWithMissionAsync(int nodeId, int destinationZoneId, CancellationToken ct) =>
        db.MissionTargets.AnyAsync(x => x.SensorNodeId == nodeId
            && (x.Mission.Status == MissionStatus.PENDING || x.Mission.Status == MissionStatus.SCHEDULED || x.Mission.Status == MissionStatus.RUNNING)
            && !db.Zones.Any(z => z.Id == destinationZoneId && z.FarmId == x.Mission.FarmId), ct);
    public Task<bool> HasReadingsAsync(int channelId, CancellationToken ct) => db.SensorReadings.AnyAsync(x => x.SensorChannelId == channelId, ct);
    public async Task<PagedResult<SensorTypeResponse>> ListTypesAsync(PageQuery query, CancellationToken ct)
    {
        var rows = db.SensorTypes.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            rows = rows.Where(x => x.Code.ToLower().Contains(term) || x.Name.ToLower().Contains(term));
        }
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderBy(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new SensorTypeResponse(x.Id, x.Code, x.Name, x.Unit, x.Description)).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }
    private IQueryable<InstallationDeviceSetup> LocatedSetups(FarmAccessScope scope) =>
        db.Set<InstallationDeviceSetup>().Where(setup => setup.ReleasedAt == null && setup.StockSerial.ReleasedAt == null &&
            setup.ZoneId != null && setup.Latitude != null && setup.Longitude != null &&
            (db.Set<InstallationStockReport>().Any(report => report.Id == setup.StockSerial.ReportId &&
                (report.Job.Status == InstallationJobStatus.APPROVED ||
                 (report.Job.Status == InstallationJobStatus.AWAITING_RENTAL_BALANCE ||
                  report.Job.Status == InstallationJobStatus.AWAITING_CONTRACT_CONFIRMATION) &&
                 (scope.IsAdministrator || report.Job.InstallationRequest.OwnerId == scope.UserId &&
                    db.Set<InstallationAcceptance>().Where(a => a.JobId == report.Job.Id)
                        .OrderByDescending(a => a.Id).Select(a => a.Outcome == InstallationAcceptanceOutcome.Accepted)
                        .FirstOrDefault()))) ||
             db.Set<RentalInstalledSerial>().Any(serial => serial.SetupId == setup.Id &&
                db.Set<ElectronicRentalZone>().Any(zone => zone.Id == serial.RentalZoneId &&
                    zone.ZoneId == setup.ZoneId && zone.Rental.ActivatedAt != null))));

    public async Task<PagedResult<SensorNodeResponse>> ListNodesAsync(SensorNodeQuery query, FarmAccessScope scope, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        // A logical node may carry the coordinates of one of its probes.
        var gateways = from registration in db.GatewaySensorRegistrations
                       join setup in LocatedSetups(scope) on registration.SensorGatewayId equals setup.GatewayId
                       where registration.RevokedAt == null && registration.SensorGateway.GatewayType == "SENSOR_GATEWAY"
                       select new { registration.SensorNodeId, setup.ZoneId, setup.Id, setup.StockSerial.Device.DeviceCode,
                           registration.SensorGateway.Name, setup.Latitude, setup.Longitude };
        var pending = FarmAccessQuery.PendingExpansionZoneIds(db);
        var rows = db.SensorNodes.AsNoTracking().ForFarms(db, scope, x => x.Zone.FarmId).Where(x => !pending.Contains(x.ZoneId));
        if (!scope.IsAdministrator)
        {
            var expired = FarmAccessQuery.ExpiredElectronicZoneIds(db, now);
            rows = rows.Where(x => !expired.Contains(x.ZoneId) && x.PendingRentalSupplementId == null && x.PendingCropConversionId == null);
        }
        if (query.ZoneId is not null) rows = rows.Where(x => x.ZoneId == query.ZoneId);
        if (query.FarmId is not null) rows = rows.Where(x => x.Zone.FarmId == query.FarmId);
        if (query.IsActive is not null) rows = rows.Where(x => x.IsActive == query.IsActive);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            rows = rows.Where(x => x.DeviceCode.ToLower().Contains(term) || x.Name.ToLower().Contains(term));
        }
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderBy(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new SensorNodeResponse(x.Id, x.ZoneId, x.DeviceCode, x.Name, x.Status, x.Latitude, x.Longitude,
                x.LocalX, x.LocalY, x.LastSeenAt, x.BatteryPercent, x.IsActive, x.CreatedAt, x.UpdatedAt, x.SerialNumber, x.Manufacturer, x.CommissionedAt, x.WarrantyUntil, x.WarrantyNotes, x.Zone.FarmId,
                db.RentalDeviceAssignments.Where(r => r.SensorNodeId == x.Id && r.ReturnedAt == null && r.Contract.Status != RentalStatus.ENDED)
                    .Select(r => new EquipmentRental(r.Contract.FarmId, r.Contract.StartAt, r.Contract.EndAt,
                        r.Contract.Status == RentalStatus.ACTIVE && r.Contract.EndAt <= now ? "EXPIRED" : r.Contract.Status.ToString())).FirstOrDefault(),
                gateways.Where(g => g.SensorNodeId == x.Id && g.ZoneId == x.ZoneId).OrderByDescending(g => g.Id)
                    .Select(g => new InstalledSensorPosition(g.Id, g.Name, g.DeviceCode, g.Latitude!.Value, g.Longitude!.Value))
                    .FirstOrDefault())).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }
    public async Task<PagedResult<SensorChannelResponse>> ListChannelsAsync(int nodeId, PageQuery query, FarmAccessScope scope, CancellationToken ct)
    {
        // A single physical sensor may supply several channels on the same gateway.
        var positions = from binding in db.Set<InstallationChannelBinding>()
                        join setup in LocatedSetups(scope) on binding.SetupId equals setup.Id
                        join product in db.Set<InventoryDeviceType>() on setup.StockSerial.Device.ProductId equals product.Id
                        where binding.ReleasedAt == null && setup.SensorNodeId == nodeId && product.DeploymentRole == "SENSOR"
                        select new { binding.SensorChannelId, setup.ZoneId, setup.Id, product.Title, setup.StockSerial.Device.DeviceCode, setup.Latitude, setup.Longitude };
        var rows = db.SensorChannels.AsNoTracking().Where(x => x.SensorNodeId == nodeId && x.PendingRentalSupplementId == null && x.PendingCropConversionId == null);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            rows = rows.Where(x => x.ChannelCode.ToLower().Contains(term) || (x.Name != null && x.Name.ToLower().Contains(term)));
        }
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderBy(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new SensorChannelResponse(x.Id, x.SensorNodeId, x.SensorTypeId, x.ChannelCode, x.Name, x.IsActive, x.CreatedAt, x.UpdatedAt,
                positions.Where(p => p.SensorChannelId == x.Id && p.ZoneId == x.SensorNode.ZoneId)
                    .Select(p => new InstalledSensorPosition(p.Id, p.Title, p.DeviceCode, p.Latitude!.Value, p.Longitude!.Value))
                    .FirstOrDefault())).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }
    public Task<SensorNode?> FindNodeAsync(int id, CancellationToken ct) => db.SensorNodes.Include(x => x.Zone).SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<SensorChannel?> FindChannelAsync(int id, CancellationToken ct) => db.SensorChannels.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<bool> TypeExistsAsync(int id, CancellationToken ct) => db.SensorTypes.AnyAsync(x => x.Id == id, ct);
    public void AddType(SensorType type) => db.SensorTypes.Add(type);
    public void AddNode(SensorNode node) => db.SensorNodes.Add(node);
    public void AddChannel(SensorChannel channel) => db.SensorChannels.Add(channel);
    public Task<EquipmentRental?> ReadRentalAsync(int id, DateTimeOffset now, CancellationToken ct) =>
        db.RentalDeviceAssignments.AsNoTracking().Where(r => r.SensorNodeId == id && r.ReturnedAt == null && r.Contract.Status != RentalStatus.ENDED)
            .Select(r => new EquipmentRental(r.Contract.FarmId, r.Contract.StartAt, r.Contract.EndAt,
                r.Contract.Status == RentalStatus.ACTIVE && r.Contract.EndAt <= now ? "EXPIRED" : r.Contract.Status.ToString())).SingleOrDefaultAsync(ct);
    public void AddHistory(AssetHistory history) => db.Set<AssetHistory>().Add(history);
    public Task<IReadOnlyList<FarmMonitoring.Application.Features.Equipment.AssetHistoryResponse>> ReadHistoryAsync(int id, string kind, CancellationToken ct) =>
        AssetHistoryQuery.ReadAsync(db, id, kind, ct);
    public async Task SaveAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
            && pg.ConstraintName is "IX_sensor_types_code" or "IX_sensor_nodes_device_code" or "IX_sensor_channels_sensor_node_id_channel_code")
        { throw new ConflictException("Mã này đã được đăng ký cho tài nguyên cùng loại."); }
    }
}
