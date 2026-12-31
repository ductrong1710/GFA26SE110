using FarmMonitoring.Application.Common;
using FluentValidation;
using System.Text.RegularExpressions;

namespace FarmMonitoring.Application.Features.Consultations;

public sealed record SubmitConsultationRequest(string CustomerName, string Phone, string? Email,
    string FarmLocation, decimal? FarmArea, string ServiceNeed, string Content, string? CropType, string? PreferredChannel);
public sealed record SubmitNewGardenConsultationRequest(string FarmLocation, decimal? FarmArea,
    string ServiceNeed, string Content, string? CropType, string? PreferredChannel, string? Phone);
public sealed record OwnerConsultationContact(string FullName, string Email, string? Phone);
public sealed record OwnerConsultation(int Id, string FarmLocation, decimal? FarmArea, string? CropType,
    string ServiceNeed, string Content, string? PreferredChannel, string Status, DateTimeOffset CreatedAt);
public sealed record AssignConsultationRequest(int EngineerId, int? ExpectedEngineerId = null, int? ExpectedAssignmentId = null, string? ReplacementReason = null,
    int? ExpectedScheduleRevision = null, long? ExpectedEventId = null, int? ReplacementPreparationMinutes = null);
public sealed record RespondToConsultationAssignment(int AssignmentId, bool Accept, string? Reason);
public sealed record ConsultationAssignmentAttempt(int Id, string Status, DateTimeOffset AssignedAt,
    DateTimeOffset ResponseDeadline, DateTimeOffset? RespondedAt, string? Reason, string? EngineerName)
{
    public static readonly TimeSpan ResponseWindow = TimeSpan.FromHours(5);
}
public sealed record ConsultationAssignmentCandidate(int Id, string FullName, int OpenCount, int Capacity, string? BlockedReason, string? RejectionReason, IReadOnlyList<string> BlockedReasons, string Availability, bool OriginalSurveyEngineer = false)
{
    public bool CanAssign => BlockedReason is null;
}
public sealed record ConsultationReturnRequest(string? Reason, bool CancelConsultation = false);
public sealed record ConsultationReturnDecision(int RequestId, bool Approve);
public sealed record FollowUpRequest(string Notes, string ContactResult, string NextAction);
public sealed record CustomerFarmRequest(int OwnerId, int FarmId);
public sealed class ConsultationQuery : PageQuery
{
    public string? Payment { get; init; }
    public bool Inbox { get; init; }
    public bool PendingAcceptance { get; init; }
    public bool PendingOnlineReview { get; init; }
}
public sealed record ConsultationReceipt(int Id, string Status);
public sealed record ConsultationSummary(int Id, string ServiceNeed, string Status, DateTimeOffset CreatedAt,
    string? CustomerName = null, string? FarmLocation = null, string? EngineerName = null,
    string? Channel = null, string? OnlineReportStatus = null, DateTimeOffset? OnlineReportSubmittedAt = null,
    string? SiteVisitPaymentStatus = null, string? RentalPaymentStatus = null, string? RentalAdjustmentStatus = null,
    string? OnlineReportSubmittedByName = null, int? OwnerId = null)
{
    public Mf01ScheduleView? Schedule { get; init; }
    public DateTimeOffset? SiteVisitAppointmentAt { get; init; }
    public string? SiteVisitWorkStatus { get; init; }
    public string DisplayStatus => Status switch
    {
        "CANCELLED" or "COMPLETED" => Status,
        _ when Schedule?.ScheduleCondition is { } condition => condition,
        "NEW" or "PENDING_ACCEPTANCE" or "NEEDS_REASSIGNMENT" => Status,
        _ when RentalAdjustmentStatus != null => "IN_PROGRESS",
        _ when SiteVisitWorkStatus is not (null or "COMPLETED") => SiteVisitWorkStatus,
        _ when OnlineReportStatus is "Approved" or "Pending" or "Returned" => OnlineReportStatus,
        _ when SiteVisitWorkStatus == "COMPLETED" => "SURVEY_COMPLETED",
        _ when Schedule?.ScheduledAt != null || SiteVisitAppointmentAt != null => "SCHEDULED",
        _ => Status
    };
}
public sealed record ConsultationHistoryResponse(int Id, int? UserId, string Action, string Status,
    string? Notes, string? ContactResult, string? NextAction, DateTimeOffset CreatedAt,
    string? ActorName = null, string? PreviousEngineerName = null, string? AssignedEngineerName = null,
    string? LinkedOwnerName = null);
public sealed record ConsultationResponse(int Id, string CustomerName, string Phone, string? Email,
    string FarmLocation, decimal? FarmArea, string ServiceNeed, string Content, string Status,
    int? EngineerId, DateTimeOffset CreatedAt, IReadOnlyList<ConsultationHistoryResponse> History, int? OwnerId, int? FarmId, string? Channel, string? CropType, string? PreferredChannel,
    string? EngineerName = null, ConsultationAssignmentAttempt? Assignment = null, bool CanReplacePendingAssignment = false,
    RentalAdjustmentView? RentalAdjustment = null, bool CanAssignNormally = false, bool EngineerTaskCompleted = false,
    bool CanRequestReturn = false, bool CanRequestCancellation = false, bool CanApproveAssignmentRequest = false,
    int? ZoneExpansionId = null, int? CropConversionId = null)
{ public Mf01ScheduleView? Schedule { get; init; } }

public sealed class SubmitConsultationValidator : AbstractValidator<SubmitConsultationRequest>
{
    private const int MaximumPhoneLength = 30;

    internal static bool IsValidPhone(string? phone) =>
        phone is { Length: > 0 and <= MaximumPhoneLength } &&
        Regex.IsMatch(phone, @"^\+?[0-9 ()-]{7,30}$") &&
        phone.Count(char.IsAsciiDigit) is >= 7 and <= 15;

    public SubmitConsultationValidator()
    {
        RuleFor(x => x.CustomerName).NotEmpty().WithMessage("Vui lòng nhập tên khách hàng.").MaximumLength(150);
        RuleFor(x => x.Phone).Cascade(CascadeMode.Stop).NotEmpty().WithMessage("Vui lòng nhập số điện thoại.").MaximumLength(MaximumPhoneLength)
            .Must(IsValidPhone)
            .WithMessage("Số điện thoại không đúng định dạng.");
        RuleFor(x => x.Email).Cascade(CascadeMode.Stop).NotEmpty().WithMessage("Vui lòng nhập email.")
            .MaximumLength(255).EmailAddress().WithMessage("Email không đúng định dạng.");
        RuleFor(x => x.FarmLocation).NotEmpty().WithMessage("Vui lòng nhập vị trí nông trại.").MaximumLength(500);
        RuleFor(x => x.FarmArea).Cascade(CascadeMode.Stop).NotNull().GreaterThan(0).LessThanOrEqualTo(100000000);
        RuleFor(x => x.ServiceNeed).NotEmpty().WithMessage("Vui lòng nhập nhu cầu dịch vụ.").MaximumLength(500);
        RuleFor(x => x.Content).NotEmpty().WithMessage("Vui lòng nhập nội dung.").MaximumLength(4000);
        RuleFor(x => x.PreferredChannel).Must(value => value is "ONLINE" or "ON_SITE")
            .WithMessage("Vui lòng chọn hình thức tư vấn mong muốn.");
        RuleFor(x => x.CropType).NotEmpty().WithMessage("Vui lòng nhập loại cây trồng.").MaximumLength(500);
    }
}

public sealed class FollowUpValidator : AbstractValidator<FollowUpRequest>
{
    public FollowUpValidator()
    {
        RuleFor(x => x.Notes).NotEmpty().MaximumLength(4000);
        RuleFor(x => x.ContactResult).NotEmpty().MaximumLength(1000);
        RuleFor(x => x.NextAction).NotEmpty().MaximumLength(1000);
    }
}
