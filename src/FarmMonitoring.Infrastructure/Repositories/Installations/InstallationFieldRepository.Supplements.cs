using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    public async Task ReturnSupplementScheduleAsync(int jobId, int actor, FieldDecision input, DateTimeOffset now, CancellationToken ct)
    {
        if (input.Accept || input.Reason?.Trim() is not { Length: > 0 and <= 2000 } reason)
            throw new FluentValidation.ValidationException("Nhập lý do cần thống nhất lại lịch quay lại.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        Require(scope, true, input.ExpectedRevision);
        var trip = await LatestTripAsync(jobId, ct);
        var report = await db.InstallationReports.Where(x => x.JobId == jobId && x.FieldTripId == trip.Id)
            .OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);
        if (scope.Job.Status != InstallationJobStatus.WAITING_SUPPLEMENT || report?.Id != input.ReportId ||
            report.Approved != true || report.FieldComplete != false || Snapshot(report.FieldSnapshotJson)?.Shortages is null)
            throw new ConflictException("Báo cáo này không còn chờ lập chuyến bổ sung.");
        var job = scope.Job;
        job.Status = InstallationJobStatus.REWORK;
        job.Revision++;
        job.History.Add(new InstallationJobHistory { UserId = actor, TechnicianId = job.TechnicianId,
            Action = InstallationJobAction.RETURNED, CreatedAt = now, ScheduledAt = job.ScheduledAt,
            ScheduledEndAt = job.ScheduledEndAt, Note = reason });
        await WorkflowNotifications.AddForUserAsync(db, job.TechnicianId, "Cần xác nhận lại lịch lắp đặt bổ sung", reason, now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task RequestSupplementsAsync(int jobId, DateTimeOffset now, CancellationToken ct)
    {
        var pending = await (from fault in Faults
                             join serial in db.Set<InstallationStockSerial>() on fault.StockSerialId equals serial.Id
                             where serial.Report.JobId == jobId && fault.ReplacementStockSerialId == null
                             select new { Fault = fault, serial.Device.ProductId }).ToArrayAsync(ct);
        var types = pending.Select(x => x.ProductId).Distinct().ToArray();
        if (types.Length == 0) return;
        await RentalStock.LockTypesAsync(db, types, ct);
        foreach (var row in pending) row.Fault.SupplementRequestedAt ??= now;
        await db.SaveChangesAsync(ct);
        await RentalStock.GrantInstallationSupplementsAsync(db, types, now, ct);
    }

    public async Task ScheduleAsync(int jobId, int actor, FieldSchedule input, DateTimeOffset now, CancellationToken ct)
    {
        var preview = await ScopeAsync(jobId, actor, false, ct);
        Require(preview, true, input.ExpectedRevision);
        var plan = await jobs.PreviewTripAsync(preview.Job.InstallationRequestId, actor, input.Trip, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var technician = preview.Job.TechnicianId;
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id IN ({technician}, {actor}) ORDER BY id FOR UPDATE").LoadAsync(ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        Require(scope, true, input.ExpectedRevision);
        var job = scope.Job;
        var last = await LatestTripAsync(jobId, ct);
        if (job.Status != InstallationJobStatus.WAITING_SUPPLEMENT || last.ReturnedAt is null || plan.EarliestDepartureAt <= now)
            throw new ConflictException("Cần báo cáo chưa hoàn thành đã xác nhận, chuyến trước đã về và lịch hẹn mới còn hiệu lực.");
        var approved = await db.InstallationReports.Where(x => x.FieldTripId == last.Id && x.JobId == jobId && x.Approved == true && x.FieldComplete == false)
            .OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);
        var scopeRows = Snapshot(approved?.FieldSnapshotJson)?.Shortages;
        if (scopeRows is not null && (approved!.ProposedReturnVisitAt is not { } agreedAt ||
            TestTimestamp(agreedAt) != TestTimestamp(plan.AppointmentAt)))
            throw new ConflictException("Giờ hẹn phải khớp báo cáo đã duyệt. Cần xác nhận lại lịch với KTV và khách hàng nếu giờ đã thay đổi.");
        if (scopeRows is not null || await TestAttempts.AnyAsync(row => row.InstallationJobId == jobId, ct))
            await TechnicianCalendar.EnsureCropWorkDayAsync(db, technician, plan.AppointmentAt, jobId, now, ct, retrievalWork: true);
        var missing = await Faults.Where(x => x.ReplacementStockSerialId == null &&
                Trips.Any(t => t.Id == x.TripId && t.JobId == jobId)).ToArrayAsync(ct);
        if (scopeRows is null && missing.Any(x => x.SupplementReservedAt == null))
            throw new ConflictException("Kho chưa giữ đủ thiết bị bổ sung.");
        await TechnicianCalendar.EnsureFreeAsync(db, job.TechnicianId, plan.EarliestDepartureAt, plan.ExpectedReturnAt,
            jobId, null, ct, now, true);
        if (scope.Crop is not null)
            await TechnicianCalendar.EnsureCropWorkDayAsync(db, job.TechnicianId, plan.AppointmentAt, jobId, now, ct);
        Trips.Add(new InstallationTrip { JobId = jobId, TechnicianId = job.TechnicianId, Number = last.Number + 1, PlanJson = Write(plan),
            SupplementSourceReportId = scopeRows is null ? null : approved!.Id });
        job.TripPlanJson = Write(plan);
        job.ScheduledAt = plan.AppointmentAt;
        job.ScheduledEndAt = plan.ExpectedCompletionAt;
        job.TripStartAt = plan.EarliestDepartureAt;
        job.TripEndAt = plan.ExpectedReturnAt;
        job.Status = (scopeRows?.All(x => x.Missing == 0) ?? missing.Length == 0)
            ? InstallationJobStatus.READY_TO_TRAVEL : InstallationJobStatus.ACCEPTED;
        job.Revision++;
        await WorkflowNotifications.AddForUserAsync(db, job.TechnicianId, "Đã lên lịch lắp đặt bổ sung",
            $"Xem lịch chuyến bổ sung của nhiệm vụ #{jobId}.", now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task RequireSupplementStockAsync(InstallationTrip trip, CancellationToken ct)
    {
        var report = await db.InstallationReports.Where(row => row.Id == trip.SupplementSourceReportId && row.Approved == true)
            .Select(row => row.FieldSnapshotJson).SingleOrDefaultAsync(ct);
        var scope = Snapshot(report)?.Shortages
            ?? throw new ConflictException("Chuyến bổ sung thiếu phạm vi thiết bị đã duyệt.");
        var issued = await ApprovedSerials(trip.JobId!.Value).Where(row => row.Report.TripId == trip.Id &&
                row.ProposalLineId != null && row.ReleasedAt == null && row.FieldUnavailableAt == null &&
                row.Device.Status == InventoryDeviceStatus.Issued)
            .GroupBy(row => new { Line = row.ProposalLineId!.Value, Type = row.Device.ProductId })
            .Select(group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(row => row.Key, row => row.Count, ct);
        if (scope.Any(line => line.Missing > 0 && issued.GetValueOrDefault(new { Line = line.LineId, Type = line.TypeId }) != line.Missing))
            throw new ConflictException("Chuyến bổ sung chưa có đủ serial đã duyệt xuất kho.");
    }

    public async Task WarnOverrunsAsync(DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var active = await Trips.Include(x => x.Job).Where(x => x.DepartedAt != null && x.ReturnedAt == null &&
            x.JobId != null && x.Job!.TripEndAt < now && !x.OverrunNotified).ToArrayAsync(ct);
        foreach (var trip in active)
        {
            var technician = trip.TechnicianId;
            var due = trip.Job!.TripEndAt!.Value;
            var installationConflict = await db.InstallationJobs.AnyAsync(x => x.Id != trip.JobId && x.TechnicianId == technician &&
                x.Status != InstallationJobStatus.DECLINED && x.Status != InstallationJobStatus.ACCEPTANCE_EXPIRED &&
                x.Status != InstallationJobStatus.APPROVED && x.Status != InstallationJobStatus.AWAITING_CUSTOMER_ACCEPTANCE &&
                (x.TripStartAt ?? x.ScheduledAt) >= due && (x.TripStartAt ?? x.ScheduledAt) <= now, ct);
            var serviceConflict = await db.ServiceJobs.AnyAsync(x => x.TechnicianId == technician && x.Status != ServiceJobStatus.CLOSED &&
                x.ScheduledAt >= due && x.ScheduledAt <= now, ct);
            if (!installationConflict && !serviceConflict) continue;
            var claimed = await Trips.Where(x => x.Id == trip.Id && x.ReturnedAt == null && !x.OverrunNotified)
                .ExecuteUpdateAsync(x => x.SetProperty(t => t.OverrunNotified, true), ct);
            if (claimed == 0) continue;
            var message = $"Nhiệm vụ #{trip.JobId} chưa về trụ sở và đã tới giờ công việc tiếp theo. Hãy kiểm tra và điều chỉnh lịch.";
            await WorkflowNotifications.AddForUserAsync(db, technician, "Công tác ảnh hưởng lịch làm việc", message, now, ct);
            await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Công tác ảnh hưởng lịch làm việc", message, now, ct);
        }
        var delays = await (from report in db.InstallationReports
                            join trip in Trips on report.FieldTripId equals (int?)trip.Id
                            where report.Approved == true && report.FieldComplete == false &&
                                report.ProposedReturnVisitAt <= now && trip.Job!.Status == InstallationJobStatus.WAITING_SUPPLEMENT &&
                                !trip.SupplementDelayNotified && Faults.Any(f => f.TripId == trip.Id && f.SupplementRequestedAt != null &&
                                    f.SupplementReservedAt == null && f.ReplacementStockSerialId == null)
                            select new { trip.Id, trip.TechnicianId, trip.JobId }).ToArrayAsync(ct);
        foreach (var trip in delays)
        {
            var claimed = await Trips.Where(x => x.Id == trip.Id && !x.SupplementDelayNotified)
                .ExecuteUpdateAsync(x => x.SetProperty(t => t.SupplementDelayNotified, true), ct);
            if (claimed == 0) continue;
            var message = $"Nhiệm vụ #{trip.JobId} chưa đủ thiết bị vào thời điểm dự kiến quay lại. Hãy điều chỉnh lịch với khách.";
            await WorkflowNotifications.AddForUserAsync(db, trip.TechnicianId, "Chưa đủ thiết bị bổ sung", message, now, ct);
            await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Chưa đủ thiết bị bổ sung", message, now, ct);
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
