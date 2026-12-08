namespace FarmMonitoring.Domain.Entities;

public enum SensorReadingPurpose { Operational, InstallationTest, PendingTimeReview }

public sealed class SensorReading
{
    public long Id { get; set; }
    public SerialTimeReview? TimeReview { get; set; }
    public int SensorChannelId { get; set; }
    public SensorChannel SensorChannel { get; set; } = null!;
    public int? GatewayId { get; set; }
    public Gateway? Gateway { get; set; }
    public int? MissionId { get; set; }
    public Mission? Mission { get; set; }
    public SensorReadingPurpose? Purpose { get; set; }
    public int? InstallationJobId { get; set; }
    public InstallationJob? InstallationJob { get; set; }
    public Guid? OfflineGrantId { get; set; }
    public OfflineCollectionGrant? OfflineGrant { get; set; }
    public long? CollectionElapsedMilliseconds { get; set; }
    public int? TimeUncertaintyMilliseconds { get; set; }
    public string? TimeVerificationStatus { get; set; }
    public string? TimeProofHash { get; set; }
    public string SourceRecordKey { get; set; } = "";
    public decimal Value { get; set; }
    public DateTimeOffset MeasuredAt { get; set; }
    public DateTimeOffset CollectedAt { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    // Immutable provenance captured from Backend-verified entitlement at collection time.
    // Nullable only for legacy rows whose ownership cannot be proven safely.
    public int? HistoricalFarmId { get; set; }
    public int? HistoricalZoneId { get; set; }
    public int? HistoricalOwnerId { get; set; }
    public int? HistoricalSensorNodeId { get; set; }
    public string? HistoricalSensorSerial { get; set; }
    public string? HistoricalChannelCode { get; set; }
    public int? HistoricalContractId { get; set; }
    public int? HistoricalSetupId { get; set; }
    public int? HistoricalSerialId { get; set; }
    public string? HistoricalEntitlementSource { get; set; }
    public DateTimeOffset? HistoricalEntitlementStartsAt { get; set; }
    public DateTimeOffset? HistoricalEntitlementEndsAt { get; set; }
    public string? QualityStatus { get; set; }
    public bool IsValid { get; set; } = true;
    public string? ValidationError { get; set; }
}

public sealed class SerialTimeReview
{
    public long ReadingId { get; set; }
    public SensorReading Reading { get; set; } = null!;
    public DateTimeOffset RemovedAt { get; set; }
    public DateTimeOffset OriginalCollectedAt { get; set; }
    public int ObservedRoundTripMilliseconds { get; set; }
    public string Proof { get; set; } = "";
    public int? ReviewedById { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? Evidence { get; set; }
    public bool? Approved { get; set; }
}
