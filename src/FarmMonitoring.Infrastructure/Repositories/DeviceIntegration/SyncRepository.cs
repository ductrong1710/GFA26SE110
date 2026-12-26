using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class SyncRepository(AppDbContext db) : ISyncRepository
{
    public Task<HashSet<int>> ActiveGatewayFarmsAsync(int gatewayId, DateTimeOffset now, CancellationToken ct) =>
        db.RentalDeviceAssignments.Where(a => a.GatewayId == gatewayId && a.ReturnedAt == null &&
            a.Contract.Status == RentalStatus.ACTIVE && a.Contract.StartAt <= now && now < a.Contract.EndAt &&
            db.UserFarms.Any(f => f.FarmId == a.Contract.FarmId && f.Farm.IsActive &&
                f.UserId == a.Contract.OwnerId && f.User.IsActive && f.User.UserRoles.Any(r => r.Role.Name == RoleNames.FarmOwner)))
        .Select(a => a.Contract.FarmId).Distinct().ToHashSetAsync(ct);

    public Task<SyncBatch?> FindBatchAsync(int gatewayId, string key, CancellationToken ct) =>
        db.SyncBatches.SingleOrDefaultAsync(x => x.GatewayId == gatewayId && x.BatchKey == key, ct);
    public async Task<IReadOnlyList<SensorChannel>> LockChannelsAsync(string[] nodeCodes, CancellationToken ct) =>
        (await LockSensorsAsync(nodeCodes, ct)).Channels;

    public async Task<LockedSyncSources> LockSensorsAsync(string[] nodeCodes, CancellationToken ct)
    {
        if (nodeCodes.Length == 0) return new([], []);
        // A mission may already track these nodes. A tracking query would reuse their pre-lock values.
        var nodes = await db.SensorNodes.FromSqlInterpolated(
            $"SELECT * FROM sensor_nodes WHERE device_code = ANY ({nodeCodes}) ORDER BY id FOR UPDATE")
            .AsNoTracking().ToArrayAsync(ct);
        if (nodes.Length == 0) return new([], []);
        var local = db.SensorNodes.Local;
        for (var i = 0; i < nodes.Length; i++)
        {
            var snapshot = nodes[i];
            var tracked = local.FindEntry(snapshot.Id);
            if (tracked is null)
            {
                db.SensorNodes.Attach(snapshot);
                continue;
            }
            tracked.CurrentValues.SetValues(snapshot);
            tracked.OriginalValues.SetValues(snapshot);
            tracked.State = EntityState.Unchanged;
            nodes[i] = tracked.Entity;
        }
        var zoneIds = nodes.Select(x => x.ZoneId).Distinct().ToArray();
        await db.Zones.Where(x => zoneIds.Contains(x.Id)).LoadAsync(ct);
        // Lock channels in ascending order across gateways. EF fixes up their tracked nodes and zones.
        var nodeIds = nodes.Select(x => x.Id).ToArray();
        var channels = await db.SensorChannels.FromSqlInterpolated(
            $"SELECT * FROM sensor_channels WHERE sensor_node_id = ANY ({nodeIds}) ORDER BY id FOR UPDATE")
            .ToListAsync(ct);
        return new(nodes, channels);
    }

    public async Task<Dictionary<(int ChannelId, string Key), SensorReading>> FindReadingsAsync(
        IReadOnlySet<(int ChannelId, string Key)> keys, CancellationToken ct)
    {
        if (keys.Count == 0) return [];
        // Zip the two arrays so shared source keys never load a cross product of unrelated channels.
        var pairs = keys.ToArray();
        var ids = pairs.Select(x => x.ChannelId).ToArray();
        var sources = pairs.Select(x => x.Key).ToArray();
        // Replay compares the original collection time and returns the current review decision.
        // The outer projection excludes the full review proof and audit data from the result.
        var readings = await db.SensorReadings.FromSqlInterpolated($"""
            SELECT r.* FROM sensor_readings r
            JOIN unnest({ids}, {sources}) AS k(channel_id, source_key)
              ON r.sensor_channel_id = k.channel_id AND r.source_record_key = k.source_key
            """).AsNoTracking().Select(x => new SensorReading
            {
                SensorChannelId = x.SensorChannelId, SourceRecordKey = x.SourceRecordKey,
                Purpose = x.Purpose, InstallationJobId = x.InstallationJobId, MissionId = x.MissionId,
                Value = x.Value, MeasuredAt = x.MeasuredAt, CollectedAt = x.CollectedAt, QualityStatus = x.QualityStatus,
                HistoricalFarmId = x.HistoricalFarmId, HistoricalZoneId = x.HistoricalZoneId,
                HistoricalOwnerId = x.HistoricalOwnerId, HistoricalSensorSerial = x.HistoricalSensorSerial,
                HistoricalSetupId = x.HistoricalSetupId, HistoricalSerialId = x.HistoricalSerialId,
                OfflineGrantId = x.OfflineGrantId, CollectionElapsedMilliseconds = x.CollectionElapsedMilliseconds,
                TimeProofHash = x.TimeProofHash,
                TimeReview = x.TimeReview == null ? null : new SerialTimeReview
                {
                    OriginalCollectedAt = x.TimeReview.OriginalCollectedAt,
                    Approved = x.TimeReview.Approved
                }
            }).ToDictionaryAsync(x => (x.SensorChannelId, x.SourceRecordKey), ct);
        foreach (var local in db.SensorReadings.Local)
        {
            var key = (local.SensorChannelId, local.SourceRecordKey);
            // A previously tracked reading may not have loaded its review. In that case
            // keep the original timestamp from the database instead of losing it on retry.
            if (!keys.Contains(key)) continue;
            if (local.TimeReview is null && readings.TryGetValue(key, out var stored) && stored.TimeReview is not null)
                continue;
            readings[key] = local;
        }
        return readings;
    }

    public async Task<IReadOnlyList<CollectionAttempt>> AttemptsAsync(int missionId, CancellationToken ct) =>
        await db.CollectionAttempts.Where(x => x.MissionId == missionId).ToListAsync(ct);
    public async Task<bool> HasOperationalRecordAsync(int missionId, int nodeId, CancellationToken ct) =>
        db.SensorReadings.Local.Any(x => x.MissionId == missionId && x.HistoricalSensorNodeId == nodeId &&
            x.Purpose == SensorReadingPurpose.Operational) ||
        await db.SensorReadings.AnyAsync(x => x.MissionId == missionId && x.HistoricalSensorNodeId == nodeId &&
            x.Purpose == SensorReadingPurpose.Operational, ct);
    public void AddReading(SensorReading reading) => db.SensorReadings.Add(reading);
    public void AddAttempt(CollectionAttempt attempt) => db.CollectionAttempts.Add(attempt);
    public void AddBatch(SyncBatch batch) => db.SyncBatches.Add(batch);
    public async Task<Dictionary<(int NodeId, string Key), ArchivedSensorRecord>> FindArchivedAsync(
        IReadOnlySet<(int NodeId, string Key)> keys, CancellationToken ct)
    {
        if (keys.Count == 0) return [];
        var pairs = keys.ToArray();
        var ids = pairs.Select(x => x.NodeId).ToArray();
        var sources = pairs.Select(x => x.Key).ToArray();
        var archived = await db.ArchivedSensorRecords.FromSqlInterpolated($"""
            SELECT a.* FROM archived_sensor_records a
            JOIN unnest({ids}, {sources}) AS k(node_id, source_key)
              ON a.sensor_node_id = k.node_id AND a.source_record_key = k.source_key
            """).AsNoTracking().Select(x => new ArchivedSensorRecord
            {
                SensorNodeId = x.SensorNodeId, SourceRecordKey = x.SourceRecordKey,
                MissionId = x.MissionId, PayloadJson = x.PayloadJson
            }).ToDictionaryAsync(x => (x.SensorNodeId, x.SourceRecordKey), ct);
        foreach (var local in db.ArchivedSensorRecords.Local)
        {
            var key = (local.SensorNodeId, local.SourceRecordKey);
            if (keys.Contains(key)) archived[key] = local;
        }
        return archived;
    }

    public void AddArchived(ArchivedSensorRecord record) => db.ArchivedSensorRecords.Add(record);
    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
