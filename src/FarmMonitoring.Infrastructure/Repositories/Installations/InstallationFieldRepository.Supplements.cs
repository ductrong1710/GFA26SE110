using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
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
        if (await TestAttempts.AnyAsync(row => row.InstallationJobId == jobId, ct))
        {
            var local = plan.AppointmentAt.ToOffset(TimeSpan.FromHours(7));
            var day = new DateTimeOffset(local.Date, local.Offset).ToUniversalTime();
            var end = day.AddDays(1);
            if (await Trips.AnyAsync(trip => trip.TechnicianId == technician && trip.DepartedAt >= day && trip.DepartedAt < end, ct) ||
                await db.InstallationJobs.AnyAsync(other => other.Id != jobId && other.TechnicianId == technician &&
                    other.TripStartAt != null && other.ScheduledAt >= day && other.ScheduledAt < end &&
                    other.Status != InstallationJobStatus.DECLINED && other.Status != InstallationJobStatus.ACCEPTANCE_EXPIRED, ct))
                throw new ConflictException("Kỹ thuật viên đã có chuyến lắp đặt tại hiện trường trong ngày.");
        }
        var missing = await Faults.Where(x => x.ReplacementStockSerialId == null &&
                Trips.Any(t => t.Id == x.TripId && t.JobId == jobId)).ToArrayAsync(ct);
        if (missing.Any(x => x.SupplementReservedAt == null))
            throw new ConflictException("Kho chưa giữ đủ thiết bị bổ sung.");
        await TechnicianCalendar.EnsureFreeAsync(db, job.TechnicianId, plan.EarliestDepartureAt, plan.ExpectedReturnAt,
            jobId, null, ct, now, true);
        Trips.Add(new InstallationTrip { JobId = jobId, TechnicianId = job.TechnicianId, Number = last.Number + 1, PlanJson = Write(plan) });
        job.TripPlanJson = Write(plan);
        job.ScheduledAt = plan.AppointmentAt;
        job.ScheduledEndAt = plan.ExpectedCompletionAt;
        job.TripStartAt = plan.EarliestDepartureAt;
        job.TripEndAt = plan.ExpectedReturnAt;
        job.Status = missing.Length == 0 ? InstallationJobStatus.READY_TO_TRAVEL : InstallationJobStatus.ACCEPTED;
        job.Revision++;
        await WorkflowNotifications.AddForUserAsync(db, job.TechnicianId, "Đã lên lịch lắp đặt bổ sung",
            $"Xem lịch chuyến bổ sung của nhiệm vụ #{jobId}.", now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task WarnOverrunsAsync(DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var active = await Trips.Include(x => x.Job).Where(x => x.DepartedAt != null && x.ReturnedAt == null &&
            x.Job.TripEndAt < now && !x.OverrunNotified).ToArrayAsync(ct);
        foreach (var trip in active)
        {
            var technician = trip.TechnicianId;
            var due = trip.Job.TripEndAt!.Value;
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
                                report.ProposedReturnVisitAt <= now && trip.Job.Status == InstallationJobStatus.WAITING_SUPPLEMENT &&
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
