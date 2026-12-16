namespace FarmMonitoring.Domain.Entities;

public enum GroundTestState { PREPARED, RUNNING, SYNCING, VERIFIED, FAILED, EXPIRED, CANCELLED, INVALIDATED }

public sealed class InstallationGroundTestSession
{
    public Guid Id { get; init; }
    public Guid ExecutionId { get; init; }
    public Guid? RetryOf { get; init; }
    public int JobId { get; init; }
    public int TripId { get; init; }
    public int GatewayId { get; init; }
    public int TechnicianId { get; init; }
    public int Revision { get; init; }
    public string SnapshotJson { get; init; } = "";
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset? StartedAt { get; internal set; }
    public DateTimeOffset? CollectionEndedAt { get; internal set; }
    public DateTimeOffset? SealedAt { get; internal set; }
    public DateTimeOffset? ClosedAt { get; internal set; }
    public GroundTestState State { get; internal set; }
    public string? Reason { get; internal set; }
}

public sealed class InstallationGroundTestBatch
{
    public long Id { get; init; }
    public Guid SessionId { get; init; }
    public Guid RequestId { get; init; }
    public string Action { get; init; } = "";
    public string PayloadHash { get; init; } = "";
    public string ReceiptJson { get; init; } = "";
    public DateTimeOffset ReceivedAt { get; init; }
}

public sealed class InstallationGroundTestRecord
{
    public long Id { get; init; }
    public Guid SessionId { get; init; }
    public Guid RequestId { get; init; }
    public int RegistrationId { get; init; }
    public long Sequence { get; init; }
    public string SampleKey { get; init; } = "";
    public string PayloadHash { get; init; } = "";
    public string PayloadJson { get; init; } = "";
    public DateTimeOffset ReceivedAt { get; init; }
}
