using FarmMonitoring.Application.Common;
using System.Text.Json.Serialization;
using FarmMonitoring.Application.Interfaces;

namespace FarmMonitoring.Application.Features.Consultations;

public sealed record CreateSiteVisitOfficeRequest(string? Name, string? MapsUrl);
public sealed record SiteVisitChannelRequest(string Channel, int? ExpectedRevision, int? ExpectedProcessingVersion = null, string? Reason = null);
public sealed record SiteVisitCompleteRequest(int? ExpectedRevision, string? Issue = null);
public sealed record SiteVisitCalendarItem(int ConsultationId, int Revision, string CustomerName, string? Address, string? Office,
    DateTimeOffset Appointment, DateTimeOffset Start, DateTimeOffset End, DateTimeOffset? WorkStartAt,
    DateTimeOffset? ExpectedReturnAt, DateTimeOffset? ReturnedAt,
    string Status);
public sealed record SiteVisitPreviewRequest(string OfficeCode, [property: JsonConverter(typeof(SiteVisitDistanceConverter))] decimal DistanceKm = 0,
    string? MapsUrl = null, SiteVisitCoordinates? Destination = null, Guid? BaseQuoteId = null,
    SiteVisitRouteAdjustment? Adjustment = null);
public sealed record SiteVisitPricingSnapshot(SiteVisitTariff Tariff, decimal AppliedDistanceMeters, string Source, DateTimeOffset CalculatedAt);
public sealed record SiteVisitRouteAdjustment(decimal? DistanceKm, decimal? DurationSeconds, string? Source, string? Reason);
public sealed record SiteVisitRouteSnapshot(SiteVisitCoordinates Origin, SiteVisitCoordinates Destination,
    SiteVisitRoute? SystemRoute, decimal AppliedDistanceMeters, decimal AppliedDurationSeconds,
    SiteVisitRouteAdjustment? Adjustment, long? SystemAmountVnd, DateTimeOffset CalculatedAt, decimal? ReturnDurationSeconds = null);
public sealed record SiteVisitRouteQuote(int ConsultationId, int ActorId, int Revision, int ProcessingVersion,
    SiteVisitOffice Office, SiteVisitCoordinates Destination, SiteVisitFeePreview Preview);
public interface ISiteVisitRouteQuotes
{
    Guid Store(SiteVisitRouteQuote quote);
    SiteVisitRouteQuote? Find(Guid id);
}
public sealed record SiteVisitProposeRequest(int? ExpectedRevision, string? OfficeCode = null,
    [property: JsonConverter(typeof(SiteVisitDistanceConverter))] decimal? DistanceKm = null,
    string? MapsUrl = null, DateTimeOffset? ProposedAt = null, string? PricingVersion = null, long? ManualAmountVnd = null,
    string? ManualReason = null, string? Channel = null, string? Reason = null, string? GardenAddress = null,
    decimal? PreparationHours = null, int? ExpectedProcessingVersion = null,
    Guid? QuoteId = null, SiteVisitCoordinates? Destination = null, string? VisitNotes = null, int? SurveyDurationMinutes = null,
    string? PreparationDuration = null, string? SurveyDuration = null);
public sealed record SiteVisitReviewRequest(int? ExpectedRevision, string Decision, string? Reason = null);
public sealed record SiteVisitConfirmRequest(int? ExpectedRevision, long PaidAmountVnd, DateTimeOffset PaidAt, string Reference, EvidenceImageData[] Bills);
public sealed record SiteVisitScheduleRequest(int? ExpectedRevision);
public sealed record SiteVisitDepartRequest(int? ExpectedRevision);
public sealed record SiteVisitArriveRequest(int? ExpectedRevision, EvidenceImageData[]? Images, bool UpdateEvidence = false);
public sealed record SiteVisitStartSurveyRequest(int? ExpectedRevision);
public sealed record SiteVisitPaymentView(long PaidAmountVnd, DateTimeOffset PaidAt, string Reference, int? VerifiedBy, DateTimeOffset VerifiedAt, EvidenceImageData[]? Bills, string Source);
public sealed record PayOsAttemptView(long OrderCode, string? PaymentLinkId, string Status, DateTimeOffset ExpiresAt,
    string? CheckoutUrl, string? QrCode, DateTimeOffset? CreatedAt = null, long? AmountVnd = null);
public sealed record SiteVisitSnapshot(int Revision, string Channel, string? OfficeCode, string? OfficeLabel, decimal? DistanceKm,
    string? MapsUrl, DateTimeOffset? ProposedAt, long AmountVnd, string PricingMethod, string? PricingVersion, string? ManualReason,
    string? ChangeReason, int CreatedBy, DateTimeOffset CreatedAt, string ReviewStatus, string? ReviewReason, int? ReviewedBy,
    DateTimeOffset? ReviewedAt, string PaymentStatus, SiteVisitPaymentView? Payment, int? ScheduledBy, DateTimeOffset? ScheduledAt, PayOsAttemptView? PayOs, string? GardenAddress, string? OfficeMapsUrl,
    decimal? RouteDistanceMeters = null, decimal? DrivingDurationSeconds = null, int? SuggestedLeadDays = null,
    int? ConfirmedLeadDays = null, string? LeadTimeReason = null, string? LeadTimePolicyVersion = null, DateOnly? PaymentDeadlineDate = null,
    SiteVisitRouteSnapshot? Route = null, string? TariffVersion = null, DateTimeOffset? WorkStartAt = null,
    DateTimeOffset? PaymentDeadlineAt = null, string? PaymentScheduleType = null, int? PaymentBufferMinutes = null,
    int? PaymentLinkValidityMinutes = null, decimal? PreparationDurationSeconds = null, string? PreparationReason = null,
    string? VisitNotes = null, string? WorkStatus = null, DateTimeOffset? DepartedAt = null,
    DateTimeOffset? ArrivedAt = null, DateTimeOffset? SurveyStartedAt = null, DateTimeOffset? SurveyCompletedAt = null,
    EvidenceImageData[]? ArrivalImages = null)
{
    public SiteVisitPricingSnapshot? PricingSnapshot { get; init; }
    public SiteVisitTariff? AppliedTariff => PricingSnapshot?.Tariff ?? SiteVisitPricing.HistoricalTariff(TariffVersion);
    public int? SurveyDurationMinutes { get; init; }
    public decimal? ReturnDurationSeconds { get; init; }
    public DateTimeOffset? ExpectedSurveyEndAt { get; init; }
    public DateTimeOffset? ExpectedReturnAt { get; init; }
    public DateTimeOffset? ReturnStartedAt { get; init; }
    public DateTimeOffset? ReturnedAt { get; init; }
    public DateTimeOffset? AffectedAt { get; init; }
    public string? WorkIssue { get; init; }
    public bool CanDepart { get; init; }
    public string? CanDepartReason { get; init; }
    public DateTimeOffset? ExpectedDepartureAt { get; init; }
    public bool DepartedLate => DepartedAt is { } actual && ExpectedDepartureAt is { } expected && actual > expected;
    public SiteVisitFeeBreakdown? Breakdown => AppliedTariff is { } tariff &&
        (PricingSnapshot?.AppliedDistanceMeters ?? Route?.AppliedDistanceMeters ?? RouteDistanceMeters) is decimal meters
            ? SiteVisitPricing.ExplainFee(meters, AmountVnd, tariff.Version, tariff) : null;
}
public sealed record SiteVisitState(string? Channel, int Revision, SiteVisitSnapshot? Current, SiteVisitSnapshot[] History, IReadOnlyList<SiteVisitOffice> Offices, bool PayOsEnabled, SiteVisitTariff? Tariff, bool RoadRoutingEnabled = false, string? ProcessingChannel = null,
    int ProcessingVersion = 0, bool CanChangeProcessingChannel = false, DateTimeOffset? CompletedAt = null, bool CanComplete = false,
    DateTimeOffset? ServerNow = null)
{ public Mf01ScheduleView? Schedule { get; init; } }
