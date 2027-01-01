using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static class TechnicianCalendar
{
    private static readonly TimeZoneInfo Vietnam = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
    internal const string FieldDayConflict = "Kỹ thuật viên đã có một công tác hiện trường trong ngày theo giờ Việt Nam.";

    internal static Task LockEmployeeAsync(AppDbContext db, int employeeId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(74611003, {employeeId})", ct);

    internal static DateTimeOffset ActualWorkEnd(DateTimeOffset startedAt, DateTimeOffset scheduledAt, DateTimeOffset scheduledEndAt) =>
        startedAt + (scheduledEndAt > scheduledAt ? scheduledEndAt - scheduledAt : TimeSpan.FromHours(2));

    public static async Task<string?> ConflictAsync(AppDbContext db, int technicianId, DateTimeOffset start, DateTimeOffset end,
        int? installationId, int? serviceId, CancellationToken ct, DateTimeOffset? currentTime = null,
        bool installationTrip = false, int? retrievalId = null, DateTimeOffset? fieldAppointment = null, bool includeConsultations = true)
    {
        start = start.ToUniversalTime();
        end = end.ToUniversalTime();
        var buffer = installationTrip ? TimeSpan.Zero : OperationalRules.TravelBuffer;
        var lower = start - buffer;
        var upper = end + buffer;
        var now = currentTime ?? DateTimeOffset.UtcNow;
        var day = FieldDayStart(fieldAppointment ?? start);
        var dayEnd = day.AddDays(1);
        var trips = db.Set<InstallationTrip>().Where(x => x.TechnicianId == technicianId);
        if (await db.ServiceJobs.AnyAsync(x => x.TechnicianId == technicianId && x.Id != serviceId && x.Status == ServiceJobStatus.RETURNING_TO_HQ, ct))
            return "Kỹ thuật viên còn chuyến dịch vụ đang về HQ.";
        if (await trips.AnyAsync(x =>
            (x.RentalRetrievalId != null ? x.RentalRetrievalId != retrievalId : x.JobId != installationId) &&
            x.DepartedAt != null && x.ReturnedAt == null, ct) ||
            includeConsultations && await ConsultationRepository.EngineerVisits(db, technicianId)
                .AnyAsync(x => x.DepartedAt != null && x.ReturnedAt == null && x.WorkStatus != "COMPLETED", ct))
            return "Kỹ thuật viên còn chuyến chưa xác nhận về HQ.";

        if (await PendingSupplementConflictAsync(db, technicianId, start, end, installationId, now, ct))
            return FieldDayConflict;
        var installations = ReservedInstallations(db, technicianId, now).Where(x => x.Id != installationId);
        var services = ReservedServices(db, now).Where(x => x.TechnicianId == technicianId && x.Id != serviceId);
        if (await db.Set<ServiceVisit>().AnyAsync(x => x.TechnicianId == technicianId &&
                x.ReturnedAt >= day && x.ScheduledAt < dayEnd, ct))
            return FieldDayConflict;
        if (await trips.AnyAsync(x => x.DepartedAt < dayEnd && x.ReturnedAt >= day, ct) ||
            await db.Set<InstallationJobHistory>().AnyAsync(x => x.TechnicianId == technicianId && x.JobId != installationId &&
                x.Action == InstallationJobAction.STARTED && x.CreatedAt >= day && x.CreatedAt < dayEnd, ct) ||
            await db.Set<ServiceJobHistory>().AnyAsync(x => x.TechnicianId == technicianId && x.JobId != serviceId &&
                x.Action == ServiceJobAction.STARTED && x.CreatedAt >= day && x.CreatedAt < dayEnd, ct) ||
            await installations.AnyAsync(x => x.ScheduledAt >= day && x.ScheduledAt < dayEnd, ct) ||
            await db.Set<RentalZoneRetrieval>().AnyAsync(x => x.Id != retrievalId && x.Trip.TechnicianId == technicianId &&
                x.Status == RentalRetrievalStatus.Scheduled && x.AppointmentAt >= day && x.AppointmentAt < dayEnd, ct) ||
            await services.AnyAsync(x => x.ScheduledAt >= day && x.ScheduledAt < dayEnd &&
                (x.Status != ServiceJobStatus.CLOSED || x.History.Any(h => h.Action == ServiceJobAction.STARTED)), ct) ||
            includeConsultations && await ConsultationRepository.EngineerVisits(db, technicianId).AnyAsync(x =>
                x.DepartedAt < dayEnd && (x.ReturnedAt ?? (x.WorkStatus == "COMPLETED" ? x.SurveyCompletedAt : null)) >= day, ct) ||
            includeConsultations && await ConsultationRepository.ReservedVisits(db, technicianId, now).AnyAsync(x =>
                x.ReturnedAt == null && x.WorkStatus != "COMPLETED" &&
                (x.ExpectedReturnAt ?? x.ProposedAt) >= day && (x.WorkStartAt ?? x.ProposedAt) < dayEnd, ct))
            return FieldDayConflict;

        var overlaps = await db.Set<RentalZoneRetrieval>().AnyAsync(x => x.Id != retrievalId && x.Trip.TechnicianId == technicianId &&
                x.Status == RentalRetrievalStatus.Scheduled && x.TripEndAt > start && x.TripStartAt < end, ct) ||
            await installations.AnyAsync(x => x.TripStartAt != null
                ? x.TripStartAt < end && x.TripEndAt > start
                : x.ScheduledAt < upper && (x.ScheduledEndAt > x.ScheduledAt ? x.ScheduledEndAt : x.ScheduledAt.AddHours(2)) > lower, ct) ||
            await services.AnyAsync(x => x.Status != ServiceJobStatus.CLOSED && (x.DepartureAt.HasValue
                ? x.DepartureAt < end && x.ScheduledEndAt > start
                : x.ScheduledAt < upper && (x.ScheduledEndAt > x.ScheduledAt ? x.ScheduledEndAt : x.ScheduledAt.AddHours(2)) > lower), ct) ||
            includeConsultations && await ConsultationRepository.ReservedVisits(db, technicianId, now).AnyAsync(x =>
                x.ReturnedAt == null && x.WorkStatus != "COMPLETED" &&
                (x.ExpectedReturnAt ?? x.ProposedAt) > start && (x.WorkStartAt ?? x.ProposedAt) < end, ct);
        return overlaps ? "Kỹ thuật viên có lịch trùng trong khoảng công tác dự kiến." : null;
    }

    internal static async Task<bool> PendingSupplementConflictAsync(AppDbContext db, int technicianId,
        DateTimeOffset start, DateTimeOffset end, int? installationId, DateTimeOffset now, CancellationToken ct)
    {
        var trips = db.Set<InstallationTrip>();
        var heldPlans = await db.InstallationReports.AsNoTracking()
            .Where(r => r.TechnicianId == technicianId && r.JobId != installationId && r.FieldComplete == false &&
                r.Approved != false && r.FieldSnapshotJson != null &&
                db.InstallationJobs.Any(j => j.Id == r.JobId && j.TechnicianId == technicianId &&
                    (j.Status == InstallationJobStatus.REPORT_SUBMITTED || j.Status == InstallationJobStatus.WAITING_SUPPLEMENT)) &&
                !db.InstallationReports.Any(later => later.JobId == r.JobId && later.Revision > r.Revision) &&
                !trips.Any(t => t.SupplementSourceReportId == r.Id))
            .Select(r => r.FieldSnapshotJson).ToArrayAsync(ct);
        var first = FieldDayStart(start);
        var after = FieldDayStart(end).AddDays(1);
        foreach (var json in heldPlans)
        {
            var snapshot = System.Text.Json.JsonSerializer.Deserialize<InstallationFieldRepository.ReportSnapshot>(json!,
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
            if (snapshot?.ReturnPlan is { } held && snapshot.ReturnCondition != "needsScheduling" &&
                held.EarliestDepartureAt > now && held.EarliestDepartureAt < after && held.ExpectedReturnAt >= first)
                return true;
        }
        return false;
    }

    internal static IQueryable<ServiceJob> ReservedServices(AppDbContext db, DateTimeOffset now) =>
        db.ServiceJobs.Where(x => x.Status != ServiceJobStatus.WAITING_FOLLOW_UP && x.Status != ServiceJobStatus.DECLINED && x.Status != ServiceJobStatus.INVITATION_EXPIRED &&
            (x.Status != ServiceJobStatus.PENDING_ACCEPTANCE || x.ResponseDeadlineAt > now));

    internal static IQueryable<InstallationJob> ReservedInstallations(AppDbContext db, int technicianId, DateTimeOffset now) =>
        db.InstallationJobs.Where(x => x.TechnicianId == technicianId &&
            x.Status != InstallationJobStatus.APPROVED && x.Status != InstallationJobStatus.DECLINED &&
            x.Status != InstallationJobStatus.ACCEPTANCE_EXPIRED &&
            (x.Status != InstallationJobStatus.PENDING_ACCEPTANCE || x.AcceptanceDeadlineAt > now) &&
            !db.Set<InstallationTrip>().Any(t => t.JobId == x.Id && t.ReturnedAt != null &&
                !db.Set<InstallationTrip>().Any(later => later.JobId == x.Id && later.Number > t.Number)));

    public static async Task EnsureFreeAsync(AppDbContext db, int technicianId, DateTimeOffset start, DateTimeOffset end,
        int? installationId, int? serviceId, CancellationToken ct, DateTimeOffset? now = null, bool installationTrip = false,
        DateTimeOffset? fieldAppointment = null, int? retrievalId = null)
    {
        await LockEmployeeAsync(db, technicianId, ct);
        if (await ConflictAsync(db, technicianId, start, end, installationId, serviceId, ct, now,
            installationTrip, retrievalId, fieldAppointment) is { } reason)
            throw new ConflictException(reason);
    }

    internal static DateTimeOffset FieldDayStart(DateTimeOffset time)
    {
        var date = TimeZoneInfo.ConvertTime(time, Vietnam).Date;
        return TimeZoneInfo.ConvertTimeToUtc(date, Vietnam);
    }
}
