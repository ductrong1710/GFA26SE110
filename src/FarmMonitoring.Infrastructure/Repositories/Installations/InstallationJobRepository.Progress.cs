using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using State = FarmMonitoring.Domain.Entities.InstallationJobStatus;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationJobRepository
{
    // Keep unresolved custody visible even when a later trip or acceptance round has started.
    private IQueryable<InstallationStockSerial> OutstandingReturns() =>
        db.Set<InstallationStockSerial>().Where(s => s.ReportId != null &&
            s.Report.Status == InstallationStockReportStatus.Approved && s.ReleasedAt == null &&
            !db.Set<InstallationDeviceSetup>().Any(d => d.StockSerialId == s.Id && d.ReleasedAt == null) &&
            db.Set<InstallationTrip>().Any(t => t.JobId == s.Report.JobId && t.ReturnedAt != null &&
                (db.Set<InstallationDeviceFault>().Any(f => f.StockSerialId == s.Id && f.TripId == t.Id) ||
                 (s.Report.TripId == t.Id || s.Report.TripId == null && t.Number == 1) &&
                 s.Device.Status == InventoryDeviceStatus.Issued)));

    private async Task<InstallationProgress> ProgressAsync(InstallationJob job, string? supplementStatus, CancellationToken ct)
    {
        var request = job.InstallationRequest;
        var status = job.Status.CurrentStatus();
        var allocation = status == State.ACCEPTED ? await db.Set<InstallationStockReport>()
            .Where(r => r.JobId == job.Id).OrderByDescending(r => r.Version)
            .Select(r => (InstallationStockReportStatus?)r.Status).FirstOrDefaultAsync(ct) : null;
        var quantityPending = status == State.ACCEPTED && await db.Set<InstallationStockReport>()
            .AnyAsync(r => r.JobId == job.Id && r.Status == InstallationStockReportStatus.QuantityPending, ct);
        var (stage, actor, instruction) = status switch
        {
            State.PENDING_ACCEPTANCE => ("INTAKE", "KTV", "Phản hồi phân công trước hạn."),
            State.DECLINED or State.ACCEPTANCE_EXPIRED => ("INTAKE", "Admin", "Phân công lại kỹ thuật viên."),
            State.ACCEPTED when allocation == InstallationStockReportStatus.AllocationPending => ("PREPARATION", "Admin", "Duyệt yêu cầu cấp phát."),
            State.ACCEPTED when allocation == InstallationStockReportStatus.PickupBlocked => ("PREPARATION", "Admin", "Đối soát thiết bị tại kho."),
            State.ACCEPTED when allocation == InstallationStockReportStatus.Allocated => ("PREPARATION", "KTV", "Đối chiếu và xác nhận nhận thiết bị tại kho."),
            State.ACCEPTED when quantityPending => ("PREPARATION", "Admin", "Duyệt yêu cầu số lượng."),
            State.ACCEPTED => ("PREPARATION", "KTV", "Đối chiếu phương án và chuẩn bị thiết bị."),
            State.STOCK_REVIEW => ("PREPARATION", "Admin", "Kiểm tra serial và xác nhận bàn giao."),
            State.READY_TO_TRAVEL => ("TRAVEL", "KTV", "Kiểm tra lịch trước khi xuất phát."),
            State.TRAVELING => ("TRAVEL", "KTV", "Xác nhận đến trang trại kèm ảnh."),
            State.AT_FARM => ("TRAVEL", "KTV", "Kiểm tra điều kiện bắt đầu lắp đặt."),
            State.IN_PROGRESS => ("FIELD", "KTV", "Hoàn thành các mục thực địa và lập báo cáo."),
            State.REWORK => ("FIELD", "KTV", "Xem yêu cầu chỉnh sửa và gửi lại báo cáo."),
            State.WAITING_SUPPLEMENT when supplementStatus == "waitingReturn" => ("FIELD", "KTV", "Xác nhận đã về trụ sở."),
            State.WAITING_SUPPLEMENT when supplementStatus == "waitingStock" => ("FIELD", "Hệ thống", "Chờ đủ thiết bị, tự động kiểm tra lại lịch và cấp phát."),
            State.WAITING_SUPPLEMENT when supplementStatus == "needsScheduling" => ("FIELD", "KTV", "Liên hệ khách hàng để hẹn lại."),
            State.WAITING_SUPPLEMENT when supplementStatus != null => ("FIELD", "Hệ thống", "Đang xử lý kế hoạch lắp đặt bổ sung."),
            State.WAITING_SUPPLEMENT => ("FIELD", "Admin", "Kiểm tra phạm vi và lịch bổ sung."),
            State.REPORT_SUBMITTED or State.OWNER_CONFIRMED => ("HANDOVER", "Admin", "Duyệt báo cáo lắp đặt."),
            State.AWAITING_CUSTOMER_ACCEPTANCE => ("HANDOVER", "Khách hàng", "Xem kết quả và phản hồi nghiệm thu."),
            State.AWAITING_ACCEPTANCE_RESOLUTION => ("HANDOVER", "Admin", "Xử lý phản ánh nghiệm thu."),
            State.AWAITING_CONTRACT_CONFIRMATION => ("HANDOVER", "Khách hàng", "Xác nhận hợp đồng."),
            _ => ("HANDOVER", "Hệ thống", "Đối chiếu kết quả bàn giao và kích hoạt.")
        };
        string? acceptance = null;
        bool? contract = null, paid = null, activated = null;
        if (stage is "FIELD" or "HANDOVER")
        {
            acceptance = (await db.Set<InstallationAcceptance>().Where(a => a.JobId == job.Id)
                .OrderByDescending(a => a.Id).Select(a => (InstallationAcceptanceOutcome?)a.Outcome).FirstOrDefaultAsync(ct))?.ToString();
            var rental = await db.Set<ElectronicRental>().Where(r => r.RequestId == request.Id)
                .Select(r => new { Signed = r.Documents.OrderByDescending(d => d.Version).Select(d => d.AcceptedAt).FirstOrDefault(),
                    r.ActivatedAt, r.BalanceVerifiedAt, r.BalanceVnd }).SingleOrDefaultAsync(ct);
            if (rental != null)
            {
                contract = rental.Signed != null;
                paid = rental.BalanceVerifiedAt != null || rental.BalanceVnd == 0 && rental.ActivatedAt != null;
                activated = rental.ActivatedAt != null;
            }
            else if (request.RentalSupplementId != null)
            {
                var extra = await db.Set<RentalSupplement>().Where(s => s.Id == request.RentalSupplementId)
                    .Select(s => new { s.ActivatedAt, s.Status, Signed = s.FinalQuotes.OrderByDescending(q => q.Version)
                        .Select(q => q.AcceptedAt).FirstOrDefault() }).SingleAsync(ct);
                contract = extra.Signed != null;
                activated = extra.ActivatedAt != null;
                paid = activated == true || extra.Status == RentalSupplementStatus.Finalizing ? true : null;
            }
            else if (request.ProposalId != null)
            {
                var zone = await db.Set<RentalZoneExpansion>().Where(z => z.ProposalId == request.ProposalId)
                    .Select(z => new { z.Status, z.ActivatedAt, Signed = db.Set<RentalZoneExpansionQuote>()
                        .Where(q => q.ExpansionId == z.Id && q.Kind == ZoneExpansionQuoteKind.Final)
                        .OrderByDescending(q => q.Version).Select(q => q.AcceptedAt).FirstOrDefault() }).SingleOrDefaultAsync(ct);
                if (zone != null)
                {
                    contract = zone.Signed != null;
                    activated = zone.ActivatedAt != null;
                    paid = zone.Status == ZoneExpansionStatus.Paid || activated == true ? true : null;
                }
            }
            if (status == State.AWAITING_RENTAL_BALANCE && activated != true && paid != true)
                (actor, instruction) = ("Khách hàng", "Kiểm tra xác nhận hợp đồng và khoản thuê còn lại.");
        }
        return new(stage, actor, instruction, acceptance, contract, paid, activated,
            await OutstandingReturns().CountAsync(s => s.Report.JobId == job.Id, ct));
    }

    public async Task<PagedResult<InstallationTaskRow>> TasksAsync(int actorId, PageQuery query, CancellationToken ct)
    {
        if (!(await RolesAsync(actorId, ct)).Contains(RoleNames.FarmAdministrator))
            throw new AccessDeniedException("Cần quyền quản trị viên.");
        var requests = db.InstallationRequests.AsNoTracking();
        var jobs = db.InstallationJobs.AsNoTracking();
        var stock = db.Set<InstallationStockReport>();
        var returns = OutstandingReturns();
        var assign = requests.Where(r => r.Status == InstallationRequestStatus.APPROVED &&
            !jobs.Any(j => j.InstallationRequestId == r.Id) &&
            (r.SurveyZoneLinksJson == null || db.Set<RentalZoneExpansion>().Any(z => z.ProposalId == r.ProposalId) ||
             db.Set<ElectronicRental>().Any(e => e.RequestId == r.Id &&
                e.Documents.OrderByDescending(d => d.Version).Select(d => d.AcceptedAt).FirstOrDefault() != null)))
            .Select(r => new { Id = r.Id, Job = (int?)null, Action = "ASSIGN", Report = (int?)null });
        var waitingIds = await jobs.Where(j => j.Status == State.WAITING_SUPPLEMENT).Select(j => j.Id).ToArrayAsync(ct);
        var automaticIds = (await SupplementStatesAsync(db, waitingIds, ct)).Keys.ToArray();
        var decisions = jobs.Where(j => j.Status == State.DECLINED || j.Status == State.ACCEPTANCE_EXPIRED ||
            j.Status == State.WAITING_SUPPLEMENT && !automaticIds.Contains(j.Id) || j.Status == State.AWAITING_ACCEPTANCE_RESOLUTION ||
            j.Status == State.OWNER_CONFIRMED || j.Status == State.REPORT_SUBMITTED && j.AcceptanceDeadlineAt != null)
            .Select(j => new { Id = j.InstallationRequestId, Job = (int?)j.Id,
                Action = j.Status == State.WAITING_SUPPLEMENT ? "SCHEDULE" :
                    j.Status == State.AWAITING_ACCEPTANCE_RESOLUTION ? "DISPUTE" :
                    j.Status == State.DECLINED || j.Status == State.ACCEPTANCE_EXPIRED ? "REASSIGN" : "REVIEW",
                Report = db.InstallationReports.Where(r => r.JobId == j.Id && r.Approved == null)
                    .OrderByDescending(r => r.Revision).Select(r => (int?)r.Id).FirstOrDefault() });
        var warehouse = from r in stock
                        join j in jobs on r.JobId equals j.Id
                        where r.Status == InstallationStockReportStatus.AllocationPending || r.Status == InstallationStockReportStatus.PickupBlocked ||
                              r.Status == InstallationStockReportStatus.QuantityPending || r.Status == InstallationStockReportStatus.Pending
                        select new { Id = j.InstallationRequestId, Job = (int?)j.Id,
                            Action = r.Status == InstallationStockReportStatus.AllocationPending ? "ALLOCATE" :
                                r.Status == InstallationStockReportStatus.PickupBlocked ? "REPLACE" :
                                r.Status == InstallationStockReportStatus.QuantityPending ? "QUANTITY" : "ISSUE", Report = (int?)r.Id };
        var reconcile = jobs.Where(j => returns.Any(s => s.Report.JobId == j.Id))
            .Select(j => new { Id = j.InstallationRequestId, Job = (int?)j.Id, Action = "RETURN", Report = (int?)null });
        var tasks = assign.Concat(decisions).Concat(warehouse).Concat(reconcile);
        var total = await tasks.CountAsync(ct);
        var rows = await (from task in tasks
                          join r in requests on task.Id equals r.Id
                          join assigned in jobs on task.Job equals assigned.Id into groupJobs
                          from j in groupJobs.DefaultIfEmpty()
                          orderby task.Id, task.Action, task.Report
                          select new InstallationTaskRow(task.Id, task.Job, r.Farm.Name,
                              db.Users.Where(u => u.Id == j.TechnicianId).Select(u => u.FullName).FirstOrDefault(),
                              task.Action, task.Report))
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToArrayAsync(ct);
        return new(rows, total, query.Page, query.PageSize);
    }
}
