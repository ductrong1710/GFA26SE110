namespace FarmMonitoring.Domain.Entities;

public enum CropConversionStatus { Consulting, Planning, Completed, Cancelled, Exception, PlanReview, EstimateOffered, EstimateExpired, ReadyForFieldWork, ReadyWithoutFieldWork, EstimateDeclined, Reconsulting, AwaitingOwnerResult, AwaitingPayment, AwaitingSettlement }
public enum CropFlexAllocationStatus { Held, Released, Consumed }
public enum CropConversionPlanStatus { Draft, Submitted, Returned, Approved }
public enum CropConversionEstimateStatus { Offered, Accepted, Expired, Cancelled, Declined }
public enum CropConversionResponseAction { Closed, Reissued, Reconsult }

public sealed class CropConversion
{
    public int Id { get; set; }
    public int RentalZoneId { get; set; }
    public ElectronicRentalZone RentalZone { get; set; } = null!;
    public int ZoneId { get; set; }
    public int ConsultationId { get; set; }
    public Consultation Consultation { get; set; } = null!;
    public int OwnerId { get; set; }
    public string PreviousCrop { get; set; } = "";
    public string RequestedCrop { get; set; } = "";
    public string? Notes { get; set; }
    public DateOnly? RequestedDate { get; set; }
    public CropConversionStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string? CancellationReason { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public int? CancelledById { get; set; }
    public DateTimeOffset? ExecutionDeadlineAt { get; set; }
    public DateTimeOffset? ResultPublishedAt { get; set; }
    public int? ResultPublishedById { get; set; }
    public string? ResultSnapshotJson { get; set; }
    public string? ResultHash { get; set; }
    public DateTimeOffset? ResultAcceptedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public int? CompletedById { get; set; }
    public string? ExecutionIssue { get; set; }
}

public sealed class CropFlexAllocation
{
    public int Id { get; set; }
    public int ConversionId { get; set; }
    public CropConversion Conversion { get; set; } = null!;
    public int QuoteVersion { get; set; }
    public long AmountVnd { get; set; }
    public CropFlexAllocationStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SettledAt { get; set; }
    public long ReleasedAmountVnd { get; set; }
}

public sealed class CropConversionSettlement
{
    public int Id { get; set; }
    public int ConversionId { get; set; }
    public int EstimateId { get; set; }
    public int? AcceptanceId { get; set; }
    public int Version { get; set; }
    public string Sha256 { get; set; } = "";
    public string SnapshotJson { get; set; } = "";
    public int PublishedById { get; set; }
    public DateTimeOffset PublishedAt { get; set; }
    public int? AcceptedById { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public string? Consent { get; set; }
    public byte[]? ConfirmationPdf { get; set; }
    public string? PdfSha256 { get; set; }
}

public sealed class CropConversionPlan
{
    public int Id { get; set; }
    public int ConversionId { get; set; }
    public CropConversion Conversion { get; set; } = null!;
    public int Version { get; set; }
    public int AuthorId { get; set; }
    public CropConversionPlanStatus Status { get; set; }
    public int SurveyReportId { get; set; }
    public string SnapshotJson { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public int? ReviewedById { get; set; }
    public string? ReviewReason { get; set; }
}

public sealed class CropConversionEstimate
{
    public int Id { get; set; }
    public int ConversionId { get; set; }
    public CropConversion Conversion { get; set; } = null!;
    public int PlanId { get; set; }
    public CropConversionPlan Plan { get; set; } = null!;
    public int Version { get; set; }
    public CropConversionEstimateStatus Status { get; set; }
    public int? HoldId { get; set; }
    public RentalStockHold? Hold { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public string SnapshotJson { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public int? AcceptedById { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public string? Consent { get; set; }
    public string? CloseReason { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public int? DeclinedById { get; set; }
    public string? DeclineCategory { get; set; }
    public CropConversionResponseAction? ResponseAction { get; set; }
    public int? ResponseById { get; set; }
    public DateTimeOffset? ResponseAt { get; set; }
    public string? ResponseNote { get; set; }
    public int? PreferredEngineerId { get; set; }
}
