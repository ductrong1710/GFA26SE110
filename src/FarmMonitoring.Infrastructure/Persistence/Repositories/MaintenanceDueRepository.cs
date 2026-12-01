using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed partial class MaintenanceScheduleRepository
{
    public Task<int[]> DueIdsAsync(int afterId, DateTimeOffset now, CancellationToken ct) => db.MaintenanceSchedules.AsNoTracking()
        .Where(x => x.Enabled && x.Id > afterId &&
            (!x.IsRentalManaged && x.NextDueAt <= now || x.IsRentalManaged && x.NextDueAt <= now.AddDays(RentalMaintenancePolicy.ReminderDays) &&
                db.RentalDeviceAssignments.Any(a => a.Id == x.RentalDeviceAssignmentId && a.Contract.Status == RentalStatus.ACTIVE &&
                    a.Contract.StartAt <= now && a.Contract.EndAt > now && x.NextDueAt <= a.Contract.EndAt)))
        .OrderBy(x => x.Id).Take(50).Select(x => x.Id).ToArrayAsync(ct);

    public async Task<int> ProcessDueAsync(int id, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await WorkflowTransaction.BeginAsync(db, ct);
        await FlightReservation.LockAsync(db, ct);
        var schedule = await db.MaintenanceSchedules.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (schedule is null || !schedule.Enabled || schedule.NextDueAt > now.AddDays(schedule.IsRentalManaged ? RentalMaintenancePolicy.ReminderDays : 0) || schedule.Revision == int.MaxValue) return 0;
        var candidates = db.RentalDeviceAssignments.Include(x => x.Contract).Where(x => x.ReturnedAt == null && x.Contract.Status != RentalStatus.ENDED);
        if (schedule.RentalDeviceAssignmentId is int original)
        {
            original = await CurrentAssignmentIdAsync(original, ct);
            candidates = candidates.Where(x => x.Id == original);
        }
        else candidates = candidates.Where(x => schedule.DeviceType == "SENSOR" && x.SensorNodeId != null ||
            schedule.DeviceType == "UAV" && x.UavId != null || schedule.DeviceType == "GATEWAY" && x.GatewayId != null);
        var assignments = await candidates.OrderBy(x => x.Id).ToArrayAsync(ct);
        if (schedule.IsRentalManaged) assignments = assignments.Where(x => x.Contract.Status == RentalStatus.ACTIVE &&
            x.Contract.StartAt <= now && x.Contract.EndAt > now && schedule.NextDueAt <= x.Contract.EndAt).ToArray();
        var users = assignments.Select(x => x.Contract.OwnerId).Distinct().Order().ToArray();
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = ANY ({users}) ORDER BY id FOR UPDATE").ToArrayAsync(ct);
        schedule = await LockAsync(id, schedule.Revision, ct);
        var eligible = new List<RentalDeviceAssignment>();
        foreach (var assignment in assignments)
        {
            if (await db.Farms.AnyAsync(x => x.Id == assignment.Contract.FarmId && x.IsActive, ct) &&
                await FarmAccessQuery.AssignedFarmIds(db, assignment.Contract.OwnerId).ContainsAsync(assignment.Contract.FarmId, ct)) eligible.Add(assignment);
        }
        if (eligible.Count == 0) return 0;
        var dueAt = schedule.NextDueAt;
        var created = 0;
        foreach (var assignment in eligible)
        {
            if (await db.MaintenanceOccurrences.AnyAsync(x => x.ScheduleId == id && x.DueAt == dueAt && x.RentalDeviceAssignmentId == assignment.Id, ct)) continue;
            var job = new ServiceJob { RentalDeviceAssignmentId = assignment.Id, Type = ServiceJobType.MAINTENANCE,
                Status = ServiceJobStatus.UNASSIGNED, CreatedAt = now };
            job.History.Add(new() { Action = ServiceJobAction.MAINTENANCE_GENERATED, UserId = schedule.UpdatedById,
                CreatedAt = now, Note = schedule.IsRentalManaged
                    ? $"Bảo trì theo hợp đồng #{assignment.ContractId}, ngày đến hạn {dueAt.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm} (giờ Việt Nam). Chờ quản trị viên phân công."
                    : $"Awaiting administrator assignment; maintenance schedule #{id}: {schedule.Policy}" });
            db.ServiceJobs.Add(job); await db.SaveChangesAsync(ct);
            db.MaintenanceOccurrences.Add(new() { ScheduleId = id, DueAt = dueAt, RentalDeviceAssignmentId = assignment.Id,
                JobId = job.Id, Policy = schedule.Policy, CreatedAt = now });
            var message = schedule.IsRentalManaged
                ? $"Thiết bị {assignment.Code}, hợp đồng #{assignment.ContractId}, đến hạn bảo trì lúc {dueAt.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm} (giờ Việt Nam). Công việc #{job.Id} đang chờ quản trị viên phân công kỹ thuật viên."
                : $"Scheduled maintenance is due for device {assignment.Code}. Job #{job.Id}: {schedule.Policy}";
            await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, schedule.IsRentalManaged ? "Bảo trì hợp đồng cần phân công" : "Maintenance awaiting assignment", message, now, ct);
            await WorkflowNotifications.AddForUserAsync(db, assignment.Contract.OwnerId, schedule.IsRentalManaged ? "Thông báo lịch bảo trì thiết bị" : "Maintenance due", message, now, ct);
            created++;
        }
        schedule.NextDueAt = schedule.IsRentalManaged
            ? RentalMaintenancePolicy.NextAfter(eligible[0].Contract.StartAt, dueAt > now ? dueAt : now)
            : MaintenanceRecurrence.After(dueAt, schedule.IntervalDays, now);
        schedule.Revision++; schedule.UpdatedAt = now;
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return created;
    }
}
