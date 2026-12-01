using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed partial class ServiceJobRepository
{
    public async Task<PagedResult<ServiceHistoryResponse>> HistoryAsync(int id, int actorId, PageQuery query, CancellationToken ct)
    {
        var scoped = await ScopeAsync(actorId, ct);
        if (!await scoped.AnyAsync(x => x.Id == id, ct))
        {
            if (await db.ServiceJobs.AnyAsync(x => x.Id == id, ct)) throw AccessDeniedException.OutsideScope();
            throw new NotFoundException("Service job not found.");
        }
        var rows = db.Set<ServiceJobHistory>().AsNoTracking().Where(x => x.JobId == id);
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new ServiceHistoryResponse(x.Id, x.Action.ToString(), x.UserId, x.TechnicianId,
                x.ScheduledAt, x.Note, x.CreatedAt, x.ScheduledEndAt, x.DepartureAt, x.ReturnAt)).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }

    // UI hints for assignment lifecycle only; write commands always recheck their gates.
    private async Task<string[]> AssignmentActionsAsync(ServiceJob job, ServiceAssignmentResponse? invitation,
        int actor, string[] roles, CancellationToken ct)
    {
        var result = new List<string>();
        if (job.Revision == int.MaxValue) return [];
        var pendingVisit = await db.JobRescheduleRequests.AnyAsync(x => x.ServiceJobId == job.Id && x.Status == JobRescheduleStatus.PENDING, ct);
        if (roles.Contains(RoleNames.FarmAdministrator))
        {
            var blocked = pendingVisit || await db.ServiceSupplyRequests.AnyAsync(x => x.JobId == job.Id && x.Status == ServiceSupplyStatus.RECEIVED, ct) ||
                await db.ServicePlans.AnyAsync(x => x.JobId == job.Id && x.Status == ServicePlanStatus.EXECUTED, ct);
            if (!blocked && job.Status is ServiceJobStatus.UNASSIGNED or ServiceJobStatus.ASSIGNED or ServiceJobStatus.ACCEPTED or ServiceJobStatus.IN_PROGRESS or ServiceJobStatus.REWORK)
                result.Add("ASSIGN");
            if (!blocked && job.Status == ServiceJobStatus.CLOSED)
            {
                var successor = await db.ServiceDeviceReplacements.Where(x => x.JobId == job.Id).OrderByDescending(x => x.Id).Select(x => (int?)x.NewAssignmentId).FirstOrDefaultAsync(ct);
                var assignment = successor ?? job.RentalDeviceAssignmentId;
                if (await db.RentalDeviceAssignments.AnyAsync(x => x.Id == assignment && x.ReturnedAt == null && x.Contract.Status != RentalStatus.ENDED, ct)) result.Add("REOPEN");
            }
        }
        if (roles.Contains(RoleNames.Technician) && job.TechnicianId == actor && invitation?.TechnicianId == actor)
        {
            if (job.Status == ServiceJobStatus.ASSIGNED && invitation.Decision == "PENDING") result.AddRange(["ACCEPT", "REJECT"]);
            if (job.Status == ServiceJobStatus.ACCEPTED && invitation.Decision == "ACCEPTED" && !pendingVisit) result.Add("START");
        }
        return result.ToArray();
    }
}
