using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ServiceMaterialRepository
{
    public async Task<ServiceMaterialDetail> CancelAsync(int jobId, int id, int actor, CancelServiceMaterial request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await ServiceJobStaffAccess.GetAsync(db, actor, jobId, true, ct);
        var (header, _) = await CurrentAsync(jobId, id, ct);
        if (header.Status == ServiceMaterialStatus.Cancelled)
        {
            var previous = await db.Set<ServiceMaterialDisposition>().FindAsync([id], ct);
            if (header.Revision - 1 != request.ExpectedRevision || previous?.Kind != ServiceMaterialDispositionKind.ManualCancellation ||
                previous.ActorId != actor || previous.Reason != request.Reason)
                throw new ConflictException("Phiếu vật tư đã được hủy. Vui lòng tải lại phiếu.");
        }
        else
        {
            if (header.Status == ServiceMaterialStatus.Issued)
                throw new ConflictException("Phiếu đã xuất kho. Vui lòng đối soát thiết bị thực tế.");
            if (header.Revision != request.ExpectedRevision)
                throw new ConflictException("Phiếu vật tư đã thay đổi. Vui lòng tải lại phiếu.");
            var now = clock.GetUtcNow();
            await ReleaseSerialsAsync(db, [id], now, ct);
            RecordDisposition(db, header, ServiceMaterialDispositionKind.ManualCancellation, actor, now, request.Reason);
            await db.SaveChangesAsync(ct);
        }
        var detail = await DetailAsync(jobId, id, ct);
        await transaction.CommitAsync(ct);
        return detail;
    }

    // Assignment and closure already hold the same job row lock as selection and issue review.
    internal static async Task OnJobChangedAsync(AppDbContext db, int jobId, int actor, DateTimeOffset now, bool closing, CancellationToken ct)
    {
        var requests = await db.Set<ServiceMaterialRequest>()
            .Where(r => r.JobId == jobId && r.Status != ServiceMaterialStatus.Cancelled &&
                (closing || r.Status == ServiceMaterialStatus.IssuePending || r.Status == ServiceMaterialStatus.Issued) &&
                !db.Set<ServiceMaterialDisposition>().Any(d => d.RequestId == r.Id))
            .Select(r => new { Header = r, Version = db.Set<ServiceMaterialVersion>().Where(v => v.RequestId == r.Id).Max(v => v.Version) })
            .ToListAsync(ct);
        var release = requests.Where(r => r.Header.Status != ServiceMaterialStatus.Issued).Select(r => r.Header.Id).ToArray();
        if (release.Length > 0) await ReleaseSerialsAsync(db, release, now, ct);
        foreach (var row in requests)
        {
            if (row.Header.Status == ServiceMaterialStatus.Issued)
            {
                var reason = closing ? "Công việc đã đóng. Cần đối soát serial đã xuất."
                    : "Đã đổi kỹ thuật viên. Cần đối soát bàn giao serial đã xuất.";
                RecordDisposition(db, row.Header, ServiceMaterialDispositionKind.ReconciliationRequired, actor, now, reason);
            }
            else if (closing)
                RecordDisposition(db, row.Header, ServiceMaterialDispositionKind.JobClosedCancellation, actor, now,
                    "Công việc đã đóng. Hủy phiếu vật tư chưa xuất.");
            else
            {
                db.Add(new ServiceMaterialDecision { RequestId = row.Header.Id, Version = row.Version,
                    Stage = ServiceMaterialReviewStage.Issue, Approved = false, ReviewedById = actor, ReviewedAt = now,
                    Note = "Đã đổi kỹ thuật viên. Người mới phụ trách cần khai lại danh sách serial." });
                row.Header.Status = ServiceMaterialStatus.IssueReturned;
                row.Header.Revision++;
            }
        }
    }

    internal static async Task FinishVisitAsync(AppDbContext db, ServiceJob job, int actor, DateTimeOffset now, CancellationToken ct)
    {
        var open = await db.Set<ServiceMaterialRequest>().Where(r => r.JobId == job.Id && r.VisitNumber == job.VisitNumber &&
            r.Status != ServiceMaterialStatus.Issued && r.Status != ServiceMaterialStatus.Cancelled).ToArrayAsync(ct);
        if (open.Length == 0) return;
        await ReleaseSerialsAsync(db, open.Select(r => r.Id).ToArray(), now, ct);
        foreach (var request in open)
            RecordDisposition(db, request, ServiceMaterialDispositionKind.VisitEndedCancellation, actor, now,
                $"Đã kết thúc lượt {job.VisitNumber}. Hủy phần vật tư chưa xuất.");
    }

    private static Task<int> ReleaseSerialsAsync(AppDbContext db, int[] requestIds, DateTimeOffset now, CancellationToken ct) =>
        db.Set<ServiceMaterialSerial>().Where(s => requestIds.Contains(s.RequestId) && s.ReleasedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(s => s.ReleasedAt, now), ct);

    private static void RecordDisposition(AppDbContext db, ServiceMaterialRequest header, ServiceMaterialDispositionKind kind,
        int actor, DateTimeOffset now, string reason)
    {
        db.Add(new ServiceMaterialDisposition { RequestId = header.Id, Kind = kind, ActorId = actor, RecordedAt = now, Reason = reason });
        if (kind != ServiceMaterialDispositionKind.ReconciliationRequired) header.Status = ServiceMaterialStatus.Cancelled;
        header.Revision++;
    }
}
