using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Interfaces;

public sealed record LockedSyncSources(IReadOnlyList<SensorNode> Nodes, IReadOnlyList<SensorChannel> Channels);

public interface ISyncRepository
{
    Task<HashSet<int>> ActiveGatewayFarmsAsync(int gatewayId, DateTimeOffset now, CancellationToken ct);
    Task<SyncBatch?> FindBatchAsync(int gatewayId, string key, CancellationToken ct);
    Task<IReadOnlyList<SensorChannel>> LockChannelsAsync(string[] nodeCodes, CancellationToken ct);
    Task<LockedSyncSources> LockSensorsAsync(string[] nodeCodes, CancellationToken ct);
    Task<Dictionary<(int ChannelId, string Key), SensorReading>> FindReadingsAsync(
        IReadOnlySet<(int ChannelId, string Key)> keys, CancellationToken ct);
    Task<IReadOnlyList<CollectionAttempt>> AttemptsAsync(int missionId, CancellationToken ct);
    Task<bool> HasOperationalRecordAsync(int missionId, int nodeId, CancellationToken ct);
    void AddReading(SensorReading reading);
    void AddAttempt(CollectionAttempt attempt);
    void AddBatch(SyncBatch batch);
    Task<Dictionary<(int NodeId, string Key), ArchivedSensorRecord>> FindArchivedAsync(
        IReadOnlySet<(int NodeId, string Key)> keys, CancellationToken ct);
    void AddArchived(ArchivedSensorRecord record);
    Task SaveAsync(CancellationToken ct);
}
