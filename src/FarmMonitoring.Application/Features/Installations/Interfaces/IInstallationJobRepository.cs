using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;

namespace FarmMonitoring.Application.Interfaces;

public interface IInstallationJobRepository
{
    Task<PagedResult<SurveyVerificationRow>> VerificationsAsync(int actor, PageQuery query, CancellationToken ct);
    Task<SurveyComparison> VerificationAsync(int actor, int id, CancellationToken ct);
    Task<PagedResult<InstallationTaskRow>> TasksAsync(int actorId, PageQuery query, CancellationToken ct);
    Task<PagedResult<JobSummary>> ListAsync(int actorId, InstallationJobListQuery query, CancellationToken ct);
    Task<PagedResult<TechnicianOption>> TechniciansAsync(int actorId, PageQuery query, CancellationToken ct);
    Task<JobDetail> GetAsync(int id, int actorId, CancellationToken ct);
    Task<InstallationTripPlan> PreviewTripAsync(int requestId, int actorId, InstallationTripRequest request, CancellationToken ct);
    Task<InstallationTripPlan> PreviewTripForFieldWorkAsync(int requestId, InstallationTripRequest request,
        DateTimeOffset now, CancellationToken ct);
    Task<InstallationRoutePreview> PreviewRouteAsync(int requestId, int actorId, string? officeCode, CancellationToken ct);
    Task<int> AssignAsync(int id, bool create, int actorId, JobAssignmentRequest request, DateTimeOffset now, CancellationToken ct);
    Task<Mf01SchedulePlan?> ChangeTimeAsync(int id, int actor, Mf01ScheduleChange change, bool preview, CancellationToken ct);
    Task StartAsync(int id, int actorId, int expectedRevision, DateTimeOffset now, CancellationToken ct);
    Task RespondAsync(int id, int actorId, JobResponseRequest request, DateTimeOffset now, CancellationToken ct);
    Task ExpireAssignmentsAsync(DateTimeOffset now, CancellationToken ct);
}
