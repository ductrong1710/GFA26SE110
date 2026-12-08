using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ServiceJobRepository
{
    private static ServiceVisit Snapshot(ServiceJob job) => new()
    {
        JobId = job.Id, Number = job.VisitNumber, TechnicianId = job.TechnicianId,
        DepartureAt = job.DepartureAt, ScheduledAt = job.ScheduledAt, ScheduledEndAt = job.ScheduledEndAt
    };

    public async Task<ServiceVisitView[]> VisitsAsync(int id, int actor, CancellationToken ct)
    {
        var scope = await ScopeAsync(actor, ct);
        var job = await scope.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (job == null)
        {
            if (await db.ServiceJobs.AnyAsync(x => x.Id == id, ct)) throw AccessDeniedException.OutsideScope();
            throw new NotFoundException("Không tìm thấy công việc dịch vụ.");
        }
        var roles = await RolesAsync(actor, ct);
        var staff = roles.Contains(RoleNames.FarmAdministrator) || roles.Contains(RoleNames.Technician) && job.TechnicianId == actor;
        var visits = await db.Set<ServiceVisit>().AsNoTracking().Where(v => v.JobId == id).OrderByDescending(v => v.Number).ToListAsync(ct);
        if (visits.All(v => v.Number != job.VisitNumber)) visits.Insert(0, Snapshot(job));
        var needs = await (from n in db.Set<ServiceVisitNeed>()
            join p in db.Set<InventoryDeviceType>() on n.ProductId equals p.Id
            where n.JobId == id orderby p.Title, p.Id
            select new { n.VisitNumber, Need = new ServiceVisitNeedView(p.Id, p.Sku, p.Title, n.Quantity) }).ToListAsync(ct);
        var items = staff ? await (from i in db.Set<ServiceVisitItem>()
            join d in db.Set<InventoryDevice>() on i.DeviceId equals d.Id
            join m in db.Set<StockMovement>() on i.ReceiptMovementId equals m.Id into received
            from m in received.DefaultIfEmpty()
            where i.JobId == id orderby d.DeviceCode
            select new { i.VisitNumber, Item = new ServiceVisitItemView(i.DeviceId, d.DeviceCode, i.IssueMovementId, i.Disposition,
                i.Note, i.ReceiptMovementId, i.ReceiptEvidence, m == null ? null : m.CreatedAt, m == null ? null : m.ActorId,
                m == null ? null : m.Status == InventoryDeviceStatus.Available ? "good" : "damaged") }).ToListAsync(ct) : [];
        var candidates = staff && visits[0].ReturnedAt == null ? await CandidatesAsync(job, ct) : [];
        return visits.Select(v => new ServiceVisitView(v.Number, v.TechnicianId, v.DepartureAt, v.ScheduledAt, v.ScheduledEndAt,
            v.StoppedAt, v.CompletedWork, v.RemainingWork, v.StopReason, v.MaterialsNeeded, v.ProposedAt, v.ReturnedAt,
            v.Number == job.VisitNumber && v.ReturnedAt == null ? candidates : items.Where(i => i.VisitNumber == v.Number)
                .Select(i => i.Item).ToArray(), needs.Where(n => n.VisitNumber == v.Number).Select(n => n.Need).ToArray())).ToArray();
    }

    private async Task<ServiceVisitItemView[]> CandidatesAsync(ServiceJob job, CancellationToken ct)
    {
        var issued = await (from m in db.Set<StockMovement>()
            join s in db.Set<ServiceMaterialSerial>() on m.ServiceMaterialSerialId equals s.Id
            join r in db.Set<ServiceMaterialRequest>() on s.RequestId equals r.Id
            where r.JobId == job.Id && r.VisitNumber == job.VisitNumber && m.Status == InventoryDeviceStatus.Issued
            orderby m.Device.DeviceCode
            select new ServiceVisitItemView(s.InventoryDeviceId, m.Device.DeviceCode, m.Id,
                db.ServicePlans.Any(p => p.JobId == job.Id && p.MaterialSerialId == s.Id && p.InstalledAt != null)
                    ? "installed" : "unused", "", null, null, null, null, null)).ToListAsync(ct);
        var removed = await (from incident in db.DeviceIncidents
            where incident.Id == job.IncidentId && incident.InstallationSetupId != null &&
                db.ServicePlans.Any(p => p.JobId == job.Id && p.RemovedAt != null) &&
                !db.Set<ServiceVisitItem>().Any(x => x.JobId == job.Id && x.IssueMovementId == null &&
                    x.DeviceId == incident.InstallationSetup!.StockSerial.InventoryDeviceId)
            select new ServiceVisitItemView(incident.InstallationSetup!.StockSerial.InventoryDeviceId, incident.DeviceCode!,
                null, "damaged", "", null, null, null, null, null)).SingleOrDefaultAsync(ct);
        if (removed != null) issued.Add(removed);
        return issued.ToArray();
    }

    private async Task<ServiceJob> StaffJobAsync(int id, int actor, bool admin, CancellationToken ct)
    {
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actor} FOR NO KEY UPDATE").ToArrayAsync(ct);
        var job = await LockAsync(id, ct);
        var roles = await RolesAsync(actor, ct);
        if (admin ? !roles.Contains(RoleNames.FarmAdministrator) : !roles.Contains(RoleNames.Technician) || job.TechnicianId != actor)
            throw new AccessDeniedException(admin ? "Chỉ quản trị viên được xác nhận thực nhận." : "Chỉ kỹ thuật viên phụ trách được kê khai lượt dịch vụ.");
        return job;
    }

    private static void CheckVisit(ServiceJob job, int number, int revision)
    {
        if (job.VisitNumber != number || job.Revision != revision)
            throw new ConflictException("Lượt hoặc công việc đã thay đổi. Vui lòng tải lại.");
    }

    public async Task ProgressAsync(int id, int number, int actor, ServiceVisitProgress request, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var job = await StaffJobAsync(id, actor, false, ct);
        var now = clock.GetUtcNow();
        // PostgreSQL stores timestamps at microsecond precision, including on a replay from a .NET client.
        var proposed = request.ProposedAt?.ToUniversalTime();
        if (proposed.HasValue) proposed = proposed.Value.AddTicks(-(proposed.Value.Ticks % 10));
        var needs = (request.Needs ?? []).OrderBy(n => n.ProductId).ToArray();
        var saved = await db.Set<ServiceVisit>().Include(v => v.Needs).SingleOrDefaultAsync(v => v.JobId == id && v.Number == number, ct);
        if (saved?.StoppedAt != null && saved.TechnicianId == actor && saved.CompletedWork == request.CompletedWork.Trim() &&
            saved.RemainingWork == request.RemainingWork.Trim() && saved.StopReason == request.StopReason.Trim() &&
            saved.MaterialsNeeded == (request.MaterialsNeeded?.Trim() ?? "") && saved.ProposedAt == proposed &&
            saved.Needs.OrderBy(n => n.ProductId).Select(n => new MaterialQuantity(n.ProductId, n.Quantity)).SequenceEqual(needs)) return;
        CheckVisit(job, number, request.ExpectedRevision);
        if (saved != null || job.Status is not (ServiceJobStatus.IN_PROGRESS or ServiceJobStatus.REWORK))
            throw new ConflictException("Chỉ ghi tiến độ cho lượt đang thực hiện.");
        if (request.ProposedAt <= now) throw new BusinessRuleException("Chọn thời điểm quay lại trong tương lai.");
        var visit = Snapshot(job);
        if (needs.Length > 0)
        {
            var types = await RentalStock.LockTypesAsync(db, needs.Select(n => n.ProductId).ToArray(), ct);
            if (types.Count != needs.Length || types.Any(p => !p.Active)) throw new BusinessRuleException("Chọn SKU còn hoạt động trong danh mục.");
            visit.Needs = needs.Select(n => new ServiceVisitNeed { ProductId = n.ProductId, Quantity = n.Quantity }).ToList();
        }
        visit.StoppedAt = now;
        visit.CompletedWork = request.CompletedWork.Trim();
        visit.RemainingWork = request.RemainingWork.Trim();
        visit.StopReason = request.StopReason.Trim();
        visit.MaterialsNeeded = request.MaterialsNeeded?.Trim() ?? "";
        visit.ProposedAt = proposed;
        db.Add(visit);
        job.Status = ServiceJobStatus.RETURNING_TO_HQ;
        job.Revision++;
        History(job, ServiceJobAction.VISIT_PROGRESS, actor, $"Đã ghi tiến độ lượt {number}. Còn việc cần xử lý.", now);
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Cần điều phối chuyến dịch vụ bổ sung",
            $"Công việc #{id}, lượt {number} đã ghi tiến độ.", now, ct);
        var contract = await ServiceJobRental.ContractFor(db, id).SingleOrDefaultAsync(ct);
        if (contract != null) await ServiceJobRental.NotifyOwnerAsync(db, contract, "Đã cập nhật tiến độ dịch vụ",
            $"Mở lượt {number} của công việc #{id} để xem kết quả và hạng mục còn lại.", now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task ReturnVisitAsync(int id, int number, int actor, ServiceVisitReturn request, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var job = await StaffJobAsync(id, actor, false, ct);
        var visit = await db.Set<ServiceVisit>().Include(v => v.Items).SingleOrDefaultAsync(v => v.JobId == id && v.Number == number, ct);
        var lines = request.Items.ToDictionary(i => i.DeviceId);
        if (visit?.ReturnedAt != null && visit.TechnicianId == actor && visit.Items.Count == lines.Count &&
            visit.Items.All(i => lines.TryGetValue(i.DeviceId, out var line) && line.Disposition == i.Disposition && (line.Note?.Trim() ?? "") == i.Note)) return;
        CheckVisit(job, number, request.ExpectedRevision);
        if (visit?.ReturnedAt != null || job.Status is not (ServiceJobStatus.RETURNING_TO_HQ or ServiceJobStatus.REPORT_SUBMITTED or
            ServiceJobStatus.OWNER_CONFIRMED or ServiceJobStatus.REPORT_DISPUTED or ServiceJobStatus.CLOSED))
            throw new ConflictException("Ghi tiến độ hoặc gửi báo cáo hoàn thành trước khi xác nhận về HQ.");
        var candidates = await CandidatesAsync(job, ct);
        if (candidates.Length != lines.Count || candidates.Any(c => !lines.TryGetValue(c.DeviceId, out var entry) ||
            c.Disposition == "installed" && entry.Disposition != "installed" ||
            c.Disposition != "installed" && entry.Disposition == "installed" && string.IsNullOrWhiteSpace(entry.Note) ||
            c.IssueMovementId == null && entry.Disposition is not ("missing" or "damaged")))
            throw new BusinessRuleException("Bảng kê chưa khớp serial đã xuất, đã lắp hoặc đã tháo của lượt này.");
        if (visit == null) { visit = Snapshot(job); db.Add(visit); }
        var now = clock.GetUtcNow();
        foreach (var c in candidates)
            visit.Items.Add(new() { DeviceId = c.DeviceId, IssueMovementId = c.IssueMovementId, Disposition = lines[c.DeviceId].Disposition,
                Note = lines[c.DeviceId].Note?.Trim() ?? "" });
        visit.ReturnedAt = now;
        if (visit.StoppedAt != null) job.Status = ServiceJobStatus.WAITING_FOLLOW_UP;
        await ServiceMaterialRepository.FinishVisitAsync(db, job, actor, now, ct);
        job.Revision++;
        History(job, ServiceJobAction.RETURNED_TO_HQ, actor, $"Đã về HQ, bảng kê lượt {number} có {lines.Count} serial.", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
