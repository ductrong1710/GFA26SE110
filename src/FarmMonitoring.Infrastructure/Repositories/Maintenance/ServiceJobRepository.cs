using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed partial class ServiceJobRepository(AppDbContext db, TimeProvider clock) : IServiceJobRepository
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
        var now = clock.GetUtcNow();
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderBy(x => x.ScheduledAt).ThenBy(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new ServiceJobSummary(x.Id, x.IncidentId,
                x.RentalDeviceAssignmentId != null ? x.RentalDeviceAssignment!.Contract.FarmId : x.Incident!.FarmId,
                x.RentalDeviceAssignmentId != null ? x.RentalDeviceAssignment!.Code : x.Incident!.DeviceCode,
                x.Type.ToString(), x.TechnicianId, x.ScheduledAt, x.Status == ServiceJobStatus.PENDING_ACCEPTANCE && x.ResponseDeadlineAt <= now ? "INVITATION_EXPIRED" : x.Status.ToString(), x.Revision)).ToArrayAsync(ct);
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
        var replacement = row.ElectronicAcceptance ? await db.ServicePlans.AsNoTracking()
            .Where(p => p.JobId == id && p.RemovedAt != null).OrderByDescending(p => p.Id)
            .Select(p => new { p.InstalledAt, p.SpareCode }).FirstOrDefaultAsync(ct) : null;
        var currentCode = replacement == null ? row.Replacements.OrderByDescending(x => x.Id).FirstOrDefault()?.NewDeviceCode ?? code
            : replacement.InstalledAt.HasValue ? replacement.SpareCode : null;
        var status = row.Status == ServiceJobStatus.PENDING_ACCEPTANCE && row.ResponseDeadlineAt <= clock.GetUtcNow() ? ServiceJobStatus.INVITATION_EXPIRED : row.Status;
        var scheduledEndAt = row.DepartureAt.HasValue || row.ScheduledEndAt > row.ScheduledAt ? row.ScheduledEndAt : row.ScheduledAt.AddHours(2);
        return new(row.Id, row.IncidentId, legacy?.Contract.FarmId ?? row.Incident!.FarmId, code, row.Type.ToString(), row.TechnicianId, row.ScheduledAt, scheduledEndAt, status.ToString(), row.Revision,
            row.Incident?.Description ?? "Bảo trì định kỳ", legacy?.InstallationLocation ?? installed?.ZoneName ?? installed?.FarmName ?? "",
            EvidenceImages.Encode(row.Incident?.Images ?? []),
            row.History.OrderBy(x => x.Id).Select(x => new ServiceHistoryResponse(x.Id, x.Action.ToString(), x.UserId, x.TechnicianId, x.ScheduledAt, x.Note, x.CreatedAt)).ToArray(),
            currentCode,
            row.Replacements.OrderBy(x => x.Id).Select(ServiceReplacementResponse.From).ToArray(), installed, row.DepartureAt, row.ResponseDeadlineAt, row.ElectronicAcceptance,
            await ServiceJobRental.IsCurrentOwnerAsync(db, id, actorId, ct), row.VisitNumber);
    }
    public async Task<int> AssignAsync(int id, bool create, int actorId, ServiceJobAssignmentRequest request, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (create || request.Reopen) await FlightReservation.LockAsync(db, ct);
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id IN ({actorId}, {request.TechnicianId}) ORDER BY id FOR NO KEY UPDATE").ToArrayAsync(ct);
        if (!(await RolesAsync(actorId, ct)).Contains(RoleNames.FarmAdministrator)) throw new AccessDeniedException("Cần quyền quản trị viên.");
        if (!(await RolesAsync(request.TechnicianId, ct)).Contains(RoleNames.Technician)) throw new BusinessRuleException("Chọn kỹ thuật viên đang hoạt động.");
        ServiceJob job;
        var followUp = false;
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
            job = new() { Incident = incident, IncidentId = id, RentalDeviceAssignmentId = assignmentId, Type = Enum.Parse<ServiceJobType>(request.Type),
                ElectronicAcceptance = incident.ElectronicRentalId.HasValue && request.Type == "REPAIR", CreatedAt = now };
            db.ServiceJobs.Add(job);
        }
        else
        {
            job = await LockAsync(id, ct);
            if (job.Revision != request.ExpectedRevision) throw new ConflictException("Công việc dịch vụ đã thay đổi. Vui lòng tải lại phiên bản mới nhất.");
            if (job.Status == ServiceJobStatus.PENDING_ACCEPTANCE && job.ResponseDeadlineAt <= clock.GetUtcNow())
                await ExpireAsync(job, clock.GetUtcNow(), ct);
            if (await db.Set<ServiceJobHistory>().AnyAsync(x => x.JobId == id && x.TechnicianId == request.TechnicianId && x.Action == ServiceJobAction.DECLINED, ct))
                throw new ConflictException("Kỹ thuật viên đã từ chối công việc này.");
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
            else if (job.Status == ServiceJobStatus.WAITING_FOLLOW_UP)
            {
                followUp = true;
                var previous = await db.Set<ServiceVisit>().SingleAsync(v => v.JobId == id && v.Number == job.VisitNumber, ct);
                if (previous.ReturnedAt == null ||
                    TechnicianCalendar.FieldDayStart(request.ScheduledAt) <= TechnicianCalendar.FieldDayStart(previous.ReturnedAt.Value) &&
                    previous.TechnicianId == request.TechnicianId)
                    throw new ConflictException("Kiểm tra mốc về HQ và chọn ngày công tác mới cho kỹ thuật viên.");
                if (job.RentalDeviceAssignmentId.HasValue)
                    await CheckFollowUpAssignmentAsync(job, ct);
                else
                    await ElectronicServiceReplacement.RequireScopeAsync(db, job, now, ct);
                var needed = await db.Set<ServiceVisitNeed>().Where(n => n.JobId == id && n.VisitNumber == job.VisitNumber)
                    .ToDictionaryAsync(n => n.ProductId, n => n.Quantity, ct);
                if (needed.Count > 0) await RentalStock.CheckDemandAsync(db, needed, ct);
                job.VisitNumber++;
            }
            else if (job.Status is not (ServiceJobStatus.ASSIGNED or ServiceJobStatus.IN_PROGRESS or ServiceJobStatus.REWORK or ServiceJobStatus.PENDING_ACCEPTANCE or ServiceJobStatus.ACCEPTED or ServiceJobStatus.DECLINED or ServiceJobStatus.INVITATION_EXPIRED)) throw new ConflictException("Không thể phân công lại công việc này.");
            if (job.Type.ToString() != request.Type) throw new ConflictException("Giữ loại dịch vụ đã ghi nhận khi đổi lịch.");
            job.Revision++;
        }
        var departure = request.DepartureAt!.Value.ToUniversalTime();
        var end = request.ScheduledEndAt!.Value.ToUniversalTime();
        await TechnicianCalendar.EnsureFreeAsync(db, request.TechnicianId, departure, end, null, create ? null : job.Id, ct, clock.GetUtcNow(), true, request.ScheduledAt);
        now = clock.GetUtcNow();
        if (departure <= now) throw new ConflictException("Giờ rời trụ sở đã qua. Hãy chọn lịch mới.");
        job.DepartureAt = departure;
        job.ResponseDeadlineAt = now.AddHours(5) < departure ? now.AddHours(5) : departure;
        var previousTechnician = job.TechnicianId;
        if (request.Reopen && await db.Set<ServiceVisit>().AnyAsync(v => v.JobId == job.Id && v.Number == job.VisitNumber && v.ReturnedAt != null, ct))
            job.VisitNumber++;
        if (!create && previousTechnician != request.TechnicianId)
            await ServiceMaterialRepository.OnJobChangedAsync(db, job.Id, actorId, now, closing: false, ct);
        job.ScheduledEndAt = end;
        job.TechnicianId = request.TechnicianId; job.ScheduledAt = request.ScheduledAt.ToUniversalTime(); job.Status = ServiceJobStatus.PENDING_ACCEPTANCE;
        if (followUp) History(job, ServiceJobAction.FOLLOW_UP_SCHEDULED, actorId, $"Xếp chuyến bổ sung lần {job.VisitNumber}.", now);
        if (request.Reopen) History(job, ServiceJobAction.REOPENED, actorId, request.Note, now);
        History(job, ServiceJobAction.INVITED, actorId, request.Note, now);
        await db.SaveChangesAsync(ct);
        await WorkflowNotifications.AddForUserAsync(db, job.TechnicianId, "Lời mời công việc dịch vụ", $"Mở công việc dịch vụ #{job.Id} để xem lịch và phản hồi.", now, ct);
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
        if (job.Revision != expectedRevision || job.Status is not (ServiceJobStatus.ASSIGNED or ServiceJobStatus.ACCEPTED)) throw new ConflictException("Công việc dịch vụ đã thay đổi hoặc đã bắt đầu.");
        var workEnd = TechnicianCalendar.ActualWorkEnd(now, job.ScheduledAt, job.ScheduledEndAt);
        await TechnicianCalendar.EnsureFreeAsync(db, actorId, now, workEnd, null, job.Id, ct, now);
        if (job.VisitNumber > 1 && job.RentalDeviceAssignmentId.HasValue)
            await CheckFollowUpAssignmentAsync(job, ct);
        else if (job.VisitNumber > 1 && job.ElectronicAcceptance &&
            await db.ServicePlans.AnyAsync(p => p.JobId == id && p.RemovedAt != null && p.Status != ServicePlanStatus.APPLIED, ct))
            await ElectronicServiceReplacement.RequireScopeAsync(db, job, now, ct);
        else
            await ServiceJobRental.CheckInstalledEquipmentAsync(db, job, now, ct);
        job.Status = ServiceJobStatus.IN_PROGRESS; job.Revision++;
        History(job, ServiceJobAction.STARTED, actorId, "Đã bắt đầu công việc dịch vụ.", now);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
    }
    public async Task RespondAsync(int id, int actorId, ServiceJobResponseRequest request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actorId} FOR NO KEY UPDATE").ToArrayAsync(ct);
        var job = await LockAsync(id, ct);
        if (job.TechnicianId != actorId || !(await RolesAsync(actorId, ct)).Contains(RoleNames.Technician))
            throw new AccessDeniedException("Chỉ kỹ thuật viên được mời mới có thể phản hồi.");
        var now = clock.GetUtcNow();
        if (job.Status == ServiceJobStatus.INVITATION_EXPIRED)
            throw new ConflictException("Đã hết hạn phản hồi.");
        if (job.Status != ServiceJobStatus.PENDING_ACCEPTANCE || job.Revision != request.ExpectedRevision)
            throw new ConflictException("Lời mời đã thay đổi. Vui lòng tải lại.");
        string? conflict = null;
        if (request.Accept == true && job.ResponseDeadlineAt > now)
        {
            await TechnicianCalendar.LockEmployeeAsync(db, actorId, ct);
            now = clock.GetUtcNow();
            if (job.ResponseDeadlineAt > now)
                conflict = await TechnicianCalendar.ConflictAsync(db, actorId, job.DepartureAt!.Value, job.ScheduledEndAt,
                    null, id, ct, now, installationTrip: true, fieldAppointment: job.ScheduledAt);
            now = clock.GetUtcNow();
        }
        if (job.ResponseDeadlineAt <= now)
        {
            await ExpireAsync(job, now, ct);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            throw new ConflictException("Đã hết hạn phản hồi.");
        }
        if (request.Accept == true)
        {
            if (conflict is not null) throw new ConflictException(conflict);
            job.Status = ServiceJobStatus.ACCEPTED;
            History(job, ServiceJobAction.ACCEPTED, actorId, "Đã nhận công việc dịch vụ.", now);
        }
        else
        {
            job.Status = ServiceJobStatus.DECLINED;
            History(job, ServiceJobAction.DECLINED, actorId, request.Reason!, now);
            await NotifyDispatchAsync(job, "Kỹ thuật viên đã từ chối lời mời", now, ct);
        }
        job.Revision++;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task ExpireInvitationsAsync(DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var due = await db.ServiceJobs.FromSqlInterpolated($"""
            SELECT * FROM service_jobs WHERE status = 'PENDING_ACCEPTANCE' AND response_deadline_at <= {now}
            ORDER BY id LIMIT 100 FOR UPDATE SKIP LOCKED
            """).ToListAsync(ct);
        foreach (var job in due) await ExpireAsync(job, now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task ExpireAsync(ServiceJob job, DateTimeOffset now, CancellationToken ct)
    {
        var inviter = await db.Set<ServiceJobHistory>().Where(x => x.JobId == job.Id && x.Action == ServiceJobAction.INVITED)
            .OrderByDescending(x => x.Id).Select(x => x.UserId).FirstAsync(ct);
        job.Status = ServiceJobStatus.INVITATION_EXPIRED;
        job.Revision++;
        History(job, ServiceJobAction.INVITATION_EXPIRED, inviter, "Hệ thống ghi nhận lời mời hết hạn.", now);
        await NotifyDispatchAsync(job, "Đã hết hạn phản hồi", now, ct);
    }

    private Task NotifyDispatchAsync(ServiceJob job, string title, DateTimeOffset now, CancellationToken ct) =>
        WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, title,
            $"Công việc dịch vụ #{job.Id} cần phân công lại.", now, ct);

    private async Task CheckFollowUpAssignmentAsync(ServiceJob job, CancellationToken ct)
    {
        var farmId = await ServiceJobRental.ContractFor(db, job.Id).Select(c => c.FarmId).SingleAsync(ct);
        var successor = await db.ServiceDeviceReplacements.Where(r => r.JobId == job.Id)
            .OrderByDescending(r => r.Id).Select(r => (int?)r.NewAssignmentId).FirstOrDefaultAsync(ct);
        var assignment = successor ?? job.RentalDeviceAssignmentId;
        if (!await ReportableRentalEquipment.EligibleServiceAssignments(db, farmId).AnyAsync(a => a.Id == assignment, ct))
            throw new ConflictException("Thiết bị không còn được cấp theo hợp đồng.");
    }

    private async Task<ServiceJob> LockAsync(int id, CancellationToken ct) =>
        await db.ServiceJobs.FromSqlInterpolated($"SELECT * FROM service_jobs WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct)
        ?? throw new NotFoundException("Không tìm thấy công việc dịch vụ.");
    private static void History(ServiceJob job, ServiceJobAction action, int actor, string note, DateTimeOffset now) =>
        job.History.Add(new() { Action = action, UserId = actor, TechnicianId = job.TechnicianId, ScheduledAt = job.ScheduledAt, ScheduledEndAt = job.ScheduledEndAt, Note = note.Trim(), CreatedAt = now });
}
