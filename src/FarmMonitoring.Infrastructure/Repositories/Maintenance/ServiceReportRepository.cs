using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed class ServiceReportRepository(AppDbContext db, ServiceReplacementRepository replacements) : IServiceReportRepository
{
    public ServiceReportRepository(AppDbContext db) : this(db,new ServiceReplacementRepository(db)) { }
    public async Task<PagedResult<ServiceReportSummary>> ListAsync(int jobId, PageQuery query, CancellationToken ct)
    {
        var rows = db.ServiceReports.AsNoTracking().Where(x => x.JobId == jobId);
        var count = await rows.CountAsync(ct);
        return new(await rows.OrderByDescending(x => x.Revision).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new ServiceReportSummary(x.Id, x.Revision, x.TechnicianId, x.CreatedAt, x.Approved)).ToArrayAsync(ct), count, query.Page, query.PageSize);
    }
    public Task<ServiceReport?> GetAsync(int jobId, int id, CancellationToken ct) => db.ServiceReports.AsNoTracking().Include(x => x.Replacement).Include(x => x.Images).SingleOrDefaultAsync(x => x.Id == id && x.JobId == jobId, ct);
    public async Task<ServiceReport> SubmitAsync(int jobId, int actorId, ServiceReportRequest request, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var roles = await LockActorAsync(actorId, ct);
        var job = await LockJobAsync(jobId, ct);
        if (!roles.Contains(RoleNames.Technician) || job.TechnicianId != actorId) throw new AccessDeniedException("Cần quyền của kỹ thuật viên được phân công.");
        CheckRevision(job, request.ExpectedRevision);
        if (job.Status is not (ServiceJobStatus.IN_PROGRESS or ServiceJobStatus.REWORK)) throw new ConflictException("Bắt đầu công việc hoặc xử lý yêu cầu làm lại trước khi gửi báo cáo.");
        var plan = await db.ServicePlans.Where(x => x.JobId == jobId && x.Status != ServicePlanStatus.REJECTED && x.Status != ServicePlanStatus.APPLIED && x.Status != ServicePlanStatus.SUPERSEDED).SingleOrDefaultAsync(ct);
        if (plan is null || plan.Status != ServicePlanStatus.EXECUTED) throw new ConflictException("Cần thực hiện phương án dịch vụ đã duyệt trước khi nộp báo cáo.");
        if (job.ElectronicAcceptance)
        {
            if (request.ConnectivityPassed != true || request.OperationPassed != true)
                throw new BusinessRuleException("Kiểm tra kết nối và vận hành phải đạt trước khi gửi báo cáo điện tử.");
            if (plan.MaterialSerialId != null) await ElectronicServiceReplacement.ValidateAsync(db, job, plan, now, ct);
            else await ServiceJobRental.CheckInstalledEquipmentAsync(db, job, now, ct);
        }
        else PaperEvidence.Required(request.SignedHandover, "biên bản bàn giao");
        var report = new ServiceReport
        {
            SerialReplacementJson = plan.MaterialSerialId == null ? null : System.Text.Json.JsonSerializer.Serialize(new
            {
                plan.Id, plan.MaterialSerialId, plan.SpareCode, OldCode = await db.DeviceIncidents.Where(i => i.Id == job.IncidentId).Select(i => i.DeviceCode).SingleAsync(ct),
                plan.RemovedAt, plan.InstalledAt, plan.CheckedAt, plan.VerifiedById, plan.FieldVerification
            }, ElectronicRentalFlow.Json),
            Replacement = await db.ServiceDeviceReplacements.Where(x => x.JobId == jobId).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct),
            JobId = jobId, TechnicianId = actorId, CreatedAt = now,
            Revision = (await db.ServiceReports.Where(x => x.JobId == jobId).MaxAsync(x => (int?)x.Revision, ct) ?? 0) + 1,
            Cause = request.Cause.Trim(), Work = request.Work.Trim(), Components = request.Components.Trim(), Notes = request.Notes.Trim(),
            TestResults = request.TestResults.Trim(), ConnectivityPassed = request.ConnectivityPassed!.Value, OperationPassed = request.OperationPassed!.Value,
            Images = EvidenceImages.Decode(request.Images),
            PaperworkJson = job.ElectronicAcceptance ? null : System.Text.Json.JsonSerializer.Serialize(request.SignedHandover)
        };
        db.ServiceReports.Add(report); job.Status = ServiceJobStatus.REPORT_SUBMITTED; job.Revision++;
        History(job, ServiceJobAction.REPORT_SUBMITTED, actorId, $"Đã gửi báo cáo dịch vụ phiên bản {report.Revision}.", now);
        var contract = await ServiceJobRental.ContractFor(db, job.Id).SingleAsync(ct);
        await ServiceJobRental.NotifyOwnerAsync(db, contract, "Cần xác nhận hoạt động sau dịch vụ", $"Vui lòng xem phiên bản báo cáo mới nhất của công việc dịch vụ #{jobId}.", now, ct);
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Đã gửi báo cáo dịch vụ", $"Công việc dịch vụ #{jobId} chờ xác nhận hoạt động và xét duyệt.", now, ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return report;
    }
    public async Task DecideAsync(int jobId, int actorId, string action, ServiceReportDecisionRequest request, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db,ct);
        var roles = await LockActorAsync(actorId, ct);
        var job = await LockJobAsync(jobId, ct);
        var contract = await ServiceJobRental.ContractFor(db, job.Id).SingleAsync(ct);
        if (action is "confirm-operation" or "dispute-operation")
        {
            if (!roles.Contains(RoleNames.FarmOwner) || contract.OwnerId != actorId ||
                !await FarmAccessQuery.AssignedFarmIds(db, actorId).ContainsAsync(contract.FarmId, ct))
                throw new AccessDeniedException("Cần quyền của chủ nông trại liên kết.");
        }
        else if (!roles.Contains(RoleNames.FarmAdministrator)) throw new AccessDeniedException("Cần quyền quản trị viên.");
        var report = await db.ServiceReports.Where(x => x.JobId == jobId).OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);
        if (report is null || report.Id != request.ReportId) throw new ConflictException("Vui lòng xem phiên bản báo cáo mới nhất.");
        if (action == "approve" && report.SerialReplacementJson != null && job.Status == ServiceJobStatus.CLOSED &&
            report.Approved == true && report.ReviewedByUserId == actorId && report.ReviewNote == request.Note.Trim())
            return;
        CheckRevision(job, request.ExpectedRevision);
        if (action == "dispute-operation")
        {
            if (!job.ElectronicAcceptance || job.Status != ServiceJobStatus.REPORT_SUBMITTED)
                throw new ConflictException("Chỉ được phản ánh báo cáo điện tử mới nhất đang chờ nghiệm thu.");
            report.DisputedByUserId = actorId;
            report.DisputedAt = now;
            report.DisputeNote = request.Note.Trim();
            job.Status = ServiceJobStatus.REPORT_DISPUTED;
            await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Chủ hợp đồng phản ánh kết quả dịch vụ",
                $"Xem báo cáo #{report.Id} của công việc #{jobId} và ghi hướng xử lý.", now, ct);
        }
        else if (action == "confirm-operation")
        {
            if (job.Status != ServiceJobStatus.REPORT_SUBMITTED) throw new ConflictException("Báo cáo này không ở trạng thái chờ xác nhận hoạt động.");
            report.ConfirmedByUserId = actorId; report.ConfirmedAt = now; report.ConfirmationNote = request.Note.Trim();
            job.Status = ServiceJobStatus.OWNER_CONFIRMED;
            await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Đã xác nhận hoạt động sau dịch vụ", $"Công việc dịch vụ #{jobId} đã sẵn sàng để duyệt lần cuối.", now, ct);
        }
        else
        {
            if (action is not ("approve" or "return" or "resolve-dispute")) throw new BusinessRuleException("Quyết định dịch vụ không được hỗ trợ.");
            if (action == "resolve-dispute" && (!job.ElectronicAcceptance || job.Status != ServiceJobStatus.REPORT_DISPUTED || report.DisputedAt is null))
                throw new ConflictException("Báo cáo này không có phản ánh đang chờ xử lý.");
            if (action == "approve" && job.ElectronicAcceptance && (job.Status != ServiceJobStatus.OWNER_CONFIRMED || report.ConfirmedAt is null))
                throw new ConflictException("Chờ chủ hợp đồng xác nhận phiên bản báo cáo này.");
            if (action == "approve" && !job.ElectronicAcceptance && (job.Status != ServiceJobStatus.OWNER_CONFIRMED || report.PaperworkJson is null))
                throw new ConflictException("Cần xác nhận của chủ nông trại và biên bản bàn giao đã ký.");
            if (action == "return" && job.Status is not (ServiceJobStatus.REPORT_SUBMITTED or ServiceJobStatus.OWNER_CONFIRMED)) throw new ConflictException("Chỉ được trả lại báo cáo đã gửi.");
            if (action == "approve" && (!report.ConnectivityPassed || !report.OperationPassed)) throw new BusinessRuleException("Xử lý các hạng mục kiểm tra thiết bị không đạt trước khi duyệt.");
            if (action == "approve")
            {
                if (job.ElectronicAcceptance && !await db.ServicePlans.AnyAsync(p => p.JobId == jobId && p.Status == ServicePlanStatus.EXECUTED && p.MaterialSerialId != null, ct))
                    await ServiceJobRental.CheckInstalledEquipmentAsync(db, job, now, ct);
                await replacements.ApplyPendingAsync(jobId,actorId,now,ct);
                await ServiceMaterialRepository.OnJobChangedAsync(db, jobId, actorId, now, closing: true, ct);
                report.Replacement = await db.ServiceDeviceReplacements.Where(x => x.JobId == jobId).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
            }
            report.ReviewedByUserId = actorId; report.ReviewedAt = now; report.ReviewNote = request.Note.Trim(); report.Approved = action == "approve";
            job.Status = action == "approve" ? ServiceJobStatus.CLOSED : ServiceJobStatus.REWORK;
            if (job.Status == ServiceJobStatus.REWORK && await db.Set<ServiceVisit>().AnyAsync(v =>
                v.JobId == jobId && v.Number == job.VisitNumber && v.ReturnedAt != null, ct))
                job.Status = ServiceJobStatus.WAITING_FOLLOW_UP;
            if (action == "approve" && job.IncidentId is int incidentId)
                (await db.DeviceIncidents.SingleAsync(x => x.Id == incidentId, ct)).Status = DeviceIncidentStatus.RESOLVED;
            await WorkflowNotifications.AddForUserAsync(db, job.TechnicianId, action == "approve" ? "Đã đóng công việc dịch vụ" : "Cần làm lại công việc dịch vụ", $"Xem quyết định cho công việc dịch vụ #{jobId}.", now, ct);
            await ServiceJobRental.NotifyOwnerAsync(db, contract, "Kết quả xét duyệt dịch vụ", $"Xem quyết định cho công việc dịch vụ #{jobId}.", now, ct);
        }
        job.Revision++;
        History(job, action switch { "confirm-operation" => ServiceJobAction.OWNER_CONFIRMED, "dispute-operation" => ServiceJobAction.REPORT_DISPUTED,
            "approve" => ServiceJobAction.CLOSED, _ => ServiceJobAction.RETURNED },
            actorId, $"Báo cáo #{report.Id}: {request.Note.Trim()}", now);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
    }
    private async Task<string[]> LockActorAsync(int id, CancellationToken ct)
    {
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {id} FOR UPDATE").ToArrayAsync(ct);
        return await db.UserRoles.Where(x => x.UserId == id && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
    }
    private async Task<ServiceJob> LockJobAsync(int id, CancellationToken ct) => await db.ServiceJobs.FromSqlInterpolated($"SELECT * FROM service_jobs WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy công việc dịch vụ.");
    private static void CheckRevision(ServiceJob job, int revision)
    {
        if (job.Revision != revision) throw new ConflictException("Công việc đã thay đổi. Vui lòng tải lại phiên bản mới nhất.");
    }
    private static void History(ServiceJob job, ServiceJobAction action, int actorId, string note, DateTimeOffset now) =>
        job.History.Add(new() { Action = action, UserId = actorId, TechnicianId = job.TechnicianId, ScheduledAt = job.ScheduledAt, Note = note, CreatedAt = now });
}
