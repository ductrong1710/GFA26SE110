using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed partial class ServiceJobRepository
{
    public async Task RespondAsync(int id, int assignmentId, int actorId, bool accept, ServiceAssignmentDecisionRequest request, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await WorkflowTransaction.BeginAsync(db, ct);
        await FlightReservation.LockAsync(db, ct);
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actorId} FOR UPDATE").ToArrayAsync(ct);
        if (!(await RolesAsync(actorId, ct)).Contains(RoleNames.Technician)) throw new AccessDeniedException("Technician access required.");
        var job = await LockAsync(id, ct);
        var attempt = await db.ServiceJobAssignments.SingleOrDefaultAsync(x => x.Id == assignmentId && x.JobId == id, ct);
        if (attempt is not null && attempt.TechnicianId != actorId || attempt is null && job.TechnicianId != actorId)
            throw new AccessDeniedException("Only the invited technician can respond.");
        if (attempt is null || !attempt.IsCurrent || attempt.Decision != ServiceAssignmentDecision.PENDING ||
            job.TechnicianId != actorId || job.Revision != request.ExpectedRevision || job.Status != ServiceJobStatus.ASSIGNED)
            throw new ConflictException("Assignment changed. Reload before responding.");
        attempt.Decision = accept ? ServiceAssignmentDecision.ACCEPTED : ServiceAssignmentDecision.REJECTED;
        attempt.Note = request.Note.Trim(); attempt.DecidedAt = now;
        History(job, accept ? ServiceJobAction.ACCEPTED : ServiceJobAction.DECLINED, actorId, attempt.Note, now);
        job.Revision++;
        if (accept) job.Status = ServiceJobStatus.ACCEPTED;
        else
        {
            attempt.IsCurrent = false; job.Status = ServiceJobStatus.UNASSIGNED;
            job.TechnicianId = null; job.ScheduledAt = null; job.ScheduledEndAt = null; job.DepartureAt = null; job.ReturnAt = null;
        }
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, accept ? "Service invitation accepted" : "Service invitation declined", $"Job #{id}: {attempt.Note}", now, ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
    }
}
