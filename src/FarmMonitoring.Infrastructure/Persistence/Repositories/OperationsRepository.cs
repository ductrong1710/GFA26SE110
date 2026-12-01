using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed partial class OperationsRepository(AppDbContext db, TimeProvider clock) : IOperationsRepository
{
    private async Task<string[]> Roles(int actor, CancellationToken ct) => await db.UserRoles
        .Where(x => x.UserId == actor && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
    private async Task Admin(int actor, CancellationToken ct)
    { if (!(await Roles(actor,ct)).Contains(RoleNames.FarmAdministrator)) throw new AccessDeniedException("Administrator access required."); }
    private async Task<ServiceJob> Job(int actor, int id, bool write, CancellationToken ct)
    {
        var roles = await Roles(actor,ct);
        var job = write ? await db.ServiceJobs.FromSqlInterpolated($"SELECT * FROM service_jobs WHERE id={id} FOR UPDATE").SingleOrDefaultAsync(ct)
            : await db.ServiceJobs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id,ct);
        if (job is null) throw new NotFoundException("Service job not found.");
        var owner = !write && roles.Contains(RoleNames.FarmOwner) && await db.RentalDeviceAssignments.AnyAsync(x => x.Id == job.RentalDeviceAssignmentId && x.Contract.OwnerId == actor && FarmAccessQuery.AssignedFarmIds(db, actor).Contains(x.Contract.FarmId), ct);
        if (!owner && !roles.Contains(RoleNames.FarmAdministrator) && !(roles.Contains(RoleNames.Technician) && job.TechnicianId == actor))
            throw new AccessDeniedException("Assigned technician or administrator required.");
        return job;
    }
    private static void Revision(ServiceJob job, int revision)
    { if (revision != job.Revision) throw new ConflictException("Job changed. Reload the current revision."); }
    private static void History(ServiceJob job,int actor,ServiceJobAction action,string note,DateTimeOffset now) =>
        job.History.Add(new() {UserId=actor,TechnicianId=job.TechnicianId,Action=action,Note=note,ScheduledAt=job.ScheduledAt,ScheduledEndAt=job.ScheduledEndAt,DepartureAt=job.DepartureAt,ReturnAt=job.ReturnAt,CreatedAt=now});
    public async Task<object> CalendarAsync(int actor, DateTimeOffset from, DateTimeOffset to, int? technicianId, CancellationToken ct)
    {
        var roles = await Roles(actor,ct); var admin = roles.Contains(RoleNames.FarmAdministrator);
        if (!admin && !roles.Contains(RoleNames.Technician)) throw new AccessDeniedException("Calendar access denied.");
        if (!admin && technicianId.HasValue && technicianId != actor) throw new AccessDeniedException("Own calendar only.");
        technicianId = admin ? technicianId : actor;
        var installations = await db.InstallationJobs.AsNoTracking().Where(x => (!technicianId.HasValue || x.TechnicianId == technicianId) && (x.DepartureAt ?? x.ScheduledAt) < to &&
            (x.ReturnAt ?? x.ScheduledEndAt) > from)
            .Select(x => new { x.Id, Type = "INSTALLATION", x.TechnicianId, x.DepartureAt, x.ReturnAt, x.ScheduledAt, EndAt = x.ScheduledEndAt, Status = x.Status.ToString(), x.InstallationRequest.FarmId, FarmName = x.InstallationRequest.Farm.Name, Address = x.InstallationRequest.Proposal.Survey.FarmLocation, Customer = x.InstallationRequest.Proposal.Consultation.CustomerName, Phone = x.InstallationRequest.Proposal.Consultation.Phone, x.Revision }).ToArrayAsync(ct);
        var services = await db.ServiceJobs.AsNoTracking().Where(x => (!technicianId.HasValue || x.TechnicianId == technicianId) && (x.DepartureAt ?? x.ScheduledAt) < to &&
            (x.ReturnAt ?? x.ScheduledEndAt) > from)
            .Select(x => new { x.Id, Type = x.Type.ToString(), x.TechnicianId, x.DepartureAt, x.ReturnAt, x.ScheduledAt, EndAt = x.ScheduledEndAt, Status = x.Status.ToString(), x.RentalDeviceAssignment.Contract.FarmId, FarmName = x.RentalDeviceAssignment.Contract.InstallationJob.InstallationRequest.Farm.Name, Address = x.RentalDeviceAssignment.Contract.InstallationJob.InstallationRequest.Proposal.Survey.FarmLocation, Customer = x.RentalDeviceAssignment.Contract.InstallationJob.InstallationRequest.Proposal.Consultation.CustomerName, Phone = x.RentalDeviceAssignment.Contract.InstallationJob.InstallationRequest.Proposal.Consultation.Phone, x.Revision }).ToArrayAsync(ct);
        return new { From = from, To = to, TravelBufferMinutes = 30, Installations = installations, Services = services };
    }
    public async Task<object> AvailableAsync(int actor, DateTimeOffset from, DateTimeOffset to, string? excludeType, int? excludeId, CancellationToken ct)
    {
        await Admin(actor,ct);
        ServiceSchedulingInterval.Create(from, to);
        if (excludeType is not (null or "INSTALLATION" or "SERVICE") ||
            (excludeType is null) != (excludeId is null) || excludeId is <= 0)
            throw new ValidationException("Supply both a valid job type and positive job ID, or neither.");
        if (excludeType == "SERVICE" && !await db.ServiceJobs.AnyAsync(x => x.Id == excludeId, ct) ||
            excludeType == "INSTALLATION" && !await db.InstallationJobs.AnyAsync(x => x.Id == excludeId, ct))
            throw new NotFoundException("Calendar job not found.");
        var techs = await db.Users.AsNoTracking().Where(x => x.IsActive && x.UserRoles.Any(r => r.Role.Name == RoleNames.Technician) &&
                !(excludeType == "SERVICE" && db.ServiceJobAssignments.Any(a => a.JobId == excludeId &&
                    a.TechnicianId == x.Id && a.Decision == ServiceAssignmentDecision.REJECTED)))
            .OrderBy(x => x.FullName).ThenBy(x => x.Id).Select(x => new { x.Id, x.FullName }).ToArrayAsync(ct);
        var free = new List<object>();
        foreach (var tech in techs)
            if (!await TechnicianCalendar.BusyAsync(db,tech.Id,from,to,excludeType == "INSTALLATION" ? excludeId : null,excludeType == "SERVICE" ? excludeId : null,ct)) free.Add(tech);
        return new { From = from, To = to, Recommended = free.FirstOrDefault(), Technicians = free };
    }
    public async Task<object> LeadsAsync(int actor, DateTimeOffset from, DateTimeOffset to, PageQuery query, CancellationToken ct)
    {
        var roles = await Roles(actor,ct);
        if (!roles.Contains(RoleNames.FarmAdministrator) && !roles.Contains(RoleNames.FarmEngineer)) throw new AccessDeniedException("Consultation list access denied.");
        var rows = db.Consultations.AsNoTracking().Where(x => x.CreatedAt >= from && x.CreatedAt < to);
        if (!string.IsNullOrWhiteSpace(query.Search)) rows = rows.Where(x => x.CustomerName.Contains(query.Search) || x.Phone.Contains(query.Search));
        return new { Total = await rows.CountAsync(ct), query.Page, query.PageSize, Items = await rows.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((query.Page-1)*query.PageSize).Take(query.PageSize).Select(x => new { x.Id, x.CustomerName, x.Phone, x.FarmLocation, x.ServiceNeed, x.Content, x.CreatedAt }).ToArrayAsync(ct) };
    }
}
