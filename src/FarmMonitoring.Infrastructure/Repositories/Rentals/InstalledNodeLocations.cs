using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static class InstalledNodeLocations
{
    public static async Task PublishAsync(AppDbContext db, InstallationDeviceSetup[] accepted,
        SensorNode[] nodes, DateTimeOffset now, CancellationToken ct)
    {
        var nodeIds = nodes.Select(node => node.Id).ToArray();
        var registrations = (await db.GatewaySensorRegistrations.AsNoTracking()
            .Where(link => nodeIds.Contains(link.SensorNodeId) && link.RevokedAt == null &&
                link.SensorGateway.GatewayType == GatewayTypes.Sensor)
            .Select(link => new { link.SensorNodeId, link.SensorGatewayId }).ToArrayAsync(ct))
            .ToLookup(link => link.SensorNodeId, link => link.SensorGatewayId);
        var gateways = accepted.Where(setup => setup.GatewayId.HasValue).ToLookup(setup => setup.GatewayId!.Value);
        var sensors = accepted.Where(setup => setup.SensorNodeId.HasValue).ToLookup(setup => setup.SensorNodeId!.Value);
        foreach (var node in nodes)
        {
            var linkedGateways = registrations[node.Id].ToArray();
            var locations = linkedGateways.Length == 0
                ? sensors[node.Id].Where(setup => setup.ZoneId == node.ZoneId)
                : linkedGateways.SelectMany(id => gateways[id]).Where(setup => setup.ZoneId == node.ZoneId);
            var coordinates = locations.Where(setup => setup.Latitude.HasValue && setup.Longitude.HasValue)
                .Select(setup => (setup.Latitude, setup.Longitude)).Distinct().ToArray();
            if (coordinates.Length != 1) continue;
            (node.Latitude, node.Longitude) = coordinates[0];
            node.UpdatedAt = now;
        }
    }
}
