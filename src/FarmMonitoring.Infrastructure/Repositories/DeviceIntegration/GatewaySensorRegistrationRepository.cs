using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Application.Features.Sync;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class GatewaySensorRegistrationRepository(AppDbContext db) : IGatewaySensorRegistrationRepository
{
    public async Task<T> InTransactionAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        var result = await action();
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<GatewaySensorRegistrationContext?> ResolveAsync(int uavGatewayId, int sensorGatewayId, int sensorNodeId, CancellationToken ct)
    {
        var uavGateway = await db.Gateways.AsNoTracking().SingleOrDefaultAsync(x => x.Id == uavGatewayId, ct);
        var sensorGateway = await db.Gateways.AsNoTracking().SingleOrDefaultAsync(x => x.Id == sensorGatewayId, ct);
        var node = await db.SensorNodes.AsNoTracking().Include(n => n.Zone).SingleOrDefaultAsync(n => n.Id == sensorNodeId, ct);
        if (uavGateway is null || sensorGateway is null || node is null) return null;
        var link = await db.GatewaySensorRegistrations.AsNoTracking().Where(x => x.UavGatewayId == uavGatewayId &&
                x.SensorGatewayId == sensorGatewayId && x.SensorNodeId == sensorNodeId)
            .OrderByDescending(x => x.Id).Select(x => new { x.Id, x.RegisteredAt, x.RevokedAt, x.RegisteredByUserId, x.RevokedByUserId })
            .FirstOrDefaultAsync(ct);
        return new(link?.Id ?? 0, uavGatewayId, uavGateway.GatewayType, uavGateway.IsActive, sensorGateway.Id, sensorGateway.Code,
            sensorGateway.GatewayType, sensorGateway.IsActive, node.Id, node.DeviceCode, node.IsActive,
            node.Zone.FarmId, node.ZoneId, link?.RegisteredAt ?? default, link?.RevokedAt,
            link?.RegisteredByUserId ?? 0, link?.RevokedByUserId, node.Latitude, node.Longitude);
    }

    public async Task<GatewaySensorRegistrationContext?> FindActiveAsync(int uavGatewayId, int sensorGatewayId, CancellationToken ct)
    {
        var row = await db.GatewaySensorRegistrations.AsNoTracking().Where(x => x.UavGatewayId == uavGatewayId &&
                x.SensorGatewayId == sensorGatewayId && x.RevokedAt == null)
            .OrderByDescending(x => x.Id).Select(x => new { x.Id, x.SensorNodeId, x.RegisteredAt, x.RegisteredByUserId })
            .FirstOrDefaultAsync(ct);
        return row is null ? null : await ResolveAsync(uavGatewayId, sensorGatewayId, row.SensorNodeId, ct);
    }

    public Task<bool> HasActiveSensorGatewayRegistrationAsync(int sensorGatewayId, CancellationToken ct) =>
        db.GatewaySensorRegistrations.AnyAsync(x => x.SensorGatewayId == sensorGatewayId && x.RevokedAt == null, ct);

    public async Task<bool> IsSensorGatewayInstalledInZoneAsync(int sensorGatewayId, int farmId, int zoneId, CancellationToken ct)
    {
        if (!await db.Gateways.AnyAsync(x => x.Id == sensorGatewayId && x.GatewayType == GatewayTypes.Sensor && x.IsActive, ct)) return false;
        return await db.Set<InstallationDeviceSetup>().AnyAsync(x => x.GatewayId == sensorGatewayId && x.ReleasedAt == null &&
            x.ZoneId == zoneId && db.Zones.Any(zone => zone.Id == x.ZoneId && zone.FarmId == farmId) &&
            x.StockSerial.ReleasedAt == null && x.StockSerial.Report.Status == InstallationStockReportStatus.Approved &&
            x.StockSerial.Device.Status == InventoryDeviceStatus.Issued, ct);
    }

    public async Task<IReadOnlyList<GatewaySensorRegistrationContext>> ListForGatewayAsync(int uavGatewayId, bool activeOnly, CancellationToken ct)
    {
        var query = db.GatewaySensorRegistrations.AsNoTracking().Where(x => x.UavGatewayId == uavGatewayId);
        if (activeOnly) query = query.Where(x => x.RevokedAt == null);
        var links = await query.OrderBy(x => x.Id).Select(x => new GatewaySensorRegistrationContext(
            x.Id, x.UavGatewayId, x.UavGateway.GatewayType, x.UavGateway.IsActive,
            x.SensorGatewayId, x.SensorGateway.Code, x.SensorGateway.GatewayType, x.SensorGateway.IsActive,
            x.SensorNodeId, x.SensorNode.DeviceCode, x.SensorNode.IsActive, x.SensorNode.Zone.FarmId, x.SensorNode.ZoneId,
            x.RegisteredAt, x.RevokedAt, x.RegisteredByUserId, x.RevokedByUserId, x.SensorNode.Latitude, x.SensorNode.Longitude, null)).ToArrayAsync(ct);
        var nodeIds = links.Select(x => x.SensorNodeId).Distinct().ToArray();
        var channels = await db.SensorChannels.AsNoTracking().Where(x => nodeIds.Contains(x.SensorNodeId) && x.IsActive)
            .OrderBy(x => x.Id).Select(x => new { x.SensorNodeId, x.Id, x.ChannelCode }).ToArrayAsync(ct);
        return links.Select(link => link with { Channels = channels.Where(x => x.SensorNodeId == link.SensorNodeId)
            .Select(x => new CollectionChannelResponse(x.Id, x.ChannelCode)).ToArray() }).ToArray();
    }

    public Task<bool> IsActiveUavGatewayAsync(int gatewayId, CancellationToken ct) =>
        db.Gateways.AnyAsync(x => x.Id == gatewayId && x.GatewayType == GatewayTypes.Uav && x.IsActive, ct);

    public async Task<int[]> UavGatewayFarmIdsAsync(int gatewayId, CancellationToken ct)
    {
        var legacy = db.RentalDeviceAssignments.Where(x => x.GatewayId == gatewayId && x.ReturnedAt == null)
            .Select(x => x.Contract.FarmId);
        var electronic = db.Set<ElectronicRentalFarmSerial>().Where(x => x.Setup.GatewayId == gatewayId && x.Setup.ReleasedAt == null)
            .Select(x => x.Rental.RentalContract!.FarmId);
        return await legacy.Union(electronic).Distinct().ToArrayAsync(ct);
    }

    public Task<int[]> FarmOwnerIdsAsync(int farmId, CancellationToken ct) => db.UserFarms.AsNoTracking()
        .Where(x => x.FarmId == farmId && x.User.IsActive && x.User.UserRoles.Any(r => r.Role.Name == RoleNames.FarmOwner))
        .Select(x => x.UserId).Distinct().ToArrayAsync(ct);

    public Task AddAsync(GatewaySensorRegistration registration, CancellationToken ct) => db.GatewaySensorRegistrations.AddAsync(registration, ct).AsTask();

    public async Task RevokeAsync(GatewaySensorRegistrationContext registration, int actorId, DateTimeOffset at, CancellationToken ct)
    {
        var row = await db.GatewaySensorRegistrations.SingleAsync(x => x.Id == registration.Id && x.RevokedAt == null, ct);
        row.RevokedAt = at;
        row.RevokedByUserId = actorId;
        var grants = await db.OfflineCollectionGrants.Where(x => x.GatewayId == registration.UavGatewayId &&
            x.RevokedAt == null && x.ExpiresAt > at).ToArrayAsync(ct);
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        foreach (var grant in grants)
        {
            var scopes = JsonSerializer.Deserialize<OfflineChannelScope[]>(grant.ScopeJson, json) ?? [];
            if (!scopes.Any(x => x.RegistrationId == registration.Id)) continue;
            var revocations = JsonSerializer.Deserialize<OfflineScopeRevocation[]>(grant.ScopeRevocationsJson, json) ?? [];
            if (revocations.Any(x => x.RegistrationId == registration.Id)) continue;
            grant.ScopeRevocationsJson = JsonSerializer.Serialize(revocations.Append(new(registration.Id, at)).ToArray(), json);
        }
    }

    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
