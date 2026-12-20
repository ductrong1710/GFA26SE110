using FarmMonitoring.Application.Features.Alerts;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class AlertMonitoringBatchTests(ApiFactory factory)
{
    [Fact]
    public async Task Sensor_page_uses_valid_operational_measurement_time_and_channel_creation_fallback()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var now = new DateTimeOffset(2026, 1, 15, 8, 0, 0, TimeSpan.Zero);
        var node = new SensorNode
        {
            DeviceCode = Guid.NewGuid().ToString("N"), Name = "Monitor", Status = "ONLINE", BatteryPercent = 20, CreatedAt = now.AddDays(-1),
            Zone = new Zone { Name = "Monitor zone", CreatedAt = now, Farm = new Farm { Name = "Monitor farm", CreatedAt = now } }
        };
        var type = new SensorType { Code = Guid.NewGuid().ToString("N"), Name = "Test" };
        SensorThreshold Threshold(string code) => new()
        {
            SensorChannel = new SensorChannel { SensorNode = node, ChannelCode = code, CreatedAt = now.AddMinutes(-10), SensorType = type },
            CreatedAt = now, DataTimeoutMinutes = 5, LowBatteryPercent = 20
        };
        var first = Threshold("first");
        var second = Threshold("second");
        db.SensorThresholds.AddRange(first, second);
        SensorReading Reading(string key, int age, bool valid, SensorReadingPurpose? purpose) => new()
        {
            SensorChannel = first.SensorChannel, MeasuredAt = now.AddMinutes(-age), CollectedAt = now, ReceivedAt = now,
            SourceRecordKey = key, Purpose = purpose, IsValid = valid
        };
        db.SensorReadings.AddRange(Reading("operational", 7, true, SensorReadingPurpose.Operational),
            Reading("invalid", 1, false, SensorReadingPurpose.Operational), Reading("legacy", 2, true, null));
        await db.SaveChangesAsync();

        var monitoring = scope.ServiceProvider.GetRequiredService<IAlertMonitoringRepository>();
        var page = await monitoring.ListPageAsync(MonitoringResource.SensorChannel,
            Math.Min(first.SensorChannelId, second.SensorChannelId) - 1, default);
        Assert.Equal(new SensorCheck(now.AddMinutes(-7), 5, 20, 20), page.Single(x => x.Id == first.SensorChannelId).Sensor);
        Assert.Equal(new SensorCheck(now.AddMinutes(-10), 5, 20, 20), page.Single(x => x.Id == second.SensorChannelId).Sensor);
    }
}
