using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static class TechnicianCalendar
{
    // Assignment writers lock the technician row before testing both job tables.
    public static async Task<bool> BusyAsync(AppDbContext db, int technicianId, DateTimeOffset start, DateTimeOffset end,
        int? installationId, int? serviceId, CancellationToken ct, DateTimeOffset? currentTime = null,
        bool installationTrip = false, int? retrievalId = null, DateTimeOffset? fieldAppointment = null)
    {
        var buffer = installationTrip ? TimeSpan.Zero : OperationalRules.TravelBuffer;
        var lower = start - buffer;
        var upper = end + buffer;
        var now = currentTime ?? DateTimeOffset.UtcNow;
        var day = FieldDayStart(fieldAppointment ?? start);
        var dayEnd = day.AddDays(1);
        return await db.Set<InstallationTrip>().AnyAsync(x => x.TechnicianId == technicianId &&
            (x.RentalRetrievalId != null ? x.RentalRetrievalId != retrievalId : x.JobId != installationId) &&
            x.DepartedAt != null && x.ReturnedAt == null && x.DepartedAt < end, ct) ||
            await db.Set<RentalZoneRetrieval>().AnyAsync(x => x.Id != retrievalId && x.Trip.TechnicianId == technicianId &&
                x.Status == RentalRetrievalStatus.Scheduled && (x.TripEndAt > start && x.TripStartAt < end ||
                    x.AppointmentAt >= day && x.AppointmentAt < dayEnd), ct) ||
            await db.Set<InstallationTrip>().AnyAsync(x => x.TechnicianId == technicianId && x.RentalRetrievalId != null &&
                (x.RentalRetrievalId != retrievalId || x.ReturnedAt != null) && x.DepartedAt >= day && x.DepartedAt < dayEnd, ct) ||
            await db.InstallationJobs.AnyAsync(x => x.TechnicianId == technicianId && x.Id != installationId &&
            x.Status != InstallationJobStatus.APPROVED && x.Status != InstallationJobStatus.DECLINED &&
            x.Status != InstallationJobStatus.ACCEPTANCE_EXPIRED &&
            !db.Set<InstallationTrip>().Any(t => t.JobId == x.Id && t.ReturnedAt != null &&
                !db.Set<InstallationTrip>().Any(later => later.JobId == x.Id && later.Number > t.Number)) &&
            (x.Status != InstallationJobStatus.PENDING_ACCEPTANCE || x.AcceptanceDeadlineAt > now) &&
            (x.TripStartAt != null
                ? x.TripStartAt < end && x.TripEndAt > start
                : x.ScheduledAt < upper && (x.ScheduledEndAt > x.ScheduledAt ? x.ScheduledEndAt : x.ScheduledAt.AddHours(2)) > lower), ct) ||
            await db.ServiceJobs.AnyAsync(x => x.TechnicianId == technicianId && x.Id != serviceId &&
            x.Status != ServiceJobStatus.CLOSED && x.ScheduledAt < upper &&
            (x.ScheduledEndAt > x.ScheduledAt ? x.ScheduledEndAt : x.ScheduledAt.AddHours(2)) > lower, ct);
    }
    public static async Task EnsureCropWorkDayAsync(AppDbContext db, int technicianId, DateTimeOffset appointment,
        int? installationId, DateTimeOffset now, CancellationToken ct, int? retrievalId = null, bool retrievalWork = false)
    {
        var start = FieldDayStart(appointment);
        var end = start.AddDays(1);
        if (await db.Set<InstallationTrip>().AnyAsync(x => x.TechnicianId == technicianId &&
                (x.RentalRetrievalId == null || x.RentalRetrievalId != retrievalId || x.ReturnedAt != null) &&
                x.DepartedAt >= start && x.DepartedAt < end, ct) ||
            await db.Set<RentalZoneRetrieval>().AnyAsync(x => x.Id != retrievalId && x.Trip.TechnicianId == technicianId &&
                x.Status != RentalRetrievalStatus.Cancelled && x.AppointmentAt >= start && x.AppointmentAt < end, ct) ||
            await db.InstallationJobs.AnyAsync(x => x.TechnicianId == technicianId && x.Id != installationId &&
                (retrievalWork || x.TripStartAt != null) && x.ScheduledAt >= start && x.ScheduledAt < end &&
                x.Status != InstallationJobStatus.DECLINED && x.Status != InstallationJobStatus.ACCEPTANCE_EXPIRED &&
                (x.Status != InstallationJobStatus.PENDING_ACCEPTANCE || x.AcceptanceDeadlineAt > now), ct) ||
            await db.ServiceJobs.AnyAsync(x => x.TechnicianId == technicianId &&
                x.ScheduledAt >= start && x.ScheduledAt < end, ct))
            throw new ConflictException("Kỹ thuật viên đã có một công tác hiện trường trong ngày.");
    }

    public static async Task EnsureFreeAsync(AppDbContext db, int technicianId, DateTimeOffset start, DateTimeOffset end,
        int? installationId, int? serviceId, CancellationToken ct, DateTimeOffset? now = null, bool installationTrip = false,
        DateTimeOffset? fieldAppointment = null)
    {
        if (await BusyAsync(db, technicianId, start, end, installationId, serviceId, ct, now, installationTrip, fieldAppointment: fieldAppointment))
            throw new ConflictException(installationTrip
                ? "Kỹ thuật viên có lịch trùng trong khoảng công tác lắp đặt dự kiến."
                : "Technician has an overlapping installation/service appointment.");
    }

    private static DateTimeOffset FieldDayStart(DateTimeOffset time)
    {
        var local = time.ToOffset(TimeSpan.FromHours(7));
        return new DateTimeOffset(local.Date, local.Offset).ToUniversalTime();
    }
}
