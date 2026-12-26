using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static class GatewayRedeployment
{
    // Re-evaluate at stock allocation and pickup. A later deployment invalidates the old approval.
    internal static IQueryable<RentalRetrievalItem> Candidates(AppDbContext db, DateTimeOffset now, bool approved)
    {
        var setups = db.Set<InstallationDeviceSetup>();
        return from item in db.Set<RentalRetrievalItem>()
               join work in db.Set<RentalZoneRetrieval>() on item.RetrievalId equals work.Id
               join gateway in db.Gateways on item.Setup.GatewayId equals gateway.Id
               join product in db.Set<InventoryDeviceType>() on item.Setup.StockSerial.Device.ProductId equals product.Id
               where work.Status == RentalRetrievalStatus.Completed && !item.Open &&
                   item.RedeploymentApprovedAt.HasValue == approved && item.Outcome == RentalRetrievalOutcome.Removed &&
                   item.Inspection == RentalRetrievalInspection.Available && item.InspectedAt != null &&
                   item.ReceivedAt != null && item.RemovedAt != null && item.StockMovementId != null &&
                   item.Setup.ReleasedAt != null && item.Setup.StockSerial.ReleasedAt != null &&
                   item.Setup.StockSerial.Device.Status == InventoryDeviceStatus.Available &&
                   gateway.IsActive && gateway.UavId == null && product.Active && product.DeploymentRole == gateway.GatewayType &&
                   gateway.SerialNumber == item.Setup.StockSerial.Device.DeviceCode &&
                   !db.Gateways.Any(g => g.Id != gateway.Id && g.SerialNumber != null &&
                       g.SerialNumber.Trim().ToUpper() == gateway.SerialNumber!.Trim().ToUpper()) &&
                   (gateway.GatewayType == GatewayTypes.Uav && db.GatewayCredentials.Any(k =>
                       k.GatewayId == gateway.Id && k.IsActive && k.RevokedAt == null) ||
                    gateway.GatewayType == GatewayTypes.Sensor && db.Set<InstallationGatewayConfiguration>().Any(c =>
                       c.SensorGatewaySetupId == item.SetupId && c.Registration.SensorGatewayId == gateway.Id &&
                       c.Registration.RevokedAt != null && !c.Registration.SensorNode.IsActive)) &&
                   (!db.GatewayCredentials.Any(k => k.GatewayId == gateway.Id) ||
                    db.GatewayCredentials.Any(k => k.GatewayId == gateway.Id && k.IsActive && k.RevokedAt == null)) &&
                   !setups.Any(s => (s.GatewayId == gateway.Id ||
                       s.StockSerial.InventoryDeviceId == item.Setup.StockSerial.InventoryDeviceId) &&
                       (s.ReleasedAt == null || s.Id > item.SetupId)) &&
                   !db.InstallationDeviceAllocations.Any(a => a.GatewayId == gateway.Id && a.ReleasedAt == null) &&
                   !db.GatewaySensorRegistrations.Any(r => (r.SensorGatewayId == gateway.Id || r.UavGatewayId == gateway.Id) &&
                       r.RevokedAt == null) &&
                   !db.OfflineCollectionGrants.Any(g => g.GatewayId == gateway.Id && g.RevokedAt == null && g.ExpiresAt > now) &&
                   !db.Set<InstallationGroundTestSession>().Any(t => t.GatewayId == gateway.Id && t.ClosedAt == null && t.ExpiresAt > now) &&
                   !db.Missions.Any(m => m.GatewayId == gateway.Id && (m.Status == MissionStatus.SCHEDULED || m.Status == MissionStatus.RUNNING))
               select item;
    }

    // Only the last released, approved assignment of this physical inventory item can be the source.
    internal static async Task<PreviousEnrollment?> PreviousEnrollmentAsync(AppDbContext db, int currentSetup, int board, int pi, CancellationToken ct)
    {
        var prior = await db.Set<InstallationGatewayConfiguration>().AsNoTracking().Where(c => c.Registration.SensorGatewayId == board &&
                c.SensorGatewaySetupId != currentSetup && c.SensorGatewaySetup.ReleasedAt != null)
            .OrderByDescending(c => c.Id).Select(c => new
            {
                c.Registration.UavGatewayId, c.Registration.RevokedAt, c.Registration.SensorNode.IsActive,
                Old = new PreviousEnrollment(c.Registration.SensorNodeId, c.Registration.SensorNode.DeviceCode,
                    c.Registration.SensorNode.Zone.FarmId, c.Registration.SensorNode.ZoneId),
                Approved = db.Set<RentalRetrievalItem>().Any(item => item.SetupId == c.SensorGatewaySetupId &&
                    item.RedeploymentApprovedAt != null && !item.Open && item.Outcome == RentalRetrievalOutcome.Removed &&
                    item.Inspection == RentalRetrievalInspection.Available && item.InspectedAt != null &&
                    item.ReceivedAt != null && item.RemovedAt != null && item.StockMovementId != null &&
                    item.Setup.GatewayId == board && item.Setup.StockSerial.ReleasedAt != null &&
                    db.Set<RentalZoneRetrieval>().Any(work => work.Id == item.RetrievalId && work.Status == RentalRetrievalStatus.Completed) &&
                    db.Set<InstallationDeviceSetup>().Any(s =>
                        s.Id == currentSetup && s.GatewayId == board && s.ReleasedAt == null &&
                        s.StockSerial.InventoryDeviceId == item.Setup.StockSerial.InventoryDeviceId))
            }).FirstOrDefaultAsync(ct);
        if (prior is null) return null;
        if (!prior.Approved || prior.IsActive || prior.RevokedAt is null || pi == board ||
            !await db.Gateways.AnyAsync(g => g.Id == pi && g.IsActive && g.GatewayType == GatewayTypes.Uav, ct))
            throw new ConflictException("Cần xác nhận tái cấp phát tại kho và chọn Raspberry Pi hợp lệ.");
        return prior.Old with { GatewayId = prior.UavGatewayId };
    }
}
