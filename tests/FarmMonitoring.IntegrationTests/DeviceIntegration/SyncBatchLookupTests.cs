using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class SyncBatchLookupTests(ApiFactory factory)
{
    [Fact]
    public async Task Locked_sources_refresh_tracked_nodes_and_lookup_only_exact_pairs_including_pending_additions()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var now = DateTimeOffset.UtcNow;
        var farm = new Farm { Name = "Sync farm", CreatedAt = now };
        var zone = new Zone { Name = "Sync zone", Farm = farm, CreatedAt = now };
        var moved = new Zone { Name = "Moved zone", Farm = farm, CreatedAt = now };
        var node = new SensorNode { DeviceCode = Guid.NewGuid().ToString("N"), Name = "Sync sensor", Status = "ONLINE",
            CreatedAt = now, Zone = zone };
        var type = new SensorType { Code = Guid.NewGuid().ToString("N"), Name = "Test" };
        var first = new SensorChannel { SensorNode = node, ChannelCode = "first", CreatedAt = now, SensorType = type };
        var second = new SensorChannel { SensorNode = node, ChannelCode = "second", CreatedAt = now, SensorType = type };
        SensorReading Reading(SensorChannel channel, string key) => new()
        {
            SensorChannel = channel, SourceRecordKey = key, MeasuredAt = now, CollectedAt = now, ReceivedAt = now,
            Purpose = SensorReadingPurpose.Operational
        };
        db.Zones.Add(moved);
        var reviewed = Reading(first, "shared");
        reviewed.TimeReview = new SerialTimeReview
        {
            OriginalCollectedAt = DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds() - 30),
            RemovedAt = now, Proof = "fixture-proof"
        };
        db.SensorReadings.AddRange(reviewed, Reading(second, "shared"), Reading(first, "other"));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var tracked = await db.SensorNodes.Include(x => x.Zone).SingleAsync(x => x.Id == node.Id);
        await db.SensorNodes.Where(x => x.Id == node.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ZoneId, moved.Id));
        var repo = scope.ServiceProvider.GetRequiredService<ISyncRepository>();
        var sources = await repo.LockSensorsAsync([node.DeviceCode], default);
        Assert.Same(tracked, Assert.Single(sources.Nodes));
        Assert.Equal(moved.Id, tracked.Zone.Id);
        Assert.All(sources.Channels, c => Assert.Same(tracked, c.SensorNode));
        Assert.Equal(EntityState.Unchanged, db.Entry(tracked).State);
        var added = Reading(sources.Channels.Single(x => x.Id == second.Id), "local");
        repo.AddReading(added);
        var readings = await repo.FindReadingsAsync(new HashSet<(int, string)>
            { (first.Id, "shared"), (second.Id, "other"), (second.Id, "local") }, default);
        Assert.Equal(2, readings.Count);
        Assert.Same(added, readings[(second.Id, "local")]);
        Assert.Equal(first.Id, readings[(first.Id, "shared")].SensorChannelId);
        Assert.Equal(reviewed.TimeReview.OriginalCollectedAt, readings[(first.Id, "shared")].TimeReview?.OriginalCollectedAt);
        Assert.Empty(db.ChangeTracker.Entries<SerialTimeReview>());
        Assert.Same(added, Assert.Single(db.SensorReadings.Local));
        Assert.Equal(EntityState.Added, db.Entry(added).State);

        await db.SensorReadings.Where(x => x.Id == reviewed.Id).LoadAsync();
        var replay = await repo.FindReadingsAsync(new HashSet<(int, string)> { (first.Id, "shared") }, default);
        Assert.Equal(reviewed.TimeReview.OriginalCollectedAt, replay[(first.Id, "shared")].TimeReview?.OriginalCollectedAt);
    }
}
