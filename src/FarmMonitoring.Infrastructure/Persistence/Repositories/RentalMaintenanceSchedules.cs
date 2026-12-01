using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static class RentalMaintenanceSchedules
{
    // Caller holds the shared equipment lock and transaction. Root assignments remain stable after replacement.
    internal static async Task EnsureAsync(AppDbContext db, DateTimeOffset now, int batchSize, CancellationToken ct, int? contractId = null)
    {
        var roots = await db.RentalDeviceAssignments.Include(x => x.Contract)
            .Where(x => x.Contract.Status == RentalStatus.ACTIVE && x.Contract.EndAt > now &&
                (!contractId.HasValue || x.ContractId == contractId) &&
                !db.ServiceDeviceReplacements.Any(r => r.NewAssignmentId == x.Id) &&
                !db.MaintenanceSchedules.Any(s => s.IsRentalManaged && s.RentalDeviceAssignmentId == x.Id))
            .OrderBy(x => x.Id).Take(batchSize).ToArrayAsync(ct);
        foreach (var assignment in roots)
        {
            var actor = await db.InstallationDeviceAllocations.Where(x => x.Id == assignment.InstallationAllocationId)
                .Select(x => x.AllocatedByUserId).SingleAsync(ct);
            var next = RentalMaintenancePolicy.NextAfter(assignment.Contract.StartAt, now.AddTicks(-1));
            var schedule = new MaintenanceSchedule { RentalDeviceAssignmentId = assignment.Id, IsRentalManaged = true,
                Policy = RentalMaintenancePolicy.Description, IntervalDays = (int)(RentalMaintenancePolicy.NextAfter(assignment.Contract.StartAt, assignment.Contract.StartAt) - assignment.Contract.StartAt).TotalDays, NextDueAt = next,
                CreatedById = actor, UpdatedById = actor, CreatedAt = now, UpdatedAt = now };
            db.MaintenanceSchedules.Add(schedule);
            await db.SaveChangesAsync(ct);
            db.MaintenanceScheduleHistory.Add(new() { ScheduleId = schedule.Id, UserId = actor,
                Action = "RENTAL_AUTO_CREATED", SnapshotJson = JsonSerializer.Serialize(MaintenanceScheduleResponse.From(schedule)), CreatedAt = now });
        }
    }
}
