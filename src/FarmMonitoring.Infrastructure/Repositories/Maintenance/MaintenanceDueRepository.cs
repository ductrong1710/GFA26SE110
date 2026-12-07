using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed partial class MaintenanceScheduleRepository
{
    public Task<int[]> DueIdsAsync(int afterId, DateTimeOffset now, CancellationToken ct) => db.MaintenanceSchedules.AsNoTracking()
        .Where(x => x.Enabled && x.NextDueAt <= now && x.Id > afterId).OrderBy(x => x.Id).Take(50).Select(x => x.Id).ToArrayAsync(ct);

    public async Task<int> ProcessDueAsync(int id, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        var schedule = await db.MaintenanceSchedules.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (schedule is null || !schedule.Enabled || schedule.NextDueAt > now || schedule.Revision == int.MaxValue) return 0;
        if (schedule.ElectronicRentalZoneId is int zoneId)
        {
            var sent = await ProcessZoneReminderAsync(schedule, zoneId, now, ct);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return sent;
        }
        var candidates = db.RentalDeviceAssignments.Include(x => x.Contract).Where(x => x.ReturnedAt == null && x.Contract.Status != RentalStatus.ENDED);
        if (schedule.RentalDeviceAssignmentId is int original)
        {
            original = await CurrentAssignmentIdAsync(original, ct);
            candidates = candidates.Where(x => x.Id == original);
        }
        else candidates = candidates.Where(x => schedule.DeviceType == "SENSOR" && x.SensorNodeId != null ||
            schedule.DeviceType == "UAV" && x.UavId != null || schedule.DeviceType == "GATEWAY" && x.GatewayId != null);
        var assignments = await candidates.OrderBy(x => x.Id).ToArrayAsync(ct);
        var users = assignments.Select(x => x.Contract.OwnerId).Append(schedule.TechnicianId).Distinct().Order().ToArray();
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = ANY ({users}) ORDER BY id FOR NO KEY UPDATE").ToArrayAsync(ct);
        schedule = await LockAsync(id, schedule.Revision, ct);
        if (!await HasRole(schedule.TechnicianId, RoleNames.Technician, ct)) return 0;
        await TechnicianCalendar.LockEmployeeAsync(db, schedule.TechnicianId, ct);
        if (await db.Set<InstallationTrip>().AnyAsync(x => x.TechnicianId == schedule.TechnicianId &&
            x.DepartedAt != null && x.ReturnedAt == null, ct) ||
            await ConsultationRepository.EngineerVisits(db, schedule.TechnicianId)
                .AnyAsync(x => x.DepartedAt != null && x.ReturnedAt == null && x.WorkStatus != "COMPLETED", ct)) return 0;
        var eligible = new List<RentalDeviceAssignment>();
        foreach (var assignment in assignments)
        {
            if (await db.Farms.AnyAsync(x => x.Id == assignment.Contract.FarmId && x.IsActive, ct) &&
                await FarmAccessQuery.AssignedFarmIds(db, assignment.Contract.OwnerId).ContainsAsync(assignment.Contract.FarmId, ct)) eligible.Add(assignment);
        }
        if (eligible.Count == 0) return 0;
        var dueAt = schedule.NextDueAt;
        var created = 0;
        var appointment = now;
        foreach (var assignment in eligible)
        {
            if (await db.MaintenanceOccurrences.AnyAsync(x => x.ScheduleId == id && x.DueAt == dueAt && x.RentalDeviceAssignmentId == assignment.Id, ct)) continue;
            // Preserve the configured technician; place each automatic visit in a free slot.
            while (await TechnicianCalendar.ConflictAsync(db, schedule.TechnicianId, appointment, appointment.AddHours(2), null, null, ct, now) is { } conflict)
                appointment = conflict == TechnicianCalendar.FieldDayConflict
                    ? TechnicianCalendar.FieldDayStart(appointment).AddDays(1)
                    : appointment.AddMinutes(30);
            var job = new ServiceJob { RentalDeviceAssignmentId = assignment.Id, Type = ServiceJobType.MAINTENANCE,
                TechnicianId = schedule.TechnicianId, ScheduledAt = appointment, ScheduledEndAt = appointment.AddHours(2), CreatedAt = now };
            job.History.Add(new() { Action = ServiceJobAction.ASSIGNED, UserId = schedule.UpdatedById, TechnicianId = schedule.TechnicianId,
                ScheduledAt = appointment, ScheduledEndAt = appointment.AddHours(2), CreatedAt = now, Note = $"Automatically created from maintenance schedule #{id}: {schedule.Policy}" });
            db.ServiceJobs.Add(job); await db.SaveChangesAsync(ct);
            db.MaintenanceOccurrences.Add(new() { ScheduleId = id, DueAt = dueAt, RentalDeviceAssignmentId = assignment.Id,
                JobId = job.Id, Policy = schedule.Policy, CreatedAt = now });
            var message = $"Scheduled maintenance is due for device {assignment.Code}. Job #{job.Id}: {schedule.Policy}";
            foreach (var recipientId in new[] { schedule.TechnicianId, assignment.Contract.OwnerId }.Distinct())
                await WorkflowNotifications.AddForUserAsync(db, recipientId, "Maintenance due", message, now, ct);
            created++;
            appointment = TechnicianCalendar.FieldDayStart(appointment).AddDays(1);
        }
        schedule.NextDueAt = MaintenanceRecurrence.After(dueAt, schedule.IntervalDays, now);
        schedule.Revision++; schedule.UpdatedAt = now;
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return created;
    }

    private async Task<int> ProcessZoneReminderAsync(MaintenanceSchedule schedule, int zoneId, DateTimeOffset now, CancellationToken ct)
    {
        var zone = await db.Set<ElectronicRentalZone>().Include(x => x.Rental).ThenInclude(x => x.RentalContract)
            .SingleAsync(x => x.Id == zoneId, ct);
        var interval = schedule.IntervalMonths!.Value;
        var expansion = await db.Set<RentalZoneExpansion>().AnyAsync(x => x.ZoneId == zone.ZoneId && x.ActivatedAt != null, ct);
        bool InTerm(int value) => expansion ? ElectronicRentalRepository.CalendarMonths(zone.StartsAt, value) < zone.EndsAt : value < zone.Months;
        var month = interval;
        while (InTerm(month) && ElectronicRentalRepository.CalendarMonths(zone.StartsAt, month).AddDays(-7) < schedule.NextDueAt)
            month += interval;
        var sent = 0;
        for (; InTerm(month); month += interval)
        {
            var due = ElectronicRentalRepository.CalendarMonths(zone.StartsAt, month);
            if (due.AddDays(-7) > now) break;
            if (due <= now || zone.Rental.RentalContract is not { Status: RentalStatus.ACTIVE } contract) continue;
            if (await db.MaintenanceOccurrences.AnyAsync(x => x.ScheduleId == schedule.Id && x.DueAt == due, ct)) continue;
            db.MaintenanceOccurrences.Add(new MaintenanceOccurrence { ScheduleId = schedule.Id, DueAt = due,
                Policy = schedule.Policy, CreatedAt = now });
            var admins = await WorkflowNotifications.RecipientsForRoleAsync(db, RoleNames.FarmAdministrator, ct);
            var name = await db.Zones.Where(x => x.Id == zone.ZoneId).Select(x => x.Name).SingleAsync(ct);
            foreach (var recipient in admins.Append(contract.OwnerId).Distinct())
                db.Notifications.Add(new Notification { UserId = recipient, Channel = NotificationChannel.WEB, Status = NotificationStatus.UNREAD,
                    Subject = "Nhắc lịch bảo dưỡng thiết bị", Message = $"Khu vực {name} dự kiến bảo dưỡng ngày {due.AddHours(7):dd/MM/yyyy}.",
                    CreatedAt = now });
            sent++;
        }
        schedule.Enabled = InTerm(month);
        if (schedule.Enabled) schedule.NextDueAt = ElectronicRentalRepository.CalendarMonths(zone.StartsAt, month).AddDays(-7);
        schedule.Revision++;
        schedule.UpdatedAt = now;
        return sent;
    }
}
