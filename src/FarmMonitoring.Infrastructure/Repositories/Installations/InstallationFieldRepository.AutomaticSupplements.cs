using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Domain.Constants;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    // Every attempt owns its transaction. A failed allocation rolls back the trip and
    // every stock change together, without undoing the already approved field report.
    public async Task ProcessAutomaticSupplementsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var candidates = await db.InstallationReports.AsNoTracking()
            .Where(r => r.Approved == true && r.FieldComplete == false &&
                r.Job.Status == InstallationJobStatus.WAITING_SUPPLEMENT &&
                !db.InstallationReports.Any(later => later.JobId == r.JobId && later.Revision > r.Revision))
            .Select(r => new { r.JobId, r.FieldSnapshotJson }).ToArrayAsync(ct);
        foreach (var candidate in candidates)
        {
            var snapshot = Snapshot(candidate.FieldSnapshotJson);
            if (snapshot?.ReturnPlan is null || snapshot.ReturnCondition == "needsScheduling") continue;
            await TryProcessCommittedSupplementAsync(candidate.JobId, now, ct);
        }
    }

    private async Task TryProcessCommittedSupplementAsync(int jobId, DateTimeOffset now, CancellationToken ct)
    {
        // A report/return is durable even if the automatic step hits a transient failure.
        // The independent periodic worker retries; do not report that a saved approval failed.
        try { await TryAutomaticSupplementAsync(jobId, now, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Automatic supplemental installation retry required for job {JobId}", jobId);
        }
    }

    private async Task TryAutomaticSupplementAsync(int jobId, DateTimeOffset now, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var technician = await db.InstallationJobs.Where(j => j.Id == jobId).Select(j => j.TechnicianId).SingleAsync(ct);
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {technician} FOR NO KEY UPDATE").LoadAsync(ct);
        var job = await db.InstallationJobs.FromSqlInterpolated($"SELECT * FROM installation_jobs WHERE id = {jobId} FOR UPDATE").SingleAsync(ct);
        if (job.TechnicianId != technician || job.Status != InstallationJobStatus.WAITING_SUPPLEMENT) return;
        var report = await db.InstallationReports.Where(r => r.JobId == jobId)
            .OrderByDescending(r => r.Revision).FirstOrDefaultAsync(ct);
        var snapshot = Snapshot(report?.FieldSnapshotJson);
        if (report?.Approved != true || report.FieldComplete != false || snapshot?.ReturnPlan is not { } plan ||
            snapshot.Shortages is not { } shortages || snapshot.ReturnCondition == "needsScheduling") return;
        var last = await LatestTripAsync(jobId, ct);
        if (last.Id != report.FieldTripId || last.ReturnedAt is null) return;
        var request = await db.InstallationRequests.AsNoTracking().SingleAsync(r => r.Id == job.InstallationRequestId, ct);
        await TechnicianCalendar.LockEmployeeAsync(db, technician, ct);
        var typeIds = shortages.Where(s => s.Missing > 0).Select(s => s.TypeId).Distinct().ToArray();
        if (typeIds.Length > 0) await RentalStock.LockTypesAsync(db, typeIds, ct);
        var stockReason = await SupplementStockReasonAsync(jobId, request, shortages, ct);
        if (stockReason != null)
        {
            await SetSupplementConditionAsync(job, report, snapshot, "waitingStock", stockReason, now, ct);
            await tx.CommitAsync(ct);
            return;
        }
        var reason = plan.EarliestDepartureAt <= now ||
            TechnicianCalendar.FieldDayStart(plan.EarliestDepartureAt) <= TechnicianCalendar.FieldDayStart(last.ReturnedAt.Value)
                ? "Lịch dự kiến không còn đủ thời gian chuẩn bị hoặc trùng ngày về trụ sở."
                : await Mf01Calendar.ConflictAsync(db, technician, plan.EarliestDepartureAt, plan.ExpectedReturnAt,
                    jobId, null, ct, now, true, fieldAppointment: plan.AppointmentAt);
        if (reason is not null)
        {
            await SetSupplementConditionAsync(job, report, snapshot, "needsScheduling", reason, now, ct);
            await tx.CommitAsync(ct);
            return;
        }
        try { await InstallationJobRepository.ValidateTimeScopeAsync(db, request, plan, now, ct); }
        catch (ConflictException ex)
        {
            await SetSupplementConditionAsync(job, report, snapshot, "needsScheduling", ex.Message, now, ct);
            await tx.CommitAsync(ct);
            return;
        }
        await tx.CreateSavepointAsync("supplement", ct);
        try
        {
            Trips.Add(new InstallationTrip { JobId = jobId, TechnicianId = technician, Number = last.Number + 1,
                PlanJson = Write(plan), SupplementSourceReportId = report.Id });
            job.TripPlanJson = Write(plan);
            job.ScheduledAt = plan.AppointmentAt;
            job.ScheduledEndAt = plan.ExpectedCompletionAt;
            job.TripStartAt = plan.EarliestDepartureAt;
            job.TripEndAt = plan.ExpectedReturnAt;
            job.Status = typeIds.Length == 0 ? InstallationJobStatus.READY_TO_TRAVEL : InstallationJobStatus.ACCEPTED;
            job.Revision++;
            report.FieldSnapshotJson = Write(snapshot with { ReturnCondition = "confirmed", ReturnReason = null });
            await db.SaveChangesAsync(ct);
            if (typeIds.Length > 0)
                await new InstallationStockRepository(db, clock, farmRentalTesting)
                    .AllocateApprovedSupplementAsync(job, report.ReviewedByUserId!.Value, now, ct);
        }
        catch (ConflictException ex)
        {
            await tx.RollbackToSavepointAsync("supplement", ct);
            db.ChangeTracker.Clear();
            job = await db.InstallationJobs.SingleAsync(j => j.Id == jobId, ct);
            var reportId = report.Id;
            report = await db.InstallationReports.SingleAsync(r => r.Id == reportId, ct);
            await SetSupplementConditionAsync(job, report, snapshot, "waitingStock", ex.Message, now, ct);
            await tx.CommitAsync(ct);
            return;
        }
        var appointment = plan.AppointmentAt.ToOffset(TimeSpan.FromHours(7)).ToString("HH:mm dd/MM/yyyy");
        var message = $"Nhiệm vụ #{jobId}: lịch lắp đặt bổ sung đã chốt vào {appointment}.";
        await WorkflowNotifications.AddForUserAsync(db, technician, "Đã chốt lịch lắp đặt bổ sung",
            message + (typeIds.Length > 0 ? " Thiết bị đã cấp mã, cần xác nhận nhận thực tế ở kho." : ""), now, ct,
            navigationPath: $"/app/installation-jobs/{jobId}");
        await WorkflowNotifications.AddForUserAsync(db, request.OwnerId, "Đã chốt lịch lắp đặt bổ sung", message, now, ct,
            navigationPath: $"/app/installation-requests/{request.Id}?section=assignment");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task SetSupplementConditionAsync(InstallationJob job, InstallationReport report, ReportSnapshot snapshot,
        string condition, string reason, DateTimeOffset now, CancellationToken ct)
    {
        if (snapshot.ReturnCondition == condition && snapshot.ReturnReason == reason) return;
        report.FieldSnapshotJson = Write(snapshot with { ReturnCondition = condition, ReturnReason = reason });
        job.Revision++;
        var title = condition == "waitingStock" ? "Chờ bổ sung thiết bị" : "Cần hẹn lại lịch lắp đặt";
        var message = $"Nhiệm vụ #{job.Id}: {reason}" + (condition == "needsScheduling" ? " Hãy thống nhất giờ mới với khách hàng." : " Hệ thống sẽ kiểm tra lại tự động.");
        await WorkflowNotifications.AddForUserAsync(db, job.TechnicianId, title, message, now, ct, navigationPath: $"/app/installation-jobs/{job.Id}");
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, title, message, now, ct, $"/app/installation-jobs/{job.Id}");
        await db.SaveChangesAsync(ct);
    }
}
