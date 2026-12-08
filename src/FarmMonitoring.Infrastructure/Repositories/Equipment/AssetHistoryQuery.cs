using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static class AssetHistoryQuery
{
    public static async Task<IReadOnlyList<AssetHistoryResponse>> ReadAsync(AppDbContext db, int id, string kind, CancellationToken ct)
    {
        var changes = await db.Set<AssetHistory>().AsNoTracking()
            .Where(x => kind == "sensor" ? x.SensorNodeId == id : kind == "uav" ? x.UavId == id : x.GatewayId == id)
            .Select(x => new AssetHistoryResponse("asset", x.Id, x.Action, x.ActorId, x.CreatedAt, x.Note, null)).ToListAsync(ct);
        var allocations = db.InstallationDeviceAllocations.AsNoTracking()
            .Where(x => kind == "sensor" ? x.SensorNodeId == id : kind == "uav" ? x.UavId == id : x.GatewayId == id);
        changes.AddRange(await allocations.Select(x => new AssetHistoryResponse("installation", x.Id, "ASSIGNED", x.AllocatedByUserId,
            x.AllocatedAt, "Công việc lắp đặt #" + x.JobId, null)).ToArrayAsync(ct));
        var assignments = db.RentalDeviceAssignments.AsNoTracking()
            .Where(x => kind == "sensor" ? x.SensorNodeId == id : kind == "uav" ? x.UavId == id : x.GatewayId == id);
        changes.AddRange(await db.Set<RentalHistory>().AsNoTracking().Where(x => assignments.Any(a => a.ContractId == x.ContractId))
            .Select(x => new AssetHistoryResponse("rental", x.Id, x.Action, x.UserId, x.CreatedAt, x.Note, x.Contract.FarmId)).ToArrayAsync(ct));
        changes.AddRange(await db.ServiceDeviceReplacements.AsNoTracking()
            .Where(x => assignments.Any(a => a.Id == x.OldAssignmentId || a.Id == x.NewAssignmentId))
            .Select(x => new AssetHistoryResponse("replacement", x.Id, "DEVICE_REPLACED", x.TechnicianId, x.CreatedAt,
                x.OldDeviceCode + " → " + x.NewDeviceCode + ": " + x.Note, x.OldAssignment.Contract.FarmId)).ToArrayAsync(ct));
        return changes.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).ToArray();
    }
}
