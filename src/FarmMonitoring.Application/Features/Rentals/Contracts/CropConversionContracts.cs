using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.TechnicalFees;
using FarmMonitoring.Application.Features.Installations;

namespace FarmMonitoring.Application.Features.Rentals;

public sealed record CropConversionInput(string? Crop, DateOnly? RequestedDate, string? Notes);
public sealed record CropFlexBalance(string? Package, long LimitVnd, long UsedVnd, long HeldVnd, long AvailableVnd,
    DateTimeOffset ExpiresAt);
public sealed record CropConversionDevice(int SetupId, string Serial, string? Sku, string Name, decimal? MonthlyRentVnd,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt, int RentalId, int? SupplementId, int? SensorNodeId,
    int[] ChannelIds, decimal Latitude, decimal Longitude, int? ZoneExpansionId = null);
public sealed record CropFlexHistory(int RequestId, int QuoteVersion, string Status, long AmountVnd,
    DateTimeOffset CreatedAt, DateTimeOffset? SettledAt, long ReleasedAmountVnd = 0);
public sealed record CropConversionEligibility(int ZoneId, string Zone, string Farm, int RentalId, string? Crop,
    DateTimeOffset EndsAt, int? OpenRequestId, bool HasConflictingRequest, CropFlexBalance CropFlex,
    CropConversionDevice[] Devices, CropFlexHistory[] History);
public sealed record CropConversionView(int Id, int ConsultationId, int ZoneId, string Zone, string Farm,
    string PreviousCrop, string RequestedCrop, DateOnly? RequestedDate, string? Notes, string Status, DateTimeOffset CreatedAt,
    string? CancellationReason = null, int? ElectronicRentalId = null);
public sealed record CropConversionDetail(CropConversionView Request, BoundaryPolygon? FarmBoundary, BoundaryPolygon? ZoneBoundary,
    CropConversionDevice[] Devices, CropFlexBalance CropFlex, CropFlexHistory[] History,
    CropConversionPlanView? Plan = null, CropConversionEstimateView? Estimate = null,
    bool CanEditPlan = false, bool CanReviewPlan = false, bool CanConfirmEstimate = false, bool CanCancel = false,
    CropConversionEstimateView[]? EstimateHistory = null, CropConversionPlanView[]? PlanHistory = null,
    bool CanResolveDecline = false, string? EngineerName = null, int? ApprovedSurveyReportId = null,
    string? ReconsultationNote = null, CropConversionResultView? Result = null,
    bool CanPublishResult = false, bool CanConfirmResult = false, DateTimeOffset? ExecutionDeadlineAt = null,
    string? ExecutionIssue = null, int? InstallationJobId = null, bool CanSchedule = false,
    bool CanPay = false, CropConversionResultView[]? SettlementHistory = null, bool CanOpenAcceptance = false,
    bool CanReissueSettlement = false, bool CanResumeExecution = false);
public sealed record CropConversionPlanLine(int? SetupId, CropConversionAction Action, int? ProductId, int Quantity, string? Reason);
public sealed record CropConversionPreviewInput(DateOnly CompletionDate, string? OfficeCode, bool ConfigureZone,
    CropConversionPlanLine[] Lines, string? Notes = null);
public sealed record CropConversionPlanSave(int ExpectedVersion, CropConversionPreviewInput Input);
public sealed record CropConversionPlanDecision(int Version, bool Approve, string? Reason, int? EstimateVersion = null,
    DateOnly? CompletionDate = null, CropConversionPrice? ExpectedPrice = null);
public sealed record CropConversionEstimateConsent(int Version, string? Sha256, bool Agreed);
public sealed record CropConversionEstimateDecline(int Version, string? Sha256, string? Category, string? Reason);
public sealed record CropConversionReconsultation(int Version, string? Note);
public sealed record CropConversionCancellation(string? Reason, string? ExpectedStatus = null, int? EstimateVersion = null);
public sealed record CropConversionResumption(int EstimateVersion, string? Note);
public sealed record CropConversionResultInput(int Version, string? Sha256, string? Note, int? ExpectedResultVersion = null);
public sealed record CropSettlementDevice(int StockSerialId, int LineId, string Serial, string Name, string? Sku);
public sealed record CropSettlementConfiguration(int Id, int Version, string Sha256);
public sealed record CropConversionResultSnapshot(int EstimateVersion, string EstimateHash, string PreviousCrop, string RequestedCrop,
    string Note, long CustomerPayableVnd, long SupportUsedVnd, int? SettlementVersion = null, CropConversionPrice? Price = null,
    int? AcceptanceId = null, int? ReportId = null, int? JobId = null, CropSettlementDevice[]? Devices = null,
    CropFieldAction[]? Actions = null, long RentalDecreaseVnd = 0, CropSettlementConfiguration[]? Configurations = null);
public sealed record CropConversionResultView(int Version, string Sha256, CropConversionResultSnapshot Snapshot,
    DateTimeOffset PublishedAt, DateTimeOffset? CompletedAt, DateTimeOffset? AcceptedAt = null, string? PdfSha256 = null);
public sealed record CropConversionNewDevice(int ProductId, int TypeId, string Sku, string Name, int PriceRevision, decimal MonthlyRentVnd);
public sealed record CropConversionPlanItem(CropConversionAction Action, CropConversionDevice? Before,
    CropConversionNewDevice? NewDevice, int Quantity, string? Reason);
public sealed record CropConversionRoadBasis(string OfficeCode, string Office, SiteVisitCoordinates Origin, SiteVisitCoordinates Destination,
    decimal DistanceMeters, decimal DurationSeconds, SiteVisitTariff Tariff);
public sealed record CropConversionPlanSnapshot(string PreviousCrop, string RequestedCrop, CropConversionPreviewInput Input,
    CropConversionPlanItem[] Items, CropConversionRoadBasis? Road, TechnicalFeePolicy TechnicalPolicy,
    ZoneCropFlexSnapshot? Enrollment, CropConversionPrice Price, long AvailableBeforeVnd, DateTimeOffset ZoneEndsAt,
    bool RequiresFieldWork, int CountBefore, int CountAfter);
public sealed record CropConversionPlanView(int Version, string Status, string? ReviewReason, DateTimeOffset CreatedAt,
    DateTimeOffset? SubmittedAt, DateTimeOffset? ReviewedAt, CropConversionPlanSnapshot Snapshot);
public sealed record CropConversionEstimateSnapshot(int PlanVersion, int Version, int? ApprovedById, DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt, CropConversionPlanSnapshot Plan, string Consent);
public sealed record CropConversionEstimateView(int Version, string Status, string Sha256, DateTimeOffset? AcceptedAt,
    int? AcceptedById, int? InstallationRequestId, string? CloseReason, CropConversionEstimateSnapshot Snapshot,
    string? DeclineCategory = null, DateTimeOffset? DeclinedAt = null, string? ResponseAction = null,
    DateTimeOffset? ResponseAt = null, string? ResponseNote = null);

public interface ICropConversionRepository
{
    Task<CropConversionEligibility?> EligibilityAsync(int actor, int zoneId, CancellationToken ct);
    Task<int> CreateAsync(int actor, int zoneId, CropConversionInput input, CancellationToken ct);
    Task<CropConversionView[]> ListAsync(int actor, int? consultationId, CancellationToken ct, int? electronicRentalId = null);
    Task<CropConversionDetail> GetAsync(int actor, int id, CancellationToken ct);
    Task<CropConversionPrice> PreviewAsync(int actor, int id, CropConversionPreviewInput input, CancellationToken ct);
    Task<CropConversionPlanView> SavePlanAsync(int actor, int id, CropConversionPlanSave input, CancellationToken ct);
    Task SubmitPlanAsync(int actor, int id, int version, CancellationToken ct);
    Task ReviewPlanAsync(int actor, int id, CropConversionPlanDecision input, CancellationToken ct);
    Task<CropConversionPrice> PreviewReissueAsync(int actor, int id, CropConversionPlanDecision input, CancellationToken ct);
    Task ConfirmEstimateAsync(int actor, int id, CropConversionEstimateConsent input, CancellationToken ct);
    Task DeclineEstimateAsync(int actor, int id, CropConversionEstimateDecline input, CancellationToken ct);
    Task RequestReconsultationAsync(int actor, int id, CropConversionReconsultation input, CancellationToken ct);
    Task CancelAsync(int actor, int id, CropConversionCancellation input, CancellationToken ct);
    Task PublishResultAsync(int actor, int id, CropConversionResultInput input, CancellationToken ct);
    Task ConfirmResultAsync(int actor, int id, CropConversionEstimateConsent input, CancellationToken ct);
    Task<object[]> PaymentsAsync(int actor, int id, CancellationToken ct);
    Task<object> CheckoutAsync(int actor, int id, CancellationToken ct);
    Task ReconcileAsync(int actor, int id, long orderCode, CancellationToken ct);
    Task<byte[]> SettlementPdfAsync(int actor, int id, int version, CancellationToken ct);
    Task ResumeExecutionAsync(int actor, int id, CropConversionResumption input, CancellationToken ct);
}
