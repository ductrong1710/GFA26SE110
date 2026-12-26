using FarmMonitoring.Application.Features.Alerts;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class AlertMonitoringRepository(AppDbContext db) : IAlertMonitoringRepository
{
    public Task<MonitoringItem[]> ListPageAsync(MonitoringResource resource, int after, CancellationToken ct)
    {
        if (resource == MonitoringResource.SensorChannel)
            return db.SensorThresholds.AsNoTracking()
                .Where(x => x.SensorChannelId > after && x.IsEnabled && x.SensorChannel.IsActive && x.SensorChannel.SensorNode.IsActive)
                .OrderBy(x => x.SensorChannelId).Take(100)
                .Select(x => new MonitoringItem(x.SensorChannelId, new SensorCheck(
                    db.SensorReadings.Where(r => r.SensorChannelId == x.SensorChannelId &&
                            r.IsValid && r.Purpose == SensorReadingPurpose.Operational)
                        .Max(r => (DateTimeOffset?)r.MeasuredAt) ?? x.SensorChannel.CreatedAt,
                    x.DataTimeoutMinutes, x.SensorChannel.SensorNode.BatteryPercent, x.LowBatteryPercent)))
                .ToArrayAsync(ct);

        var ids = resource == MonitoringResource.Gateway
            ? db.Gateways.Where(x => x.IsActive).Select(x => x.Id)
            : db.Uavs.Where(x => x.IsActive).Select(x => x.Id);
        return ids.Where(id => id > after).OrderBy(id => id).Take(100)
            .Select(id => new MonitoringItem(id, null)).ToArrayAsync(ct);
    }

    public async Task<SensorMonitor?> LockSensorAsync(int channelId, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM sensor_channels WHERE id = {channelId} FOR UPDATE", ct);
        var threshold = await db.SensorThresholds.AsNoTracking().Include(x => x.SensorChannel).ThenInclude(x => x.SensorNode)
            .ThenInclude(x => x.Zone)
            .SingleOrDefaultAsync(x => x.SensorChannelId == channelId && x.IsEnabled && x.SensorChannel.IsActive && x.SensorChannel.SensorNode.IsActive, ct);
        if (threshold is null) return null;
        var latest = await db.SensorReadings.Where(x => x.SensorChannelId == channelId && x.IsValid &&
            x.Purpose == SensorReadingPurpose.Operational).MaxAsync(x => (DateTimeOffset?)x.MeasuredAt, ct);
        return new(threshold, latest);
    }
    public Task<Gateway?> LockGatewayAsync(int id, CancellationToken ct) => db.Gateways
        .FromSqlInterpolated($"SELECT * FROM gateways WHERE id = {id} FOR UPDATE").AsNoTracking()
        .Select(x => new Gateway
        {
            Id = x.Id, IsActive = x.IsActive, LastSeenAt = x.LastSeenAt, CreatedAt = x.CreatedAt, Status = x.Status
        }).SingleOrDefaultAsync(ct);
    public Task<Uav?> LockUavAsync(int id, CancellationToken ct) => db.Uavs
        .FromSqlInterpolated($"SELECT * FROM uavs WHERE id = {id} FOR UPDATE").AsNoTracking()
        .Select(x => new Uav { Id = x.Id, IsActive = x.IsActive, BatteryPercent = x.BatteryPercent })
        .SingleOrDefaultAsync(ct);
}
