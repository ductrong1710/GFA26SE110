using FluentValidation;
using FarmMonitoring.Application.Common;

namespace FarmMonitoring.Application.Features.Consultations;

public sealed record ProposalLineRequest(int SurveyZoneId, string DeviceType, int Quantity, string InstallationLocation = "", int? PublicContentId = null);
public sealed record ProposalRequest(int ExpectedRevision, int SurveyId, int RentalMonths, DateTimeOffset RequestedInstallationAt,
    string? Notes, ProposalLineRequest[] Lines);
public sealed record ProposalConfirmationRequest(string Note);
public sealed record ProposalSummary(int Id, int Revision, int SurveyId, string Status, DateTimeOffset CreatedAt);
public sealed record ProposalLineResponse(int Id, int? SurveyZoneId, string DeviceType, int Quantity, string InstallationLocation = "", int? PublicContentId = null,
    int? PriceRevision = null, decimal? MonthlyRentVnd = null, string? ProductName = null, string EquipmentScope = "ZONE");
public sealed record ApprovedRentalDevice(OnlineReportDeviceRecommendation Snapshot, decimal TermTotalVnd);
public sealed record ApprovedRentalFarm(int RentalMonths, decimal MonthlyRentalVnd, decimal RentalTotalVnd,
    IReadOnlyList<ApprovedRentalDevice> Devices);
public sealed record ApprovedRentalZone(Guid SourceZoneKey, int SurveyZoneId, string Name, int? RentalMonths,
    decimal MonthlyRentalVnd, decimal RentalTotalVnd, ZoneCropFlexSnapshot? CropFlex, IReadOnlyList<ApprovedRentalDevice> Devices)
{
    public long CropFlexFeeVnd => CropFlex?.EnrollmentFeeVnd ?? 0;
    public decimal TotalVnd => RentalTotalVnd + CropFlexFeeVnd;
}

public sealed record RentalDepositOverview(string? HoldStatus, string PaymentStatus, int? RateBps,
    long? RentalVnd, long? CropFlexFeeVnd, long? DepositVnd, long? InitialPaymentVnd, long? RemainingVnd);

public sealed record RentalHoldItem(int InventoryDeviceTypeId, string? Sku, int Quantity);
public sealed record RentalHoldDetail(int Id, string Status, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt,
    DateTimeOffset? ConfirmedAt, DateTimeOffset? ReleasedAt, string? ReleaseReason, IReadOnlyList<RentalHoldItem> Lines);
public sealed record RentalPaymentHistory(int? HoldId, long OrderCode, long AmountVnd, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? PaidAt, DateTimeOffset? VerifiedAt);
public sealed record RequestRentalAdjustment(string? Reason, bool CustomerConfirmed);
public sealed record RentalAdjustmentView(int Id, int SourceProposalId, int SourceReportId, string Reason, string AdminName,
    DateTimeOffset RequestedAt, DateTimeOffset UpdatedAt, string Status, int? DraftReportId = null,
    int? OriginalEngineerId = null, string? OriginalEngineerName = null);

public sealed record RentalPaymentDetails(RentalDepositOverview? DepositOverview, int? CurrentHoldId,
    PayOsCheckout? CurrentCheckout, IReadOnlyList<RentalHoldDetail> Holds, IReadOnlyList<RentalPaymentHistory> Transactions,
    FarmMonitoring.Application.Interfaces.RentalEmailOverview? Email = null, RentalAdjustmentView? Adjustment = null, bool CanRequestAdjustment = false, bool BlockedByPriorPayment = false,
    bool ManualCheckoutOnly = false);

public sealed record ProposalResponse(int Id, int ConsultationId, int SurveyId, int Revision, int? RentalMonths,
    DateTimeOffset? RequestedInstallationAt, string? Notes, string Status, int CreatedByUserId, DateTimeOffset CreatedAt,
    int? PlanConfirmedByUserId, DateTimeOffset? PlanConfirmedAt, string? PlanConfirmationNote,
    int? DepositConfirmedByUserId, DateTimeOffset? DepositConfirmedAt, string? DepositConfirmationNote, IReadOnlyList<ProposalLineResponse> Lines,
    IReadOnlyList<EvidenceImageData> DepositBills, DateTimeOffset? DossierSubmittedAt, string? DossierReviewNote, string? DossierCustomerName, string? DossierCustomerEmail,
    int? SourceReportId = null, int? SourceReportRevision = null, IReadOnlyList<ApprovedRentalZone>? Zones = null, RentalDepositOverview? DepositOverview = null,
    ApprovedRentalFarm? FarmEquipment = null)
{
    public decimal? RentalTotalVnd => Zones?.Sum(zone => zone.RentalTotalVnd) + (FarmEquipment?.RentalTotalVnd ?? 0);
    public decimal? CropFlexFeeVnd => Zones?.Sum(zone => (decimal)zone.CropFlexFeeVnd);
    public decimal? TotalVnd => Zones?.Sum(zone => zone.TotalVnd) + (FarmEquipment?.RentalTotalVnd ?? 0);
}
public sealed record InstallationRequestResponse(int Id, int ProposalId, int FarmId, int OwnerId, string Status, DateTimeOffset SubmittedAt);

public sealed class ProposalValidator : AbstractValidator<ProposalRequest>
{
    public ProposalValidator(TimeProvider clock)
    {
        RuleFor(x => x.ExpectedRevision).InclusiveBetween(0, int.MaxValue - 1);
        RuleFor(x => x.SurveyId).GreaterThan(0);
        RuleFor(x => x.RentalMonths).InclusiveBetween(1, 120);
        RuleFor(x => x.RequestedInstallationAt).Must(x => x > clock.GetUtcNow()).WithMessage("Thời điểm lắp đặt mong muốn phải ở tương lai.");
        RuleFor(x => x.Notes).MaximumLength(4000);
        RuleFor(x => x.Lines).NotNull().Must(x => x is { Length: > 0 and <= 100 }).WithMessage("Nhập từ 1 đến 100 dòng đề xuất.");
        RuleFor(x => x.Lines).Must(x => x is null || x.Sum(l => (long)(l?.Quantity ?? 0)) <= 1000).WithMessage("Mỗi đề xuất có tối đa 1.000 thiết bị.");
        RuleForEach(x => x.Lines).NotNull().SetValidator(new ProposalLineValidator());
    }
}
public sealed class ProposalLineValidator : AbstractValidator<ProposalLineRequest>
{
    public ProposalLineValidator()
    {
        RuleFor(x => x.SurveyZoneId).GreaterThan(0);
        RuleFor(x => x.DeviceType).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Quantity).InclusiveBetween(1, 1000);
        RuleFor(x => x.InstallationLocation).MaximumLength(1000);
    }
}
public sealed class ProposalConfirmationValidator : AbstractValidator<ProposalConfirmationRequest>
{
    public ProposalConfirmationValidator() => RuleFor(x => x.Note).NotEmpty().MaximumLength(2000);
}
