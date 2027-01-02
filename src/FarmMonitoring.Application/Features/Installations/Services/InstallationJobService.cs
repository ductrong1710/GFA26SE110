using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Interfaces;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Installations;

public sealed record InstallationTripRequest(string OfficeCode, DateTimeOffset AppointmentAt, int? PreparationMinutes, int? InstallationMinutes);
public sealed record InstallationRoutePreview(SiteVisitCoordinates Destination, SiteVisitRoute? Route = null);
public sealed record InstallationTripPlan(string OfficeCode, string OfficeName, int PreparationMinutes, int InstallationMinutes,
    int OutboundSeconds, int ReturnSeconds, DateTimeOffset EarliestDepartureAt, DateTimeOffset LatestDepartureAt,
    DateTimeOffset AppointmentAt, DateTimeOffset ExpectedCompletionAt, DateTimeOffset ExpectedReturnAt,
    decimal? OutboundMeters = null, decimal? ReturnMeters = null, decimal[][]? OutboundGeometry = null, decimal[][]? ReturnGeometry = null);
public sealed record JobAssignmentRequest(int TechnicianId, DateTimeOffset ScheduledAt, string Note, int ExpectedRevision = 0,
    DateTimeOffset? ScheduledEndAt = null, InstallationTripRequest? Trip = null, bool CustomerAgreedToNewTime = false,
    int? ReplacementPreparationMinutes = null);
public sealed record JobStartRequest(int ExpectedRevision);
public sealed record JobResponseRequest(int ExpectedRevision, bool? Accept, string? Reason);
public sealed record JobSurveyDevice(string? Name, string? Sku, int Quantity, string? Location, string? TechnicalSpecifications);
public sealed record JobDeviceLine(int Id, int? SurveyZoneId, string DeviceType, int Quantity, string InstallationLocation, string? ProductName,
    string EquipmentScope = "ZONE");
public sealed record JobSurveyZone(int SurveyZoneId, string Name, string? Crop, decimal? DeclaredAreaHa,
    BoundaryPolygon? Boundary, string? Terrain, string? Description, string? Power, string? PowerNotes,
    string[]? Monitoring, string? OtherMonitoring, string? Problem, string? Notes, IReadOnlyList<JobSurveyDevice> Devices);
public sealed record JobSurvey(string CustomerName, string Phone, string FarmName, string Address,
    BoundaryPolygon? Boundary, string? Description, string? MonitoringNeeds, string? Notes,
    IReadOnlyList<JobSurveyZone> Zones, EvidenceImageData[]? Images, string? Email = null);
public sealed record TechnicianOption(int Id, string FullName);
public sealed class InstallationJobListQuery : PageQuery
{
    public string? Status { get; init; }
    public string? StatusGroup { get; init; }
}
public sealed record JobSummary(int Id, int InstallationRequestId, int FarmId, int TechnicianId, DateTimeOffset ScheduledAt, string Status, int Revision,
    DateTimeOffset? AcceptanceDeadlineAt = null, string? CustomerName = null, string? FarmName = null, int? ZoneExpansionId = null)
{ public Mf01ScheduleView? Schedule { get; init; } public string? SupplementStatus { get; init; } }
public sealed record JobHistoryResponse(int Id, string Action, int UserId, int TechnicianId, DateTimeOffset ScheduledAt, string Note, DateTimeOffset CreatedAt);
public sealed record CustomerInstallationVisit(int Number, DateTimeOffset AppointmentAt, bool Completed);
public sealed record JobDetail(int Id, int InstallationRequestId, int FarmId, int TechnicianId, DateTimeOffset ScheduledAt, string Status, int Revision,
    string FarmName, string FarmLocation, IReadOnlyList<JobDeviceLine> Lines, IReadOnlyList<JobHistoryResponse> History,
    DateTimeOffset ScheduledEndAt, DateTimeOffset? AcceptanceDeadlineAt, DateTimeOffset? RequestedInstallationAt, JobSurvey? Survey,
    InstallationTripPlan? Trip = null, string? TechnicianName = null, bool HasCustomerAcceptance = false,
    InstallationProgress? Progress = null, CustomerInstallationVisit[]? Visits = null,
    bool SupplementPending = false, long SupplementScheduleEventId = 0)
{
    public Mf01ScheduleView? Schedule { get; init; }
    public string? SupplementStatus { get; init; }
}
public sealed record SurveyVerificationRow(int Id, int ConsultationId, string CustomerName, string FarmName, DateTimeOffset? SubmittedAt);
public sealed record SurveyComparison(string FarmName, SurveyVerificationView? SurveyVerification);
public sealed record InstallationProgress(string Stage, string Responsible, string Instruction,
    string? Acceptance, bool? ContractConfirmed, bool? PaymentVerified, bool? Activated, int OutstandingReturns);
public sealed record InstallationTaskRow(int Id, int? JobId, string Farm, string? Technician, string Action, int? ReportId);
public sealed class JobAssignmentValidator : AbstractValidator<JobAssignmentRequest>
{
    public JobAssignmentValidator(TimeProvider clock)
    {
        RuleFor(x => x.TechnicianId).GreaterThan(0);
        RuleFor(x => x).Must(x => !x.ScheduledEndAt.HasValue || x.ScheduledEndAt > x.ScheduledAt && x.ScheduledEndAt <= x.ScheduledAt.AddHours(24)).WithMessage("Thời điểm kết thúc phải sau thời điểm bắt đầu và cách tối đa 24 giờ.");
        RuleFor(x => x.ScheduledAt).Must(x => x > clock.GetUtcNow()).WithMessage("Lịch hẹn phải ở tương lai.");
        RuleFor(x => x.Note).NotEmpty().MaximumLength(2000);
        RuleFor(x => x.ExpectedRevision).InclusiveBetween(0, int.MaxValue - 1);
    }
}
public sealed class InstallationJobService(IInstallationJobRepository repository, ICurrentUser current,
    IValidator<JobAssignmentRequest> validator, IValidator<PageQuery> pages, TimeProvider clock)
{
    private int Actor => current.UserId ?? throw new AuthException("Vui lòng đăng nhập.");
    public async Task<PagedResult<SurveyVerificationRow>> VerificationsAsync(PageQuery query, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(query, ct);
        return await repository.VerificationsAsync(Actor, query, ct);
    }

    public Task<SurveyComparison> VerificationAsync(int id, CancellationToken ct) => repository.VerificationAsync(Actor, id, ct);

    public async Task<PagedResult<JobSummary>> ListAsync(InstallationJobListQuery query, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(query, ct);
        if (!string.IsNullOrEmpty(query.Status) && !Enum.GetNames<FarmMonitoring.Domain.Entities.InstallationJobStatus>().Contains(query.Status))
            throw new ValidationException("Trạng thái nhiệm vụ không hợp lệ.");
        if (!string.IsNullOrEmpty(query.StatusGroup) && InstallationListGroups.JobStatuses(query.StatusGroup) is null)
            throw new ValidationException("Nhóm trạng thái công việc không hợp lệ.");
        return await repository.ListAsync(Actor, query, ct);
    }
    public async Task<PagedResult<InstallationTaskRow>> TasksAsync(PageQuery query, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(query, ct);
        return await repository.TasksAsync(Actor, query, ct);
    }
    public async Task<PagedResult<TechnicianOption>> TechniciansAsync(PageQuery query, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(query, ct);
        return await repository.TechniciansAsync(Actor, query, ct);
    }
    public Task<JobDetail> GetAsync(int id, CancellationToken ct) => repository.GetAsync(id, Actor, ct);
    public Task<InstallationTripPlan> PreviewTripAsync(int requestId, InstallationTripRequest request, CancellationToken ct) =>
        repository.PreviewTripAsync(requestId, Actor, request, ct);

    public Task<InstallationRoutePreview> PreviewRouteAsync(int requestId, string? officeCode, CancellationToken ct) =>
        repository.PreviewRouteAsync(requestId, Actor, officeCode, ct);
    public async Task<JobDetail> AssignAsync(int id, bool create, JobAssignmentRequest request, CancellationToken ct)
    {
        await validator.ValidateAndThrowAsync(request, ct);
        var jobId = await repository.AssignAsync(id, create, Actor, request, clock.GetUtcNow(), ct);
        return await GetAsync(jobId, ct);
    }
    public async Task<JobDetail> StartAsync(int id, JobStartRequest request, CancellationToken ct)
    {
        JobValidation.RequireRevision(request.ExpectedRevision);
        await repository.StartAsync(id, Actor, request.ExpectedRevision, clock.GetUtcNow(), ct);
        return await GetAsync(id, ct);
    }
    public Task RespondAsync(int id, JobResponseRequest request, CancellationToken ct)
    {
        if (request.ExpectedRevision <= 0 || request.Accept is null ||
            (request.Accept == false && (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 1000)))
            throw new ValidationException("Cần phản hồi hợp lệ và lý do từ chối tối đa 1.000 ký tự.");
        return repository.RespondAsync(id, Actor, request, clock.GetUtcNow(), ct);
    }
}
