using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static class TechnicianCalendar
{
    // Assignment writers lock the technician row before testing both job tables.
    public static async Task<bool> BusyAsync(AppDbContext db, int technicianId, DateTimeOffset start, DateTimeOffset end,
        int? installationId, int? serviceId, CancellationToken ct, DateTimeOffset? currentTime = null, bool installationTrip = false)
    {
        var buffer = installationTrip ? TimeSpan.Zero : OperationalRules.TravelBuffer;
        var lower = start - buffer;
        var upper = end + buffer;
        var now = currentTime ?? DateTimeOffset.UtcNow;
        return await db.Set<InstallationTrip>().AnyAsync(x => x.TechnicianId == technicianId && x.JobId != installationId &&
            x.DepartedAt != null && x.ReturnedAt == null && x.DepartedAt < end, ct) ||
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
    public static async Task EnsureFreeAsync(AppDbContext db, int technicianId, DateTimeOffset start, DateTimeOffset end,
        int? installationId, int? serviceId, CancellationToken ct, DateTimeOffset? now = null, bool installationTrip = false)
    {
        if (await BusyAsync(db, technicianId, start, end, installationId, serviceId, ct, now, installationTrip))
            throw new ConflictException(installationTrip
                ? "Kỹ thuật viên có lịch trùng trong khoảng công tác lắp đặt dự kiến."
                : "Technician has an overlapping installation/service appointment.");
    }
}
