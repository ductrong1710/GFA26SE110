using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Features.Alerts;

public sealed class MonitoringSettings
{
    public bool Enabled { get; set; } = true;
    public int IntervalSeconds { get; set; } = 60;
    public int GatewayOfflineMinutes { get; set; } = 15;
    public decimal UavLowBatteryPercent { get; set; } = 20;
}
public enum MonitoringResource { SensorChannel, Gateway, Uav }
public sealed record SensorMonitor(SensorThreshold Threshold, DateTimeOffset? LatestValidReadingAt);

public sealed record MonitoringItem(int Id, SensorCheck? Sensor = null);
public sealed record SensorCheck(DateTimeOffset LastReadingOrCreation, int? TimeoutMinutes, decimal? BatteryPercent, decimal? LowBatteryPercent)
{
    public bool TimedOut(DateTimeOffset now) =>
        TimeoutMinutes is int timeout && now - LastReadingOrCreation > TimeSpan.FromMinutes(timeout);

    public bool LowBattery => BatteryPercent < LowBatteryPercent;
}

public sealed class AlertMonitoringService(IAlertMonitoringRepository monitoring, IAlertRepository repository,
    IGatewaySensorRegistrationRepository registrations, IRentalEntitlementService entitlements,
    AlertService alerts, MonitoringSettings settings, TimeProvider clock)
{
    public async Task RunOnceAsync(CancellationToken ct)
    {
        foreach (var resource in Enum.GetValues<MonitoringResource>())
        {
            var after = 0;
            while (!ct.IsCancellationRequested)
            {
                var page = await monitoring.ListPageAsync(resource, after, ct);
                if (page.Length == 0) break;
                foreach (var item in page)
                {
                    ct.ThrowIfCancellationRequested();
                    // A page snapshot can skip healthy channels, never authorize an alert.
                    if (item.Sensor is { } check && !check.TimedOut(clock.GetUtcNow()) && !check.LowBattery) continue;
                    var id = item.Id;
                    await repository.InTransactionAsync(async () =>
                    {
                        var now = clock.GetUtcNow();
                        if (resource == MonitoringResource.SensorChannel)
                        {
                            var monitor = await monitoring.LockSensorAsync(id, ct);
                            if (monitor is not null)
                            {
                                var threshold = monitor.Threshold;
                                var node = threshold.SensorChannel.SensorNode;
                                var current = new SensorCheck(monitor.LatestValidReadingAt ?? threshold.SensorChannel.CreatedAt,
                                    threshold.DataTimeoutMinutes, node.BatteryPercent, threshold.LowBatteryPercent);
                                if (current.TimedOut(now))
                                {
                                    var scope = await SensorScopeAsync(node.Zone.FarmId, node.ZoneId, id,
                                        RentalEntitlementResource.SensorChannel, now, ct);
                                    await alerts.RaiseAsync(new(AlertType.SENSOR_DATA_TIMEOUT, AlertSeverity.WARNING, node.Id, id, null, null, null,
                                        "Kênh cảm biến chưa gửi dữ liệu hợp lệ trong thời hạn đã cấu hình.", null,
                                        scope?.FarmId, scope?.ZoneId, scope?.OwnerId), ct);
                                }
                                if (current.LowBattery)
                                {
                                    var scope = await SensorScopeAsync(node.Zone.FarmId, node.ZoneId, node.Id,
                                        RentalEntitlementResource.SensorNode, now, ct);
                                    await alerts.RaiseAsync(new(AlertType.SENSOR_LOW_BATTERY, AlertSeverity.WARNING, node.Id, null, null, null, null,
                                        "Pin cảm biến thấp hơn ngưỡng đã cấu hình.", node.BatteryPercent,
                                        scope?.FarmId, scope?.ZoneId, scope?.OwnerId), ct);
                                }
                            }
                        }
                        else if (resource == MonitoringResource.Gateway)
                        {
                            var gateway = await monitoring.LockGatewayAsync(id, ct);
                            if (gateway is { IsActive: true })
                            {
                                if (now - (gateway.LastSeenAt ?? gateway.CreatedAt) > TimeSpan.FromMinutes(settings.GatewayOfflineMinutes))
                                    await alerts.RaiseAsync(new(AlertType.GATEWAY_OFFLINE, AlertSeverity.WARNING, null, null, gateway.Id, null, null,
                                        "Bộ thu chưa liên lạc với máy chủ trong thời hạn đã cấu hình.", null), ct);
                                if (string.Equals(gateway.Status, "ERROR", StringComparison.OrdinalIgnoreCase))
                                    await alerts.RaiseAsync(new(AlertType.GATEWAY_ERROR, AlertSeverity.CRITICAL, null, null, gateway.Id, null, null,
                                        "Bộ thu báo trạng thái lỗi.", null), ct);
                            }
                        }
                        else
                        {
                            var uav = await monitoring.LockUavAsync(id, ct);
                            if (uav is { IsActive: true } && uav.BatteryPercent < settings.UavLowBatteryPercent)
                                await alerts.RaiseAsync(new(AlertType.UAV_LOW_BATTERY, AlertSeverity.WARNING, null, null, null, uav.Id, null,
                                    "Pin UAV thấp hơn ngưỡng đã cấu hình.", uav.BatteryPercent), ct);
                        }
                        await repository.SaveAsync(ct);
                        return true;
                    }, ct);
                }
                after = page[^1].Id;
            }
        }
    }

    private async Task<(int FarmId, int ZoneId, int OwnerId)?> SensorScopeAsync(int farmId, int zoneId,
        int resourceId, RentalEntitlementResource resource, DateTimeOffset at, CancellationToken ct)
    {
        foreach (var ownerId in await registrations.FarmOwnerIdsAsync(farmId, ct))
        {
            var decision = await entitlements.AuthorizeAsync(new(farmId, ownerId, resource, resourceId, zoneId, at), ct);
            if (decision.Allowed) return (farmId, zoneId, ownerId);
        }
        return null;
    }
}
