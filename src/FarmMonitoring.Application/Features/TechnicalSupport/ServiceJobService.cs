using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FluentValidation;

namespace FarmMonitoring.Application.Features.TechnicalSupport;

public sealed record ServiceJobAssignmentRequest(string Type, int? TechnicianId, DateTimeOffset? ScheduledAt, string Note, int ExpectedRevision = 0, DateTimeOffset? ScheduledEndAt = null, int? RentalDeviceAssignmentId = null, bool Reopen = false, DateTimeOffset? DepartureAt = null, DateTimeOffset? ReturnAt = null);
public sealed record ServiceJobStartRequest(int ExpectedRevision);
public sealed record ServiceJobSummary(int Id, int? IncidentId, int FarmId, string DeviceCode, string Type, int? TechnicianId, DateTimeOffset? ScheduledAt, string Status, int Revision, DateTimeOffset? ScheduledEndAt = null, DateTimeOffset? DepartureAt = null, DateTimeOffset? ReturnAt = null);
public sealed record ServiceHistoryResponse(int Id, string Action, int UserId, int? TechnicianId, DateTimeOffset? ScheduledAt, string Note, DateTimeOffset CreatedAt, DateTimeOffset? ScheduledEndAt = null, DateTimeOffset? DepartureAt = null, DateTimeOffset? ReturnAt = null);
public sealed record ServiceJobDetail(int Id, int? IncidentId, int FarmId, string DeviceCode, string Type, int? TechnicianId, DateTimeOffset? ScheduledAt, string Status, int Revision,
    string Description, string InstallationLocation, EvidenceImageData[] Images, ServiceHistoryResponse[] History, string CurrentDeviceCode, ServiceReplacementResponse[] Replacements, DateTimeOffset? ScheduledEndAt = null, DateTimeOffset? DepartureAt = null, DateTimeOffset? ReturnAt = null, ServiceAssignmentResponse[]? Assignments = null, ServiceAssignmentResponse? CurrentAssignment = null, int[]? RejectedTechnicianIds = null, ServicePlanSummary? LatestPlan = null, string[]? AssignmentActions = null);
public sealed record ServicePlanSummary(int Id, int Version, string Status, string HandlingType, decimal TotalVnd);
public sealed record ServiceAssignmentResponse(int Id, int Sequence, int TechnicianId, string Decision, bool IsCurrent, string Note, DateTimeOffset AssignedAt, DateTimeOffset? DecidedAt, DateTimeOffset ScheduledAt, DateTimeOffset ScheduledEndAt, DateTimeOffset? DepartureAt, DateTimeOffset? ReturnAt);
public sealed record ServiceAssignmentDecisionRequest(int ExpectedRevision, string Note);
public sealed class ServiceJobAssignmentValidator : AbstractValidator<ServiceJobAssignmentRequest>
{
    public ServiceJobAssignmentValidator(TimeProvider clock)
    {
        RuleFor(x => x.Type).Must(x => x is "MAINTENANCE" or "REPAIR");
        RuleFor(x => x.TechnicianId).GreaterThan(0).When(x => x.TechnicianId.HasValue);
        RuleFor(x => x).Must(x => x.TechnicianId.HasValue == x.ScheduledAt.HasValue).WithMessage("Technician and arrival must be supplied together.");
        RuleFor(x => x).Must(x => !x.ScheduledEndAt.HasValue || x.ScheduledEndAt > x.ScheduledAt && x.ScheduledAt.HasValue).WithMessage("End must follow start.");
        RuleFor(x => x.ScheduledAt).Must(x => x > clock.GetUtcNow()).When(x => x.ScheduledAt.HasValue).WithMessage("Choose a future appointment.");
        RuleFor(x => x).Must(x => (!x.DepartureAt.HasValue || x.ScheduledAt.HasValue && x.DepartureAt <= x.ScheduledAt) && (!x.ReturnAt.HasValue || x.ScheduledAt.HasValue && x.ReturnAt >= (x.ScheduledEndAt ?? x.ScheduledAt.Value.AddHours(2)))).WithMessage("Departure, arrival, completion and return must be ordered.");
        RuleFor(x => x.Note).NotEmpty().MaximumLength(2000);
        RuleFor(x => x.ExpectedRevision).InclusiveBetween(0, int.MaxValue - 1);
    }
}
public sealed class ServiceJobService(IServiceJobRepository repository, ICurrentUser current, TimeProvider clock,
    IValidator<PageQuery> pages, IValidator<ServiceJobAssignmentRequest> assignments)
{
    private int Actor => current.UserId ?? throw new AuthException("Authentication required.");
    public async Task<PagedResult<ServiceJobSummary>> ListAsync(PageQuery query, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(query, ct);
        return await repository.ListAsync(Actor, query, ct);
    }
    public async Task<object> RespondAsync(int id, int assignmentId, bool accept, ServiceAssignmentDecisionRequest request, CancellationToken ct)
    {
        if (request.ExpectedRevision is <= 0 or int.MaxValue || string.IsNullOrWhiteSpace(request.Note) || request.Note.Length > 2000) throw new ValidationException("Revision and decision note required.");
        await repository.RespondAsync(id, assignmentId, Actor, accept, request, clock.GetUtcNow(), ct);
        return new { jobId = id, accepted = accept };
    }
    public async Task<PagedResult<ServiceHistoryResponse>> HistoryAsync(int id, PageQuery query, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(query, ct);
        return await repository.HistoryAsync(id, Actor, query, ct);
    }
    public Task<ServiceJobDetail> GetAsync(int id, CancellationToken ct) => repository.GetAsync(id, Actor, ct);
    public async Task<ServiceJobDetail> AssignAsync(int id, bool create, ServiceJobAssignmentRequest request, CancellationToken ct)
    {
        await assignments.ValidateAndThrowAsync(request, ct);
        var jobId = await repository.AssignAsync(id, create, Actor, request, clock.GetUtcNow(), ct);
        return await GetAsync(jobId, ct);
    }
    public async Task<ServiceJobDetail> StartAsync(int id, ServiceJobStartRequest request, CancellationToken ct)
    {
        if (request.ExpectedRevision <= 0 || request.ExpectedRevision == int.MaxValue) throw new ValidationException("A valid expectedRevision is required.");
        await repository.StartAsync(id, Actor, request.ExpectedRevision, clock.GetUtcNow(), ct);
        return await GetAsync(id, ct);
    }
}
