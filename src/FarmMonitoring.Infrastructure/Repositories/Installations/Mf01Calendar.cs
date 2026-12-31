using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

// MF01 occupies every Vietnam field day touched by the trip, even outside
// the appointment day. Other modules keep TechnicianCalendar's own policy.
internal static class Mf01Calendar
{
    internal static InstallationTripPlan Move(InstallationTripPlan saved, DateTimeOffset target, DateTimeOffset now)
    {
        var at = target.ToUniversalTime();
        if (saved.OutboundSeconds < 0 || saved.ReturnSeconds < 0 || saved.PreparationMinutes < 0 ||
            saved.InstallationMinutes <= 0 || at <= now || at.Year >= DateTime.MaxValue.Year ||
            at.UtcTicks / 10 == saved.AppointmentAt.UtcTicks / 10)
            throw new ConflictException("Chọn giờ hẹn khác trong tương lai với đủ dữ liệu tuyến đi về.");
        try
        {
            var latest = at.AddSeconds(-saved.OutboundSeconds);
            var earliest = latest.AddMinutes(-saved.PreparationMinutes);
            var completion = at.AddMinutes(saved.InstallationMinutes);
            if (earliest <= now) throw new ConflictException("Không còn đủ thời gian chuẩn bị và di chuyển.");
            return saved with { AppointmentAt = at, EarliestDepartureAt = earliest, LatestDepartureAt = latest,
                ExpectedCompletionAt = completion, ExpectedReturnAt = completion.AddSeconds(saved.ReturnSeconds) };
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new ConflictException("Kế hoạch vượt giới hạn thời gian.");
        }
    }

    internal static Mf01SchedulePlan View(InstallationTripPlan plan, int revision) =>
        new(revision, plan.EarliestDepartureAt, plan.LatestDepartureAt, plan.AppointmentAt, plan.ExpectedCompletionAt, plan.ExpectedReturnAt);

    internal static async Task<string?> ConflictAsync(AppDbContext db, int employee, DateTimeOffset start, DateTimeOffset end,
        int? installationId, int? serviceId, CancellationToken ct, DateTimeOffset now, bool installationTrip = false,
        int? retrievalId = null, DateTimeOffset? fieldAppointment = null, bool includeConsultations = true)
    {
        var reason = await TechnicianCalendar.ConflictAsync(db, employee, start, end, installationId, serviceId, ct, now,
            installationTrip, retrievalId, fieldAppointment, includeConsultations);
        if (reason != null) return reason;

        var first = TechnicianCalendar.FieldDayStart(start);
        var after = TechnicianCalendar.FieldDayStart(end).AddDays(1);
        if (await TechnicianCalendar.ReservedInstallations(db, employee, now)
                .AnyAsync(j => j.Id != installationId && (j.TripStartAt ?? j.ScheduledAt) < after &&
                    (j.TripEndAt ?? j.ScheduledEndAt) >= first, ct) ||
            await TechnicianCalendar.ReservedServices(db, now).AnyAsync(j => j.TechnicianId == employee &&
                j.Id != serviceId && (j.DepartureAt ?? j.ScheduledAt) < after && j.ScheduledEndAt >= first &&
                (j.Status != ServiceJobStatus.CLOSED || j.History.Any(h => h.Action == ServiceJobAction.STARTED)), ct) ||
            await db.Set<RentalZoneRetrieval>().AnyAsync(r => r.Id != retrievalId && r.Trip.TechnicianId == employee &&
                r.Status == RentalRetrievalStatus.Scheduled && r.TripStartAt < after && r.TripEndAt >= first, ct) ||
            await db.Set<InstallationTrip>().AnyAsync(t => t.TechnicianId == employee && t.DepartedAt < after && t.ReturnedAt >= first, ct) ||
            await db.Set<ServiceVisit>().AnyAsync(v => v.TechnicianId == employee && v.ScheduledAt < after && v.ReturnedAt >= first, ct) ||
            includeConsultations && (await ConsultationRepository.ReservedVisits(db, employee, now)
                .AnyAsync(p => p.ReturnedAt == null && p.WorkStatus != "COMPLETED" &&
                    (p.WorkStartAt ?? p.ProposedAt) < after && (p.ExpectedReturnAt ?? p.ProposedAt) >= first, ct) ||
                await ConsultationRepository.EngineerVisits(db, employee).AnyAsync(p => p.DepartedAt < after &&
                    (p.ReturnedAt ?? (p.WorkStatus == "COMPLETED" ? p.SurveyCompletedAt : null)) >= first, ct)))
            return TechnicianCalendar.FieldDayConflict;
        return null;
    }

    internal static async Task EnsureFreeAsync(AppDbContext db, int employee, DateTimeOffset start, DateTimeOffset end,
        int? installationId, int? serviceId, CancellationToken ct, DateTimeOffset now, bool installationTrip = false,
        DateTimeOffset? fieldAppointment = null, int? retrievalId = null)
    {
        await TechnicianCalendar.LockEmployeeAsync(db, employee, ct);
        if (await ConflictAsync(db, employee, start, end, installationId, serviceId, ct, now,
            installationTrip, retrievalId, fieldAppointment) is { } reason)
            throw new ConflictException(reason);
    }
}
