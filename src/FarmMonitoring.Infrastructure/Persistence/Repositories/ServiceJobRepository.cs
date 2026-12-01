using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed partial class ServiceJobRepository(AppDbContext db) : IServiceJobRepository
{
    private Task<string[]> RolesAsync(int actor, CancellationToken ct) => db.UserRoles.Where(x => x.UserId == actor && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
    private async Task<IQueryable<ServiceJob>> ScopeAsync(int actor, CancellationToken ct)
    {
        var roles = await RolesAsync(actor, ct);
        var admin = roles.Contains(RoleNames.FarmAdministrator);
        var technician = roles.Contains(RoleNames.Technician);
        var owner = roles.Contains(RoleNames.FarmOwner);
        if (!admin && !technician && !owner) throw new AccessDeniedException("Service job access denied.");
        var farms = FarmAccessQuery.AssignedFarmIds(db, actor);
        return db.ServiceJobs.AsNoTracking().Where(x => admin || technician && x.TechnicianId == actor ||
            owner && x.RentalDeviceAssignment.Contract.OwnerId == actor && farms.Contains(x.RentalDeviceAssignment.Contract.FarmId));
    }
    public async Task<PagedResult<ServiceJobSummary>> ListAsync(int actorId, PageQuery query, CancellationToken ct)
    {
        var rows = await ScopeAsync(actorId, ct);
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderBy(x => x.ScheduledAt).ThenBy(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new ServiceJobSummary(x.Id, x.IncidentId, x.RentalDeviceAssignment.Contract.FarmId, x.RentalDeviceAssignment.Code, x.Type.ToString(), x.TechnicianId, x.ScheduledAt, x.Status.ToString(), x.Revision, x.ScheduledEndAt, x.DepartureAt, x.ReturnAt)).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }
    public async Task<ServiceJobDetail> GetAsync(int id, int actorId, CancellationToken ct)
    {
        var rows = await ScopeAsync(actorId, ct);
        var row = await rows.Include(x => x.Replacements).Include(x => x.History).Include(x => x.Incident).ThenInclude(x => x!.Images)
            .Include(x => x.RentalDeviceAssignment).ThenInclude(x => x.Contract).AsSplitQuery().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null)
        {
            if (await db.ServiceJobs.AnyAsync(x => x.Id == id, ct)) throw AccessDeniedException.OutsideScope();
            throw new NotFoundException("Service job not found.");
        }
        var roles = await RolesAsync(actorId, ct);
        var attempts = await db.ServiceJobAssignments.AsNoTracking().Where(x => x.JobId == id).OrderBy(x => x.Sequence)
            .Select(x => new ServiceAssignmentResponse(x.Id, x.Sequence, x.TechnicianId, x.Decision.ToString(), x.IsCurrent,
                x.Note, x.AssignedAt, x.DecidedAt, x.ScheduledAt, x.ScheduledEndAt, x.DepartureAt, x.ReturnAt)).ToArrayAsync(ct);
        var currentAssignment = attempts.SingleOrDefault(x => x.IsCurrent);
        var latestPlan = await db.ServicePlans.AsNoTracking().Where(x => x.JobId == id).OrderByDescending(x => x.Version)
            .Select(x => new ServicePlanSummary(x.Id, x.Version, x.Status.ToString(), x.HandlingType, x.TotalVnd)).FirstOrDefaultAsync(ct);
        var actions = await AssignmentActionsAsync(row, currentAssignment, actorId, roles, ct);
        return new(row.Id, row.IncidentId, row.RentalDeviceAssignment.Contract.FarmId, row.RentalDeviceAssignment.Code, row.Type.ToString(), row.TechnicianId, row.ScheduledAt, row.Status.ToString(), row.Revision,
            row.Incident?.Description ?? "Preventive maintenance", row.RentalDeviceAssignment.InstallationLocation, EvidenceImages.Encode(row.Incident?.Images ?? []),
            row.History.OrderBy(x => x.Id).Select(x => new ServiceHistoryResponse(x.Id, x.Action.ToString(), x.UserId, x.TechnicianId, x.ScheduledAt, x.Note, x.CreatedAt, x.ScheduledEndAt, x.DepartureAt, x.ReturnAt)).ToArray(),
            row.Replacements.OrderByDescending(x => x.Id).FirstOrDefault()?.NewDeviceCode ?? row.RentalDeviceAssignment.Code,
            row.Replacements.OrderBy(x => x.Id).Select(ServiceReplacementResponse.From).ToArray(), row.ScheduledEndAt, row.DepartureAt, row.ReturnAt,
            attempts, currentAssignment,
            roles.Contains(RoleNames.FarmAdministrator) ? attempts.Where(x => x.Decision == "REJECTED").Select(x => x.TechnicianId).Distinct().Order().ToArray() : null,
            latestPlan, actions);
    }
    public async Task<int> AssignAsync(int id, bool create, int actorId, ServiceJobAssignmentRequest request, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await WorkflowTransaction.BeginAsync(db, ct);
        await FlightReservation.LockAsync(db, ct);
        // The shared workflow lock stabilizes this read; lock actor and both technicians in ID order.
        var oldTechnician = create ? null : await db.ServiceJobs.Where(x => x.Id == id).Select(x => x.TechnicianId).SingleOrDefaultAsync(ct);
        var userIds = new int?[] { actorId, request.TechnicianId, oldTechnician }.Where(x => x.HasValue).Select(x => x!.Value).Distinct().Order().ToArray();
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = ANY ({userIds}) ORDER BY id FOR UPDATE").ToArrayAsync(ct);
        if (!(await RolesAsync(actorId, ct)).Contains(RoleNames.FarmAdministrator)) throw new AccessDeniedException("Administrator access required.");
        if (request.TechnicianId is int target && !(await RolesAsync(target, ct)).Contains(RoleNames.Technician)) throw new BusinessRuleException("Choose an active Technician.");
        ServiceJob job;
        if (create)
        {
            if (request.Reopen) throw new ConflictException("Only an existing closed job can be reopened.");
            var incident = await db.DeviceIncidents.FromSqlInterpolated($"SELECT * FROM device_incidents WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("Device incident not found.");
            if (request.ExpectedRevision != 0) throw new ConflictException("A new service job has no prior revision.");
            if (await db.ServiceJobs.AnyAsync(x => x.IncidentId == id, ct)) throw new ConflictException("This incident already has a service job.");
            var assignmentId = incident.RentalDeviceAssignmentId ?? request.RentalDeviceAssignmentId ?? throw new BusinessRuleException("Identify the affected farm device before creating a service job.");
            if (!await db.RentalDeviceAssignments.AnyAsync(x => x.Id == assignmentId && x.Contract.FarmId == incident.FarmId && x.ReturnedAt == null && x.Contract.Status != RentalStatus.ENDED,ct))
                throw new BusinessRuleException("Choose current equipment in the reported farm.");
            job = new() { Incident = incident, IncidentId = id, RentalDeviceAssignmentId = assignmentId, Type = Enum.Parse<ServiceJobType>(request.Type), CreatedAt = now };
            db.ServiceJobs.Add(job);
        }
        else
        {
            job = await LockAsync(id, ct);
            if (job.Revision != request.ExpectedRevision) throw new ConflictException("Service job changed. Reload the latest revision.");
            if (request.Reopen)
            {
                if (job.Status != ServiceJobStatus.CLOSED) throw new ConflictException("Only a closed job can be reopened.");
                var successor = await db.ServiceDeviceReplacements.Where(x => x.JobId == id).OrderByDescending(x => x.Id).Select(x => (int?)x.NewAssignmentId).FirstOrDefaultAsync(ct);
                var currentAssignment = successor ?? job.RentalDeviceAssignmentId;
                if (!await db.RentalDeviceAssignments.AnyAsync(x => x.Id == currentAssignment && x.ReturnedAt == null && x.Contract.Status != RentalStatus.ENDED, ct))
                    throw new ConflictException("The affected equipment is no longer assigned.");
                if (job.IncidentId is int incidentId)
                {
                    var incident = await db.DeviceIncidents.SingleAsync(x => x.Id == incidentId, ct);
                    incident.Status = DeviceIncidentStatus.OPEN;
                }
            }
            else if (job.Status is not (ServiceJobStatus.UNASSIGNED or ServiceJobStatus.ASSIGNED or ServiceJobStatus.ACCEPTED or ServiceJobStatus.IN_PROGRESS or ServiceJobStatus.REWORK)) throw new ConflictException("This job cannot be reassigned.");
            if (job.Type.ToString() != request.Type) throw new ConflictException("Keep the recorded service type when rescheduling.");
            job.Revision++;
        }
        if (!create && !request.TechnicianId.HasValue) throw new BusinessRuleException("Choose a technician for assignment.");
        if (await db.ServiceSupplyRequests.AnyAsync(x => x.JobId == job.Id && x.Status == ServiceSupplyStatus.RECEIVED, ct) ||
            await db.ServicePlans.AnyAsync(x => x.JobId == job.Id && x.Status == ServicePlanStatus.EXECUTED, ct))
            throw new ConflictException("Return received supplies and finish executed work before reassignment.");
        if (await db.JobRescheduleRequests.AnyAsync(x => x.ServiceJobId == job.Id && x.Status == JobRescheduleStatus.PENDING, ct))
            throw new ConflictException("Review the pending return visit before changing assignment.");
        var previousTechnician = job.TechnicianId;
        var resume = job.Status is ServiceJobStatus.IN_PROGRESS or ServiceJobStatus.REWORK ? job.Status : job.ResumeStatus;
        if (request.TechnicianId is int technicianId && request.ScheduledAt is DateTimeOffset arrival)
        {
            if (await db.ServiceJobAssignments.AnyAsync(x => x.JobId == job.Id && x.TechnicianId == technicianId && x.Decision == ServiceAssignmentDecision.REJECTED, ct))
                throw new ConflictException("This technician previously declined this job.");
            var end = (request.ScheduledEndAt ?? arrival.AddHours(2)).ToUniversalTime();
            await TechnicianCalendar.EnsureFreeAsync(db, technicianId, request.DepartureAt ?? arrival, request.ReturnAt ?? end, null, create ? null : job.Id, ct);
            job.TechnicianId = technicianId; job.ScheduledAt = arrival.ToUniversalTime(); job.ScheduledEndAt = end;
            job.DepartureAt = request.DepartureAt?.ToUniversalTime(); job.ReturnAt = request.ReturnAt?.ToUniversalTime();
            job.Status = ServiceJobStatus.ASSIGNED; job.ResumeStatus = resume;
            await db.SaveChangesAsync(ct);
            var previous = await db.ServiceJobAssignments.Where(x => x.JobId == job.Id && x.IsCurrent).ToArrayAsync(ct);
            foreach (var attempt in previous) { attempt.IsCurrent = false; if (attempt.Decision == ServiceAssignmentDecision.PENDING) attempt.Decision = ServiceAssignmentDecision.SUPERSEDED; }
            await db.SaveChangesAsync(ct);
            db.ServiceJobAssignments.Add(new() { JobId = job.Id, Sequence = (await db.ServiceJobAssignments.Where(x => x.JobId == job.Id).MaxAsync(x => (int?)x.Sequence, ct) ?? 0) + 1,
                TechnicianId = technicianId, IsCurrent = true, AssignedById = actorId, AssignedAt = now, Note = request.Note.Trim(),
                ScheduledAt = arrival.ToUniversalTime(), ScheduledEndAt = end, DepartureAt = job.DepartureAt, ReturnAt = job.ReturnAt });
            await WorkflowNotifications.AddForUserAsync(db, technicianId, "Service assignment awaiting response", $"Review and accept or decline service job #{job.Id}.", now, ct);
        }
        else { job.Status = ServiceJobStatus.UNASSIGNED; await db.SaveChangesAsync(ct); }
        History(job, job.Status == ServiceJobStatus.UNASSIGNED ? ServiceJobAction.CREATED : create || previousTechnician is null && !request.Reopen ? ServiceJobAction.ASSIGNED : request.Reopen ? ServiceJobAction.REOPENED : ServiceJobAction.REASSIGNED, actorId, request.Note, now);
        if (previousTechnician is int previousId && previousTechnician != job.TechnicianId)
            await WorkflowNotifications.AddForUserAsync(db, previousId, "Service assignment changed", $"Service job #{job.Id} is no longer assigned to you.", now, ct);
        var assignment = await db.RentalDeviceAssignments.Include(x => x.Contract).SingleAsync(x => x.Id == job.RentalDeviceAssignmentId, ct);
        var ownerId = assignment.Contract.OwnerId;
        if (await FarmAccessQuery.AssignedFarmIds(db, ownerId).ContainsAsync(assignment.Contract.FarmId, ct))
            await WorkflowNotifications.AddForUserAsync(db, ownerId,
                job.ScheduledAt.HasValue ? "Device service scheduled" : "Device service awaiting assignment",
                job.ScheduledAt.HasValue ? $"Service job #{job.Id} is scheduled for {job.ScheduledAt:u}." : $"Service job #{job.Id} awaits administrator assignment.", now, ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return job.Id;
    }
    public async Task StartAsync(int id, int actorId, int expectedRevision, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await WorkflowTransaction.BeginAsync(db, ct);
        await FlightReservation.LockAsync(db, ct);
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actorId} FOR UPDATE").ToArrayAsync(ct);
        if (!(await RolesAsync(actorId, ct)).Contains(RoleNames.Technician)) throw new AccessDeniedException("Technician access required.");
        var job = await LockAsync(id, ct);
        if (job.TechnicianId != actorId) throw new AccessDeniedException("Only the assigned Technician can start this job.");
        if (job.Revision != expectedRevision || job.Status != ServiceJobStatus.ACCEPTED) throw new ConflictException("Service job changed or already started.");
        if (!await db.ServiceJobAssignments.AnyAsync(x => x.JobId == id && x.IsCurrent && x.TechnicianId == actorId && x.Decision == ServiceAssignmentDecision.ACCEPTED, ct))
            throw new ConflictException("Accept the current assignment before starting.");
        if (await db.JobRescheduleRequests.AnyAsync(x => x.ServiceJobId == id && x.Status == JobRescheduleStatus.PENDING, ct)) throw new ConflictException("Return visit awaits administrator review.");
        job.Status = job.ResumeStatus ?? ServiceJobStatus.IN_PROGRESS; job.ResumeStatus = null; job.Revision++;
        History(job, ServiceJobAction.STARTED, actorId, "Service work started.", now);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
    }
    private async Task<ServiceJob> LockAsync(int id, CancellationToken ct) =>
        await db.ServiceJobs.FromSqlInterpolated($"SELECT * FROM service_jobs WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct)
        ?? throw new NotFoundException("Service job not found.");
    private static void History(ServiceJob job, ServiceJobAction action, int actor, string note, DateTimeOffset now) =>
        job.History.Add(new() { Action = action, UserId = actor, TechnicianId = job.TechnicianId, ScheduledAt = job.ScheduledAt, ScheduledEndAt = job.ScheduledEndAt, DepartureAt = job.DepartureAt, ReturnAt = job.ReturnAt, Note = note.Trim(), CreatedAt = now });
}
