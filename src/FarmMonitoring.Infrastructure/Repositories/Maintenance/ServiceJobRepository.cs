using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed class ServiceJobRepository(AppDbContext db) : IServiceJobRepository
{
    private Task<string[]> RolesAsync(int actor, CancellationToken ct) => db.UserRoles.Where(x => x.UserId == actor && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
    private async Task<IQueryable<ServiceJob>> ScopeAsync(int actor, CancellationToken ct)
    {
        var roles = await RolesAsync(actor, ct);
        var admin = roles.Contains(RoleNames.FarmAdministrator);
        var technician = roles.Contains(RoleNames.Technician);
        var owner = roles.Contains(RoleNames.FarmOwner);
        if (!admin && !technician && !owner) throw new AccessDeniedException("Bạn không có quyền truy cập công việc dịch vụ này.");
        var farms = FarmAccessQuery.AssignedFarmIds(db, actor);
        return db.ServiceJobs.AsNoTracking().Where(x => admin || technician && x.TechnicianId == actor ||
            owner && (x.RentalDeviceAssignmentId != null
                ? x.RentalDeviceAssignment!.Contract.OwnerId == actor && farms.Contains(x.RentalDeviceAssignment.Contract.FarmId)
                : x.Incident!.ElectronicRental!.RentalContract!.OwnerId == actor && farms.Contains(x.Incident.FarmId)));
    }
    public async Task<PagedResult<ServiceJobSummary>> ListAsync(int actorId, PageQuery query, CancellationToken ct)
    {
        var rows = await ScopeAsync(actorId, ct);
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderBy(x => x.ScheduledAt).ThenBy(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new ServiceJobSummary(x.Id, x.IncidentId,
                x.RentalDeviceAssignmentId != null ? x.RentalDeviceAssignment!.Contract.FarmId : x.Incident!.FarmId,
                x.RentalDeviceAssignmentId != null ? x.RentalDeviceAssignment!.Code : x.Incident!.DeviceCode,
                x.Type.ToString(), x.TechnicianId, x.ScheduledAt, x.Status.ToString(), x.Revision)).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }
    public async Task<ServiceJobDetail> GetAsync(int id, int actorId, CancellationToken ct)
    {
        var rows = await ScopeAsync(actorId, ct);
        var row = await rows.Include(x => x.Replacements).Include(x => x.History).Include(x => x.Incident).ThenInclude(x => x!.Images)
            .Include(x => x.RentalDeviceAssignment).ThenInclude(x => x!.Contract).AsSplitQuery().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null)
        {
            if (await db.ServiceJobs.AnyAsync(x => x.Id == id, ct)) throw AccessDeniedException.OutsideScope();
            throw new NotFoundException("Không tìm thấy công việc dịch vụ.");
        }
        var legacy = row.RentalDeviceAssignment;
        var installed = legacy is null ? await ReportableRentalEquipment.IncidentDeviceAsync(db, row.IncidentId!.Value, ct) : null;
        var code = legacy?.Code ?? row.Incident!.DeviceCode;
        var scheduledEndAt = row.ScheduledEndAt > row.ScheduledAt ? row.ScheduledEndAt : row.ScheduledAt.AddHours(2);
        return new(row.Id, row.IncidentId, legacy?.Contract.FarmId ?? row.Incident!.FarmId, code, row.Type.ToString(), row.TechnicianId, row.ScheduledAt, scheduledEndAt, row.Status.ToString(), row.Revision,
            row.Incident?.Description ?? "Bảo trì định kỳ", legacy?.InstallationLocation ?? installed?.ZoneName ?? installed?.FarmName ?? "",
            EvidenceImages.Encode(row.Incident?.Images ?? []),
            row.History.OrderBy(x => x.Id).Select(x => new ServiceHistoryResponse(x.Id, x.Action.ToString(), x.UserId, x.TechnicianId, x.ScheduledAt, x.Note, x.CreatedAt)).ToArray(),
            row.Replacements.OrderByDescending(x => x.Id).FirstOrDefault()?.NewDeviceCode ?? code,
            row.Replacements.OrderBy(x => x.Id).Select(ServiceReplacementResponse.From).ToArray(), installed);
    }
    public async Task<int> AssignAsync(int id, bool create, int actorId, ServiceJobAssignmentRequest request, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (create || request.Reopen) await FlightReservation.LockAsync(db, ct);
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id IN ({actorId}, {request.TechnicianId}) ORDER BY id FOR NO KEY UPDATE").ToArrayAsync(ct);
        if (!(await RolesAsync(actorId, ct)).Contains(RoleNames.FarmAdministrator)) throw new AccessDeniedException("Cần quyền quản trị viên.");
        if (!(await RolesAsync(request.TechnicianId, ct)).Contains(RoleNames.Technician)) throw new BusinessRuleException("Chọn kỹ thuật viên đang hoạt động.");
        ServiceJob job;
        if (create)
        {
            if (request.Reopen) throw new ConflictException("Chỉ được mở lại công việc đã đóng.");
            var incident = await db.DeviceIncidents.FromSqlInterpolated($"SELECT * FROM device_incidents WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("Không tìm thấy sự cố thiết bị.");
            if (request.ExpectedRevision != 0) throw new ConflictException("Công việc dịch vụ mới chưa có phiên bản trước.");
            if (await db.ServiceJobs.AnyAsync(x => x.IncidentId == id, ct)) throw new ConflictException("Sự cố này đã có công việc dịch vụ.");
            int? assignmentId = null;
            if (incident.ElectronicRentalId is not null)
            {
                if (request.RentalDeviceAssignmentId is not null)
                    throw new BusinessRuleException("Không thể đổi thiết bị đã ghi nhận trong yêu cầu.");
                await ReportableRentalEquipment.RequireCurrentAsync(db, incident, now, ct);
            }
            else
            {
                assignmentId = incident.RentalDeviceAssignmentId ?? request.RentalDeviceAssignmentId ??
                    throw new BusinessRuleException("Xác định thiết bị gặp sự cố tại nông trại trước khi tạo công việc dịch vụ.");
                if (!await ReportableRentalEquipment.EligibleServiceAssignments(db, incident.FarmId).AnyAsync(x => x.Id == assignmentId, ct))
                    throw new BusinessRuleException("Chọn thiết bị hiện thuộc nông trại đã báo sự cố.");
            }
            job = new() { Incident = incident, IncidentId = id, RentalDeviceAssignmentId = assignmentId, Type = Enum.Parse<ServiceJobType>(request.Type), CreatedAt = now };
            db.ServiceJobs.Add(job);
        }
        else
        {
            job = await LockAsync(id, ct);
            if (job.Revision != request.ExpectedRevision) throw new ConflictException("Công việc dịch vụ đã thay đổi. Vui lòng tải lại phiên bản mới nhất.");
            if (request.Reopen)
            {
                if (job.Status != ServiceJobStatus.CLOSED) throw new ConflictException("Chỉ được mở lại công việc đã đóng.");
                if (job.RentalDeviceAssignmentId is null)
                    await ServiceJobRental.CheckInstalledEquipmentAsync(db, job, now, ct);
                else
                {
                    var successor = await db.ServiceDeviceReplacements.Where(x => x.JobId == id).OrderByDescending(x => x.Id).Select(x => (int?)x.NewAssignmentId).FirstOrDefaultAsync(ct);
                    var currentAssignment = successor ?? job.RentalDeviceAssignmentId;
                    if (!await db.RentalDeviceAssignments.AnyAsync(x => x.Id == currentAssignment && x.ReturnedAt == null && x.Contract.Status != RentalStatus.ENDED, ct))
                        throw new ConflictException("Thiết bị gặp sự cố không còn được cấp.");
                }
                if (job.IncidentId is int incidentId)
                {
                    var incident = await db.DeviceIncidents.SingleAsync(x => x.Id == incidentId, ct);
                    incident.Status = DeviceIncidentStatus.OPEN;
                }
            }
            else if (job.Status is not (ServiceJobStatus.ASSIGNED or ServiceJobStatus.IN_PROGRESS or ServiceJobStatus.REWORK)) throw new ConflictException("Không thể phân công lại công việc này.");
            if (job.Type.ToString() != request.Type) throw new ConflictException("Giữ loại dịch vụ đã ghi nhận khi đổi lịch.");
            job.Revision++;
        }
        var end = (request.ScheduledEndAt ?? request.ScheduledAt.AddHours(2)).ToUniversalTime();
        await TechnicianCalendar.EnsureFreeAsync(db, request.TechnicianId, request.ScheduledAt.ToUniversalTime(), end, null, create ? null : job.Id, ct);
        var previousTechnician = job.TechnicianId;
        if (!create && previousTechnician != request.TechnicianId)
            await ServiceMaterialRepository.OnJobChangedAsync(db, job.Id, actorId, now, closing: false, ct);
        job.ScheduledEndAt = end;
        job.TechnicianId = request.TechnicianId; job.ScheduledAt = request.ScheduledAt.ToUniversalTime(); job.Status = ServiceJobStatus.ASSIGNED;
        History(job, create ? ServiceJobAction.ASSIGNED : request.Reopen ? ServiceJobAction.REOPENED : ServiceJobAction.REASSIGNED, actorId, request.Note, now);
        await db.SaveChangesAsync(ct);
        await WorkflowNotifications.AddForUserAsync(db, job.TechnicianId, "Đã phân công công việc dịch vụ", $"Bạn được giao công việc dịch vụ #{job.Id} vào {job.ScheduledAt:u}.", now, ct);
        if (previousTechnician != 0 && previousTechnician != job.TechnicianId)
            await WorkflowNotifications.AddForUserAsync(db, previousTechnician, "Đã thay đổi phân công dịch vụ", $"Bạn không còn được giao công việc dịch vụ #{job.Id}.", now, ct);
        var contract = await ServiceJobRental.ContractFor(db, job.Id).SingleAsync(ct);
        await ServiceJobRental.NotifyOwnerAsync(db, contract, "Đã xếp lịch dịch vụ thiết bị", $"Công việc dịch vụ #{job.Id} được xếp lịch vào {job.ScheduledAt:u}.", now, ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return job.Id;
    }
    public async Task StartAsync(int id, int actorId, int expectedRevision, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actorId} FOR NO KEY UPDATE").ToArrayAsync(ct);
        if (!(await RolesAsync(actorId, ct)).Contains(RoleNames.Technician)) throw new AccessDeniedException("Cần quyền kỹ thuật viên.");
        var job = await LockAsync(id, ct);
        if (job.TechnicianId != actorId) throw new AccessDeniedException("Chỉ kỹ thuật viên được phân công mới được bắt đầu công việc này.");
        if (job.Revision != expectedRevision || job.Status != ServiceJobStatus.ASSIGNED) throw new ConflictException("Công việc dịch vụ đã thay đổi hoặc đã bắt đầu.");
        var workEnd = TechnicianCalendar.ActualWorkEnd(now, job.ScheduledAt, job.ScheduledEndAt);
        await TechnicianCalendar.EnsureFreeAsync(db, actorId, now, workEnd, null, job.Id, ct, now);
        await ServiceJobRental.CheckInstalledEquipmentAsync(db, job, now, ct);
        job.Status = ServiceJobStatus.IN_PROGRESS; job.Revision++;
        History(job, ServiceJobAction.STARTED, actorId, "Đã bắt đầu công việc dịch vụ.", now);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
    }
    private async Task<ServiceJob> LockAsync(int id, CancellationToken ct) =>
        await db.ServiceJobs.FromSqlInterpolated($"SELECT * FROM service_jobs WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct)
        ?? throw new NotFoundException("Không tìm thấy công việc dịch vụ.");
    private static void History(ServiceJob job, ServiceJobAction action, int actor, string note, DateTimeOffset now) =>
        job.History.Add(new() { Action = action, UserId = actor, TechnicianId = job.TechnicianId, ScheduledAt = job.ScheduledAt, ScheduledEndAt = job.ScheduledEndAt, Note = note.Trim(), CreatedAt = now });
}
