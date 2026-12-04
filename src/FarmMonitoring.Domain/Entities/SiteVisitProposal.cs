namespace FarmMonitoring.Domain.Entities;

public sealed class SiteVisitProposal
{
    public int Id { get; set; }
    public int ConsultationId { get; set; }
    public Consultation Consultation { get; set; } = null!;
    public int Revision { get; set; }
    public string Channel { get; set; } = "ON_SITE";
    public string? OfficeCode { get; set; }
    public string? OfficeMapsUrl { get; set; }
    public string? OfficeLabel { get; set; }
    public decimal? DistanceKm { get; set; }
    public decimal? RouteDistanceMeters { get; set; }
    public decimal? DrivingDurationSeconds { get; set; }
    public decimal? PreparationDurationSeconds { get; set; }
    public string? PreparationReason { get; set; }
    public int? SuggestedLeadDays { get; set; }
    public int? ConfirmedLeadDays { get; set; }
    public string? LeadTimeReason { get; set; }
    public string? LeadTimePolicyVersion { get; set; }
    public DateOnly? PaymentDeadlineDate { get; set; }
    public DateTimeOffset? WorkStartAt { get; set; }
    public DateTimeOffset? PaymentDeadlineAt { get; set; }
    public string? PaymentScheduleType { get; set; }
    public int? PaymentBufferMinutes { get; set; }
    public int? PaymentLinkValidityMinutes { get; set; }
    public string? GardenAddress { get; set; }
    public string? VisitNotes { get; set; }
    public string? MapsUrl { get; set; }
    public DateTimeOffset? ProposedAt { get; set; }
    public long AmountVnd { get; set; }
    public string PricingMethod { get; set; } = "";
    public string? PricingVersion { get; set; }
    public string? PricingSnapshotJson { get; set; }
    public string? RouteSnapshotJson { get; set; }
    public string? TariffVersion { get; set; }
    public string? ManualReason { get; set; }
    public string? ChangeReason { get; set; }
    public int CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string ReviewStatus { get; set; } = "PENDING";
    public string? ReviewReason { get; set; }
    public int? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public int? ScheduledBy { get; set; }
    public DateTimeOffset? ScheduledAt { get; set; }
    public string? WorkStatus { get; set; }
    public DateTimeOffset? DepartedAt { get; set; }
    public DateTimeOffset? ArrivedAt { get; set; }
    public DateTimeOffset? SurveyStartedAt { get; set; }
    public DateTimeOffset? SurveyCompletedAt { get; set; }
    public int? SurveyDurationMinutes { get; set; }
    public decimal? ReturnDurationSeconds { get; set; }
    public DateTimeOffset? ExpectedReturnAt { get; set; }
    public DateTimeOffset? ReturnStartedAt { get; set; }
    public DateTimeOffset? ReturnedAt { get; set; }
    public DateTimeOffset? AffectedAt { get; set; }
    public int? WorkEngineerId { get; set; }
    public string? WorkIssue { get; set; }
    public int? InheritedPaymentProposalId { get; set; }
    public string? ArrivalEvidenceJson { get; set; }
    public SiteVisitPayment? Payment { get; set; }
    public List<PayOsTransaction> PayOsTransactions { get; set; } = [];
}

public sealed class SiteVisitPayment
{
    public int ProposalId { get; set; }
    public long PaidAmountVnd { get; set; }
    public DateTimeOffset PaidAt { get; set; }
    public string Reference { get; set; } = "";
    public DateTimeOffset VerifiedAt { get; set; }
    public int? VerifiedBy { get; set; }
    public string Source { get; set; } = "MANUAL";
    public long? PayOsTransactionId { get; set; }
    public SiteVisitBill? Bill { get; set; }
}

// Kept out of the ordinary proposal/history query; only administrators can read bills.
public sealed class SiteVisitBill
{
    public int ProposalId { get; set; }
    public string ImagesJson { get; set; } = "[]";
}
