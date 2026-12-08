using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static class ServiceJobRental
{
    internal static IQueryable<RentalContract> ContractFor(AppDbContext db, int jobId) =>
        db.RentalContracts.AsNoTracking().Where(c => db.ServiceJobs.Any(job => job.Id == jobId &&
            (job.RentalDeviceAssignmentId != null ? job.RentalDeviceAssignment!.ContractId : job.Incident!.ElectronicRental!.RentalContractId) == c.Id));

    internal static Task<bool> IsCurrentOwnerAsync(AppDbContext db, int jobId, int actor, CancellationToken ct)
    {
        var farms = FarmAccessQuery.AssignedFarmIds(db, actor);
        return ContractFor(db, jobId).AnyAsync(c => c.OwnerId == actor && farms.Contains(c.FarmId), ct);
    }

    internal static async Task CheckInstalledEquipmentAsync(AppDbContext db, ServiceJob job, DateTimeOffset now, CancellationToken ct)
    {
        if (job.RentalDeviceAssignmentId is not null) return;
        var incident = await db.DeviceIncidents.AsNoTracking().SingleAsync(x => x.Id == job.IncidentId, ct);
        await ReportableRentalEquipment.RequireCurrentAsync(db, incident, now, ct);
    }

    internal static async Task NotifyOwnerAsync(AppDbContext db, RentalContract contract, string title, string message, DateTimeOffset now, CancellationToken ct)
    {
        if (await FarmAccessQuery.AssignedFarmIds(db, contract.OwnerId).ContainsAsync(contract.FarmId, ct))
            await WorkflowNotifications.AddForUserAsync(db, contract.OwnerId, title, message, now, ct);
    }
}
