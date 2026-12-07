namespace FarmMonitoring.Domain.Entities;

public sealed class UavServiceRequest
{
    public int Id { get; set; }
    public int FarmId { get; set; }
    public int? ZoneId { get; set; }
    public int RequestedById { get; set; }
    public string Type { get; set; } = "";
    public DateTimeOffset DesiredStartAt { get; set; }
    public DateTimeOffset DesiredEndAt { get; set; }
    public string Notes { get; set; } = "";
    public int Revision { get; set; } = 1;
    public string Status { get; set; } = "SUBMITTED";
    public int? CoveredContractId { get; set; }
    public string? CoverageReason { get; set; }
    public int? OperatorId { get; set; }
    public int? ScheduledById { get; set; }
    public int? MissionId { get; set; }
    public int? UavId { get; set; }
    public int? GatewayId { get; set; }
    public DateTimeOffset? StartAt { get; set; }
    public DateTimeOffset? EndAt { get; set; }
    public string FlightStatus { get; set; } = "NOT_SCHEDULED";
    public string? FlightNote { get; set; }
    public string UploadStatus { get; set; } = "NOT_REQUIRED";
    public string AcceptanceStatus { get; set; } = "PENDING";
    public string? AcceptanceReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public List<UavServiceQuote> Quotes { get; set; } = [];
    public List<UavServiceVideo> Videos { get; set; } = [];
    public List<UavServiceHistory> History { get; set; } = [];
}

public sealed class UavServiceQuote
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public int Version { get; set; }
    public string Scope { get; set; } = "";
    public int FlightMinutes { get; set; }
    public string LinesJson { get; set; } = "[]";
    public long TotalVnd { get; set; }
    public int CreatedById { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public int? AcceptedById { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public UavServicePayment? Payment { get; set; }
}
public sealed class UavServicePayment
{
    public int QuoteId { get; set; }
    public long AmountVnd { get; set; }
    public DateTimeOffset PaidAt { get; set; }
    public string Reference { get; set; } = "";
    public string EvidenceJson { get; set; } = "[]";
    public int VerifiedById { get; set; }
    public DateTimeOffset VerifiedAt { get; set; }
}
public sealed class UavServiceVideo
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public string StorageKey { get; set; } = "";
    public string Name { get; set; } = "";
    public long Bytes { get; set; }
    public double DurationSeconds { get; set; }
    public int? UploadedById { get; set; }
    public int? UploadedByGatewayId { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
    public DateTimeOffset RetainUntil { get; set; }
}
public sealed class UavServiceHistory
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public string Action { get; set; } = "";
    public int ActorId { get; set; }
    public DateTimeOffset At { get; set; }
    public string Note { get; set; } = "";
}
