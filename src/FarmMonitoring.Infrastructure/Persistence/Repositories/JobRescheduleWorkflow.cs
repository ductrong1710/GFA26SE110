using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed partial class OperationsRepository
{
    private sealed record Visit(int TechnicianId, int Revision, DateTimeOffset At, DateTimeOffset End, DateTimeOffset? Departure, DateTimeOffset? Return);
    private async Task<Visit> VisitAsync(int actor, string resource, int id, CancellationToken ct)
    {
        var roles = await Roles(actor, ct);
        if (resource == "service-jobs")
        {
            var job = await Job(actor, id, false, ct);
            if (job.Status is not (ServiceJobStatus.ASSIGNED or ServiceJobStatus.ACCEPTED or ServiceJobStatus.IN_PROGRESS or ServiceJobStatus.REWORK) || job.TechnicianId is null || job.ScheduledAt is null || job.ScheduledEndAt is null) throw new ConflictException("Job does not have an open visit.");
            return new(job.TechnicianId.Value, job.Revision, job.ScheduledAt.Value, job.ScheduledEndAt.Value, job.DepartureAt, job.ReturnAt);
        }
        if (resource != "installation-jobs") throw new ValidationException("Invalid job resource.");
        var install = await db.InstallationJobs.AsNoTracking().Include(x => x.InstallationRequest).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Installation job not found.");
        var owner = roles.Contains(RoleNames.FarmOwner) && install.InstallationRequest.OwnerId == actor && await FarmAccessQuery.AssignedFarmIds(db, actor).ContainsAsync(install.InstallationRequest.FarmId, ct);
        if (!owner && !roles.Contains(RoleNames.FarmAdministrator) && !(roles.Contains(RoleNames.Technician) && install.TechnicianId == actor)) throw new AccessDeniedException("Job access denied.");
        if (install.Status is not (InstallationJobStatus.ASSIGNED or InstallationJobStatus.IN_PROGRESS or InstallationJobStatus.REWORK)) throw new ConflictException("Installation has no open visit.");
        return new(install.TechnicianId, install.Revision, install.ScheduledAt, install.ScheduledEndAt, install.DepartureAt, install.ReturnAt);
    }
    public async Task<object> ReschedulesAsync(int actor, string resource, int id, CancellationToken ct)
    {
        // Authorize read independently of the current job state so terminal history stays readable.
        if (resource == "service-jobs") await new ServiceJobRepository(db).GetAsync(id, actor, ct);
        else if (resource == "installation-jobs") await new InstallationJobRepository(db).GetAsync(id, actor, ct);
        else throw new ValidationException("Invalid job resource.");
        return await db.JobRescheduleRequests.AsNoTracking().Where(x => resource == "service-jobs" ? x.ServiceJobId == id : x.InstallationJobId == id).OrderByDescending(x => x.Id)
            .Select(x => new { x.Id, x.TechnicianId, x.Revision, x.OriginalJobRevision, Status = x.Status.ToString(), x.Reason, x.EvidenceJson, x.EarliestAt, x.OldScheduledAt, x.OldScheduledEndAt, x.OldDepartureAt, x.OldReturnAt,
                x.ScheduledAt, x.ScheduledEndAt, x.DepartureAt, x.ReturnAt, x.ReviewNote, x.ReviewedById, x.CreatedAt, x.ReviewedAt }).ToArrayAsync(ct);
    }
    public async Task<object> RequestRescheduleAsync(int actor, string resource, int id, JobRescheduleRequestDto request, CancellationToken ct)
    {
        Note(request.Reason); PaperEvidence.Required(request.Evidence, "missing/damaged equipment evidence");
        if (request.EarliestAt <= clock.GetUtcNow() || request.EarliestAt > clock.GetUtcNow().AddYears(1)) throw new ValidationException("Choose an earliest visit within the next year.");
        await using var tx = await WorkflowTransaction.BeginAsync(db, ct); await FlightReservation.LockAsync(db, ct);
        var visit = await VisitAsync(actor, resource, id, ct);
        if (!(await Roles(actor, ct)).Contains(RoleNames.Technician) || visit.TechnicianId != actor) throw new AccessDeniedException("Assigned technician required.");
        if (visit.Revision != request.ExpectedRevision || visit.Revision == int.MaxValue) throw new ConflictException("Job changed or revision limit reached.");
        if (await db.JobRescheduleRequests.AnyAsync(x => (resource == "service-jobs" ? x.ServiceJobId == id : x.InstallationJobId == id) && x.Status == JobRescheduleStatus.PENDING, ct)) throw new ConflictException("A return visit is already pending.");
        if (resource == "service-jobs" && await db.ServicePlans.AnyAsync(x => x.JobId == id && x.Status == ServicePlanStatus.EXECUTED, ct)) throw new ConflictException("Complete the report for executed work before scheduling additional work.");
        db.JobRescheduleRequests.Add(new() { ServiceJobId = resource == "service-jobs" ? id : null, InstallationJobId = resource == "installation-jobs" ? id : null,
            TechnicianId = actor, OriginalJobRevision = visit.Revision, Reason = request.Reason.Trim(), EvidenceJson = JsonSerializer.Serialize(request.Evidence, Json), EarliestAt = request.EarliestAt.ToUniversalTime(),
            OldScheduledAt = visit.At, OldScheduledEndAt = visit.End, OldDepartureAt = visit.Departure, OldReturnAt = visit.Return, CreatedAt = clock.GetUtcNow() });
        await VisitHistory(resource, id, actor, "RESCHEDULE_REQUESTED", request.Reason, ct);
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Return visit requested", $"{resource} #{id}: {request.Reason}", clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return await ReschedulesAsync(actor, resource, id, ct);
    }
    private async Task VisitHistory(string resource, int id, int actor, string action, string note, CancellationToken ct)
    {
        if (resource == "service-jobs")
        {
            var job = await db.ServiceJobs.SingleAsync(x => x.Id == id, ct); job.Revision++;
            History(job, actor, Enum.Parse<ServiceJobAction>(action), note, clock.GetUtcNow()); await NotifyOwner(job, note, ct);
        }
        else
        {
            var job = await db.InstallationJobs.Include(x => x.InstallationRequest).SingleAsync(x => x.Id == id, ct); job.Revision++;
            job.History.Add(new() { UserId = actor, TechnicianId = job.TechnicianId, Action = Enum.Parse<InstallationJobAction>(action), Note = note.Trim(), CreatedAt = clock.GetUtcNow(),
                ScheduledAt = job.ScheduledAt, ScheduledEndAt = job.ScheduledEndAt, DepartureAt = job.DepartureAt, ReturnAt = job.ReturnAt });
            if (await FarmAccessQuery.AssignedFarmIds(db, job.InstallationRequest.OwnerId).ContainsAsync(job.InstallationRequest.FarmId, ct))
                await WorkflowNotifications.AddForUserAsync(db, job.InstallationRequest.OwnerId, "Installation visit update", note, clock.GetUtcNow(), ct);
        }
    }
    public async Task<object> SuggestRescheduleAsync(int actor, string resource, int id, int requestId, CancellationToken ct)
    {
        await Admin(actor, ct); var visit = await VisitAsync(actor, resource, id, ct);
        var row = await db.JobRescheduleRequests.AsNoTracking().SingleOrDefaultAsync(x => x.Id == requestId && (resource == "service-jobs" ? x.ServiceJobId == id : x.InstallationJobId == id), ct) ?? throw new NotFoundException("Request not found.");
        if (row.Status != JobRescheduleStatus.PENDING) throw new ConflictException("Request already reviewed.");
        EnsureVisitUnchanged(visit, row);
        var slots = new List<object>();
        if (!await VisitTechnicianEligible(resource, id, visit.TechnicianId, ct))
            return new { slots, message = "Assigned technician is no longer eligible. Reject this request and reassign the job." };
        var start = row.EarliestAt > clock.GetUtcNow() ? row.EarliestAt : clock.GetUtcNow().AddMinutes(30);
        var step = TimeSpan.FromMinutes(30).Ticks;
        start = new DateTimeOffset(((start.UtcTicks + step - 1) / step) * step, TimeSpan.Zero);
        var duration = row.OldScheduledEndAt - row.OldScheduledAt; var outbound = row.OldScheduledAt - (row.OldDepartureAt ?? row.OldScheduledAt); var inbound = (row.OldReturnAt ?? row.OldScheduledEndAt) - row.OldScheduledEndAt;
        ServiceSchedulingInterval.Create(start, start + duration, start - outbound, start + duration + inbound);
        for (var at = start; at < start.AddDays(30) && slots.Count < 3; at = at.AddMinutes(30))
            if (!await TechnicianCalendar.BusyAsync(db, row.TechnicianId, at - outbound, at + duration + inbound, resource == "installation-jobs" ? id : null, resource == "service-jobs" ? id : null, ct))
                slots.Add(new { scheduledAt = at, scheduledEndAt = at + duration, departureAt = row.OldDepartureAt.HasValue ? at - outbound : (DateTimeOffset?)null, returnAt = row.OldReturnAt.HasValue ? at + duration + inbound : (DateTimeOffset?)null });
        return new { slots, message = slots.Count == 0 ? "No free slot within 30 days." : "Suggestions are not reservations." };
    }
    private static void EnsureVisitUnchanged(Visit visit, JobRescheduleRequest row)
    {
        if (visit.TechnicianId != row.TechnicianId || visit.At != row.OldScheduledAt || visit.End != row.OldScheduledEndAt ||
            visit.Departure != row.OldDepartureAt || visit.Return != row.OldReturnAt)
            throw new ConflictException("Visit changed since this request. Reject it and request a new visit.");
    }
    private async Task<bool> VisitTechnicianEligible(string resource, int id, int technician, CancellationToken ct) =>
        (await Roles(technician, ct)).Contains(RoleNames.Technician) &&
        (resource != "service-jobs" || !await db.ServiceJobAssignments.AnyAsync(x => x.JobId == id && x.TechnicianId == technician && x.Decision == ServiceAssignmentDecision.REJECTED, ct));
    public async Task<object> ReviewRescheduleAsync(int actor, string resource, int id, int requestId, JobRescheduleReview request, CancellationToken ct)
    {
        Note(request.Note); await using var tx = await WorkflowTransaction.BeginAsync(db, ct); await FlightReservation.LockAsync(db, ct); await Admin(actor, ct);
        var visit = await VisitAsync(actor, resource, id, ct);
        if (visit.Revision != request.ExpectedRevision || visit.Revision > int.MaxValue - 2) throw new ConflictException("Job changed. Reload before review.");
        var row = await db.JobRescheduleRequests.SingleOrDefaultAsync(x => x.Id == requestId && (resource == "service-jobs" ? x.ServiceJobId == id : x.InstallationJobId == id), ct) ?? throw new NotFoundException("Request not found.");
        if (row.Status != JobRescheduleStatus.PENDING || row.Revision == int.MaxValue) throw new ConflictException("Request already reviewed or revision limit reached.");
        row.ReviewedById = actor; row.ReviewedAt = clock.GetUtcNow(); row.ReviewNote = request.Note.Trim(); row.Revision++;
        if (request.Approve)
        {
            EnsureVisitUnchanged(visit, row);
            if (!await VisitTechnicianEligible(resource, id, visit.TechnicianId, ct)) throw new ConflictException("Assigned technician is no longer eligible.");
            var at = request.ScheduledAt ?? throw new ValidationException("Arrival required.");
            if (at > DateTimeOffset.MaxValue.AddDays(-367)) throw new ValidationException("Arrival is outside the supported range.");
            var end = request.ScheduledEndAt ?? at.AddHours(2);
            ServiceSchedulingInterval.Create(at, end, request.DepartureAt, request.ReturnAt);
            if (at < row.EarliestAt || at <= clock.GetUtcNow() || end <= at || request.DepartureAt > at || request.ReturnAt < end) throw new ValidationException("Invalid return-visit interval.");
            await TechnicianCalendar.EnsureFreeAsync(db, visit.TechnicianId, request.DepartureAt ?? at, request.ReturnAt ?? end, resource == "installation-jobs" ? id : null, resource == "service-jobs" ? id : null, ct);
            row.Status = JobRescheduleStatus.APPROVED; row.ScheduledAt = at.ToUniversalTime(); row.ScheduledEndAt = end.ToUniversalTime(); row.DepartureAt = request.DepartureAt?.ToUniversalTime(); row.ReturnAt = request.ReturnAt?.ToUniversalTime();
            await db.SaveChangesAsync(ct);
            if (resource == "service-jobs")
            {
                var job = await db.ServiceJobs.SingleAsync(x => x.Id == id, ct);
                await new ServiceJobRepository(db).AssignAsync(id, false, actor, new(job.Type.ToString(), visit.TechnicianId, at, request.Note, job.Revision, end, DepartureAt: request.DepartureAt, ReturnAt: request.ReturnAt), clock.GetUtcNow(), ct);
            }
            else await new InstallationJobRepository(db).AssignAsync(id, false, actor, new(visit.TechnicianId, at, request.Note, visit.Revision, end, request.DepartureAt, request.ReturnAt), clock.GetUtcNow(), ct);
        }
        else row.Status = JobRescheduleStatus.REJECTED;
        await VisitHistory(resource, id, actor, request.Approve ? "RESCHEDULE_APPROVED" : "RESCHEDULE_REJECTED", request.Note, ct);
        await WorkflowNotifications.AddForUserAsync(db, visit.TechnicianId, "Return visit reviewed", $"{resource} #{id}: {row.Status}", clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return await ReschedulesAsync(actor, resource, id, ct);
    }
}
