using System.Text.Json.Serialization;

namespace FarmMonitoring.Application.Features.Installations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PrepareGroundTest(int ExpectedRevision, Guid ExecutionId, int[] SensorGatewaySerialIds);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record GroundVersion(int ExpectedRevision, Guid ExecutionId);
public sealed record GroundChannel(int ChannelId, string ChannelCode, string MeasurementCode);
public sealed record GroundSensor(int SetupId, int SerialId, string Serial, int DriverId, string DriverCode,
    string DriverVersion, int SamplingIntervalMs, GroundChannel[] Channels);
public sealed record GroundTarget(int ZoneId, int SensorGatewaySerialId, int SensorGatewaySetupId,
    int SensorGatewayId, int SensorNodeId, string DeviceCode, int RegistrationId,
    string BoardType, string FirmwareVersion, string ManifestHash,
    int ClusterConfigurationId, int ClusterVersion, string ClusterHash,
    int SensorConfigurationId, int SensorVersion, string PayloadHash, GroundSensor[] Sensors);
public sealed record GroundScope(int FarmId, int GatewayId, int TripId, GroundTarget[] Targets);
public sealed record GroundReadiness(bool CanPrepare, bool CanStart, string[] Blockers, GroundScope? Scope);
public sealed record GroundSessionView(Guid SessionId, Guid ExecutionId, int JobId, string State, string? Reason,
    DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? StartedAt, DateTimeOffset? CollectionEndedAt,
    DateTimeOffset? SealedAt, DateTimeOffset? ClosedAt, bool Current, bool CanCollect,
    string[] Blockers, GroundScope Scope, string[] ReceiptKeys, Guid? RetryOf,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GroundEvaluation? Evaluation = null);

[JsonConverter(typeof(JsonStringEnumConverter<GroundSensorStatus>))]
public enum GroundSensorStatus { NO_DATA, IN_PROGRESS, MISSING_CHANNELS, INVALID_DATA, PASSED, FAILED, CONFIGURATION_INVALIDATED }

public sealed record GroundChannelResult(int ChannelId, string ChannelCode, string MeasurementCode,
    string? QualityStatus, decimal? Value);
public sealed record GroundSensorResult(int ZoneId, int SensorGatewayId, int SensorNodeId, int RegistrationId,
    int SetupId, int SerialId, string Serial, string DriverCode, GroundSensorStatus Status, string? SampleKey,
    string? RecordId, long? MeasuredAt, long? CollectedAt, GroundChannelResult[] Channels);
public sealed record GroundEvaluation(bool Finalized, int Passed, int Failed, GroundSensorResult[] Sensors);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record GroundMeasurement(string SensorInstanceCode, string ChannelCode, string QualityStatus,
    [property: JsonRequired] decimal? Value);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record GroundSource(int RegistrationId, int SensorNodeId, int SensorGatewayId, string DeviceCode,
    string RecordId, long Sequence, long MeasuredAt, long CollectedAt, bool TimeSynced, int SchemaVersion,
    int ClusterConfigurationId, string ClusterConfigurationHash, int ConfigurationId, int ConfigurationVersion,
    string ConfigurationHash, GroundMeasurement[] Measurements);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record GroundCommand(Guid ExecutionId, Guid RequestId, GroundSource[]? Records = null,
    bool EndCollection = false, string[]? ReceiptKeys = null, string? ErrorCode = null);
public sealed record GroundResponse(GroundSessionView Session, Guid RequestId, string PayloadHash, string[] ReceiptKeys);

public sealed record GroundHistoryItem(Guid SessionId, DateTimeOffset CreatedAt, string State, DateTimeOffset? SealedAt);

public interface IInstallationGroundTests
{
    Task<GroundHistoryItem[]> GroundIndexAsync(int jobId, int actor, CancellationToken ct);
    Task<GroundReadiness> ReadinessAsync(int jobId, int actor, int[] serials, CancellationToken ct);
    Task<GroundSessionView> PrepareGroundAsync(int jobId, int actor, PrepareGroundTest input, Guid? retryOf, CancellationToken ct);
    Task<GroundSessionView[]> GroundHistoryAsync(int jobId, int actor, Guid? id, GroundVersion? cancel, CancellationToken ct);
    Task<GroundSessionView?> PollGroundAsync(int gatewayId, Guid? id, CancellationToken ct);
    Task<GroundResponse> GroundEventAsync(int gatewayId, Guid id, string action, GroundCommand input, CancellationToken ct);
}
