using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using FarmMonitoring.Application.Features.TechnicalSupport;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed class InstallationReportRepository(AppDbContext db) : IInstallationReportRepository
{
    public async Task<PagedResult<ReportSummary>> ListAsync(int jobId, PageQuery query, CancellationToken ct)
    {
        var rows = db.InstallationReports.AsNoTracking().Where(x => x.JobId == jobId && x.FieldTripId == null);
        var count = await rows.CountAsync(ct);
        return new(await rows.OrderByDescending(x => x.Revision).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new ReportSummary(x.Id, x.Revision, x.TechnicianId, x.CreatedAt, x.Approved)).ToArrayAsync(ct), count, query.Page, query.PageSize);
    }
    public Task<InstallationReport?> GetAsync(int jobId, int id, CancellationToken ct) => db.InstallationReports.AsNoTracking().Include(x => x.Devices).Include(x => x.Images).AsSplitQuery().SingleOrDefaultAsync(x => x.Id == id && x.JobId == jobId && x.FieldTripId == null, ct);
    public async Task<InstallationReport> SubmitAsync(int jobId, int actorId, InstallationReportRequest request, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var roles = await LockActorAsync(actorId, ct);
        var job = await LockJobAsync(jobId, ct);
        if (!roles.Contains(RoleNames.Technician) || job.TechnicianId != actorId) throw new AccessDeniedException("Cần quyền của kỹ thuật viên được phân công.");
        CheckRevision(job, request.ExpectedRevision);
        if (job.Status is not (InstallationJobStatus.IN_PROGRESS or InstallationJobStatus.REWORK)) throw new ConflictException("Bắt đầu công việc hoặc xử lý yêu cầu làm lại trước khi gửi báo cáo.");
        if (request.Paperwork is null) throw new BusinessRuleException("Đính kèm hợp đồng giấy và biên bản bàn giao đã ký.");
        PaperEvidence.Installation(request.Paperwork);
        var completedAt = request.CompletedAt?.ToUniversalTime() ?? now;
        if (completedAt > now || completedAt < job.CreatedAt) throw new BusinessRuleException("Thời điểm hoàn tất phải từ lúc tạo công việc đến hiện tại.");
        var installation = await db.InstallationRequests.Include(x => x.Proposal).ThenInclude(x => x.Lines).SingleAsync(x => x.Id == job.InstallationRequestId, ct);
        if (installation.SurveyZoneLinksJson is not null || installation.RentalSupplementId.HasValue || installation.CropConversionEstimateId.HasValue) throw new ConflictException("Dùng báo cáo chuyến công tác cho nhiệm vụ này.");
        var lines = installation.Proposal.Lines;
        var allocated = await db.InstallationDeviceAllocations.Where(x => x.JobId == jobId && x.ReleasedAt == null).ToArrayAsync(ct);
        if (allocated.Length != request.Devices.Length || request.Devices.Any(d => !allocated.Any(a => a.ProposalLineId == d.ProposalLineId && a.SensorNodeId == d.SensorNodeId && a.UavId == d.UavId && a.GatewayId == d.GatewayId)))
            throw new BusinessRuleException("Báo cáo đúng các thiết bị quản trị viên đã cấp cho công việc này.");
        if (request.Devices.Any(d => lines.All(l => l.Id != d.ProposalLineId)) || lines.Any(l => request.Devices.Count(d => d.ProposalLineId == l.Id) != l.Quantity))
            throw new BusinessRuleException("Ghi nhận đủ số lượng từng thiết bị theo các dòng đề xuất của công việc này.");
        if (request.Devices.Select(d => (d.SensorNodeId, d.UavId, d.GatewayId)).Distinct().Count() != request.Devices.Length)
            throw new BusinessRuleException("Mỗi thiết bị thực tế chỉ được xuất hiện một lần trong báo cáo.");
        var sensors = request.Devices.Where(x => x.SensorNodeId.HasValue).Select(x => x.SensorNodeId!.Value).ToArray();
        var uavs = request.Devices.Where(x => x.UavId.HasValue).Select(x => x.UavId!.Value).ToArray();
        var gateways = request.Devices.Where(x => x.GatewayId.HasValue).Select(x => x.GatewayId!.Value).ToArray();
        if (await db.SensorNodes.CountAsync(x => sensors.Contains(x.Id) && x.IsActive && x.Zone.FarmId == installation.FarmId, ct) != sensors.Length ||
            await db.Uavs.CountAsync(x => uavs.Contains(x.Id) && x.IsActive, ct) != uavs.Length || await db.Gateways.CountAsync(x => gateways.Contains(x.Id) && x.IsActive, ct) != gateways.Length)
            throw new BusinessRuleException("Thiết bị phải đã đăng ký và đang hoạt động. Cảm biến phải thuộc nông trại này.");
        var report = new InstallationReport { Images = EvidenceImages.Decode(request.Images), JobId = jobId, TechnicianId = actorId, CreatedAt = now, Notes = request.Notes.Trim(), Issues = request.Issues?.Trim(),
            Revision = (await db.InstallationReports.Where(x => x.JobId == jobId).MaxAsync(x => (int?)x.Revision, ct) ?? 0) + 1,
            Devices = request.Devices.Select(d => new InstalledDeviceCheck { ProposalLineId = d.ProposalLineId, SensorNodeId = d.SensorNodeId, UavId = d.UavId, GatewayId = d.GatewayId,
                InstallationLocation = d.InstallationLocation.Trim(), AccessoriesChecked = d.AccessoriesChecked!.Value, ConnectivityPassed = d.ConnectivityPassed!.Value,
                OperationPassed = d.OperationPassed!.Value, TestResults = d.TestResults.Trim() }).ToList() };
        report.PaperworkJson = System.Text.Json.JsonSerializer.Serialize(request.Paperwork); report.CompletedAt = completedAt;
        db.InstallationReports.Add(report); job.Status = InstallationJobStatus.REPORT_SUBMITTED; job.Revision++;
        History(job, InstallationJobAction.REPORT_SUBMITTED, actorId, $"Đã gửi báo cáo lắp đặt phiên bản {report.Revision}.", now);
        await WorkflowNotifications.AddForUserAsync(db, installation.OwnerId, "Cần xác nhận bàn giao lắp đặt", $"Xem báo cáo mới nhất của công việc lắp đặt #{jobId}.", now, ct);
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Đã gửi báo cáo lắp đặt", $"Công việc lắp đặt #{jobId} có báo cáo chờ xác nhận bàn giao và xét duyệt.", now, ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return report;
    }
    public async Task DecideAsync(int jobId, int actorId, string action, ReportDecisionRequest request, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db,ct);
        var roles = await LockActorAsync(actorId, ct);
        var job = await LockJobAsync(jobId, ct);
        var installation = await db.InstallationRequests.SingleAsync(x => x.Id == job.InstallationRequestId, ct);
        if (installation.SurveyZoneLinksJson is not null || installation.RentalSupplementId.HasValue || installation.CropConversionEstimateId.HasValue) throw new ConflictException("Dùng chức năng duyệt kỹ thuật của báo cáo chuyến công tác.");
        if (action == "confirm-handover")
        {
            if (!roles.Contains(RoleNames.FarmOwner) || installation.OwnerId != actorId || !await FarmAccessQuery.AssignedFarmIds(db, actorId).ContainsAsync(installation.FarmId, ct))
                throw new AccessDeniedException("Cần quyền của chủ nông trại liên kết.");
        }
        else if (!roles.Contains(RoleNames.FarmAdministrator)) throw new AccessDeniedException("Cần quyền quản trị viên.");
        CheckRevision(job, request.ExpectedRevision);
        var report = await db.InstallationReports.Include(x => x.Devices).Where(x => x.JobId == jobId).OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);
        if (report is null || report.Id != request.ReportId) throw new ConflictException("Vui lòng xem phiên bản báo cáo mới nhất.");
        if (action == "confirm-handover")
        {
            if (job.Status != InstallationJobStatus.REPORT_SUBMITTED) throw new ConflictException("Báo cáo này không ở trạng thái chờ xác nhận bàn giao.");
            report.ConfirmedByUserId = actorId; report.ConfirmedAt = now; report.ConfirmationNote = request.Note.Trim();
            job.Status = InstallationJobStatus.OWNER_CONFIRMED;
            await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Đã xác nhận bàn giao lắp đặt", $"Công việc lắp đặt #{jobId} đã sẵn sàng để duyệt lần cuối.", now, ct);
        }
        else
        {
            if (action is not ("approve" or "return")) throw new BusinessRuleException("Quyết định lắp đặt không được hỗ trợ.");
            if (action == "approve" && (job.Status != InstallationJobStatus.OWNER_CONFIRMED || report.PaperworkJson is null)) throw new ConflictException("Cần xác nhận của chủ nông trại, hợp đồng và biên bản bàn giao đã ký.");
            if (action == "return" && job.Status is not (InstallationJobStatus.REPORT_SUBMITTED or InstallationJobStatus.OWNER_CONFIRMED)) throw new ConflictException("Chỉ được trả lại báo cáo đã gửi.");
            if (action == "approve" && report.Devices.Any(d => !d.AccessoriesChecked || !d.ConnectivityPassed || !d.OperationPassed)) throw new BusinessRuleException("Xử lý các hạng mục kiểm tra thiết bị không đạt trước khi duyệt.");
            report.ReviewedByUserId = actorId; report.ReviewedAt = now; report.ReviewNote = request.Note.Trim(); report.Approved = action == "approve";
            job.Status = action == "approve" ? InstallationJobStatus.APPROVED : InstallationJobStatus.REWORK;
            await WorkflowNotifications.AddForUserAsync(db, job.TechnicianId, action == "approve" ? "Đã duyệt lắp đặt" : "Cần làm lại công việc lắp đặt", $"Xem quyết định cho công việc lắp đặt #{jobId}.", now, ct);
            await WorkflowNotifications.AddForUserAsync(db, installation.OwnerId, "Kết quả xét duyệt lắp đặt", $"Xem quyết định cho công việc lắp đặt #{jobId}.", now, ct);
        }
        job.Revision++;
        History(job, action == "confirm-handover" ? InstallationJobAction.OWNER_CONFIRMED : action == "approve" ? InstallationJobAction.APPROVED : InstallationJobAction.RETURNED,
            actorId, $"Báo cáo #{report.Id}: {request.Note.Trim()}", now);
        await db.SaveChangesAsync(ct);
        if (action == "approve")
        {
            var months = await db.InstallationRequests.Where(x=>x.Id == job.InstallationRequestId).Select(x=>x.Proposal.RentalMonths).SingleAsync(ct);
            var start = OperationalRules.RentalStart(report.CompletedAt ?? report.CreatedAt);
            await new RentalRepository(db).CreateWithinAsync(jobId,actorId,new(start,start.AddMonths(months ?? throw new ConflictException("Cần thời hạn thuê của hợp đồng cũ.")),"Được tạo từ biên bản bàn giao giấy đã ký và được duyệt."),now,ct);
        }
        await transaction.CommitAsync(ct);
    }
    private async Task<string[]> LockActorAsync(int id, CancellationToken ct)
    {
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {id} FOR UPDATE").ToArrayAsync(ct);
        return await db.UserRoles.Where(x => x.UserId == id && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
    }
    private async Task<InstallationJob> LockJobAsync(int id, CancellationToken ct) => await db.InstallationJobs.FromSqlInterpolated($"SELECT * FROM installation_jobs WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy công việc lắp đặt.");
    private static void CheckRevision(InstallationJob job, int revision)
    {
        if (job.Revision != revision) throw new ConflictException("Công việc đã thay đổi. Vui lòng tải lại phiên bản mới nhất.");
    }
    private static void History(InstallationJob job, InstallationJobAction action, int actorId, string note, DateTimeOffset now) =>
        job.History.Add(new() { Action = action, UserId = actorId, TechnicianId = job.TechnicianId, ScheduledAt = job.ScheduledAt, Note = note, CreatedAt = now });
}
