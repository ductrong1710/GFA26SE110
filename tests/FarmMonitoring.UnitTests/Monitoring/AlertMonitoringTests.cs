using FarmMonitoring.Application.Features.Alerts;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.UnitTests;

public sealed class AlertMonitoringTests
{
    [Fact]
    public async Task Healthy_page_advances_and_suspect_channels_are_rechecked_under_lock_before_raising_alerts()
    {
        var now = new DateTimeOffset(2026, 1, 15, 8, 0, 0, TimeSpan.Zero);
        var locked = new List<int>();
        var transactions = 0;
        var monitoring = SyncRetryTests.Proxy<IAlertMonitoringRepository>((method, args) => method.Name switch
        {
            "ListPageAsync" => Task.FromResult<MonitoringItem[]>(((MonitoringResource)args[0]!, (int)args[1]!) switch
            {
                (MonitoringResource.SensorChannel, 0) =>
                    [new(1, new(now.AddMinutes(-5), 5, 20, 20)), new(2, new(now.AddDays(-1), null, null, 20))],
                (MonitoringResource.SensorChannel, 2) =>
                    [new(3, new(now.AddMinutes(-6), 5, 50, 20)), new(4, new(now, 5, 19, 20))],
                _ => []
            }),
            "LockSensorAsync" => Recheck((int)args[0]!),
            _ => throw new InvalidOperationException(method.Name)
        });
        Task<SensorMonitor?> Recheck(int id)
        {
            locked.Add(id);
            Assert.Equal(locked.Count, transactions);
            return Task.FromResult<SensorMonitor?>(new(new SensorThreshold
            {
                SensorChannelId = id, DataTimeoutMinutes = 5, LowBatteryPercent = 20,
                SensorChannel = new SensorChannel { CreatedAt = now.AddDays(-1), SensorNode = new SensorNode { BatteryPercent = 80 } }
            }, now));
        }
        var repository = SyncRetryTests.Proxy<IAlertRepository>((method, args) =>
        {
            if (method.Name == "SaveAsync") return Task.CompletedTask;
            Assert.Equal("InTransactionAsync", method.Name);
            transactions++;
            return ((Delegate)args[0]!).DynamicInvoke();
        });
        var service = new AlertMonitoringService(monitoring, repository, null!, null!, null!, new(), new FixedClock(now));
        await service.RunOnceAsync(default);
        Assert.Equal([3, 4], locked);
        Assert.Equal(2, transactions);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
