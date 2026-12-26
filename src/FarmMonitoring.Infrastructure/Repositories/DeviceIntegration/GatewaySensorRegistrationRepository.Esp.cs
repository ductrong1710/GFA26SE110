using System.Text.Json;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class GatewaySensorRegistrationRepository
{
    public async Task<int> ObserveEspAsync(int gatewayId, EspObservation[] reports, CancellationToken ct)
    {
        // Lock only current links of the authenticated relay. A late report must not
        // update a revoked link or a new assignment of the same inventory serial.
        var bySource = reports.ToDictionary(x => x.SensorGatewayId);
        var sources = bySource.Keys.Order().ToArray();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var rows = await db.GatewaySensorRegistrations.FromSqlInterpolated($"""
            SELECT * FROM gateway_sensor_registrations
            WHERE "UavGatewayId" = {gatewayId} AND "SensorGatewayId" = ANY({sources})
              AND "RevokedAt" IS NULL ORDER BY "Id" FOR UPDATE
            """).AsTracking()
            .Where(r => r.UavGateway.IsActive && r.UavGateway.GatewayType == GatewayTypes.Uav &&
                (r.UavGateway.HardwareType == null || r.UavGateway.HardwareType == GatewayHardwareTypes.RaspberryPi) &&
                (r.SensorGateway.HardwareType == null || r.SensorGateway.HardwareType == GatewayHardwareTypes.Esp8266) &&
                r.SensorGateway.IsActive && r.SensorGateway.GatewayType == GatewayTypes.Sensor && r.SensorNode.IsActive)
            .Select(r => new { Link = r, r.SensorNode.DeviceCode, r.SensorNode.ZoneId, r.SensorNode.Zone.FarmId })
            .ToArrayAsync(ct);
        foreach (var row in rows)
        {
            var link = row.Link;
            var report = bySource[link.SensorGatewayId];
            // PostgreSQL timestamps have microsecond precision. Compare retries at that precision.
            var seenAt = report.SeenAt.AddTicks(-(report.SeenAt.Ticks % TimeSpan.TicksPerMicrosecond));
            if (row.DeviceCode != report.DeviceCode || row.FarmId != report.FarmId || row.ZoneId != report.ZoneId ||
                seenAt < link.RegisteredAt || seenAt <= link.EspLastSeenAt ||
                link.EspChipId != null && report.ChipId != null && link.EspChipId != report.ChipId) continue;
            link.EspLastSeenAt = seenAt;
            link.EspChipId ??= report.ChipId;
            link.EspFirmwareVersion = report.FirmwareVersion;
        }
        var changed = await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return changed;
    }

    public async Task<IReadOnlyList<EspRegistration>> ListEspAsync(int gatewayId, bool history, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await db.GatewaySensorRegistrations.AsNoTracking()
            .Where(r => r.UavGatewayId == gatewayId && r.UavGateway.GatewayType == GatewayTypes.Uav &&
                (r.UavGateway.HardwareType == null || r.UavGateway.HardwareType == GatewayHardwareTypes.RaspberryPi) &&
                (r.SensorGateway.HardwareType == null || r.SensorGateway.HardwareType == GatewayHardwareTypes.Esp8266) &&
                r.SensorGateway.GatewayType == GatewayTypes.Sensor && (r.RevokedAt != null) == history)
            .OrderByDescending(r => r.RevokedAt).ThenByDescending(r => r.RegisteredAt).ThenByDescending(r => r.Id)
            .Select(r => new
            {
                r.Id, r.SensorGatewayId, r.SensorGateway.Code, r.SensorGateway.Name, r.SensorGateway.HardwareType, r.SensorGateway.SerialNumber,
                r.SensorNodeId, r.SensorNode.DeviceCode, Farm = r.SensorNode.Zone.Farm.Name, Zone = r.SensorNode.Zone.Name,
                r.SensorNode.ZoneId, r.SensorNode.Zone.FarmId, r.RegisteredAt, r.RevokedAt,
                r.EspChipId, r.EspFirmwareVersion, r.EspLastSeenAt,
                Active = r.UavGateway.IsActive && r.SensorGateway.IsActive && r.SensorNode.IsActive,
                Hardware = db.GatewayDriverReports.Where(d => d.GatewayId == gatewayId &&
                    d.SourceGatewayId == r.SensorGatewayId && !d.DemoMode && d.LastReportedAt >= r.RegisteredAt &&
                    (!r.RevokedAt.HasValue || d.LastReportedAt <= r.RevokedAt))
                    .OrderByDescending(d => d.LastReportedAt).ThenByDescending(d => d.Id)
                    .Select(d => new { d.BoardType, d.FirmwareVersion }).FirstOrDefault(),
                Configuration = db.Set<InstallationGatewayConfiguration>()
                    .Where(c => c.RegistrationId == r.Id && (history || c.SupersededAt == null && c.HardwareInvalidatedAt == null))
                    .OrderByDescending(c => c.Id).Select(c => c.PayloadJson).FirstOrDefault(),
                Ground = db.Set<InstallationGroundTestRecord>().Where(m => m.RegistrationId == r.Id)
                    .Max(m => (DateTimeOffset?)m.ReceivedAt),
                Operational = db.SensorReadings.Where(m => m.GatewayId == gatewayId && m.HistoricalSensorNodeId == r.SensorNodeId &&
                    m.HistoricalFarmId == r.SensorNode.Zone.FarmId && m.HistoricalZoneId == r.SensorNode.ZoneId &&
                    m.Purpose == SensorReadingPurpose.Operational && m.CollectedAt >= r.RegisteredAt &&
                    (!r.RevokedAt.HasValue || m.CollectedAt <= r.RevokedAt)).Max(m => (DateTimeOffset?)m.ReceivedAt)
            }).ToArrayAsync(ct);

        var result = new List<EspRegistration>();
        foreach (var row in rows)
        {
            var config = ReadCluster(row.Configuration);
            if (config != null && (config.NodeCode != row.DeviceCode || config.FarmId != row.FarmId || config.ZoneId != row.ZoneId))
                config = null;
            var board = InstallationHardwareCatalog.Board(config?.SensorBoardCode)?.BoardType ?? row.Hardware?.BoardType ?? row.HardwareType;
            if (board != GatewayHardwareTypes.Esp8266 && (board != null || row.EspLastSeenAt is null)) continue;
            var sensors = (config?.Sensors ?? []).Select(s => new EspSensor(s.Serial,
                InstallationHardwareCatalog.Driver(s.DriverCode)?.Label ?? s.DriverCode ?? s.Sku, s.SignalPin)).ToArray();
            var status = history ? "REVOKED" : !row.EspLastSeenAt.HasValue ? "UNKNOWN" :
                GatewayPresence.Status(row.Active, row.EspLastSeenAt, now);
            result.Add(new(row.Id, gatewayId, row.SensorGatewayId, row.Code, row.Name, row.SerialNumber ?? config?.SensorGatewaySerial,
                row.SensorNodeId, row.DeviceCode, row.Farm, row.Zone, row.RegisteredAt, row.RevokedAt, status,
                row.EspLastSeenAt, row.EspChipId, row.EspFirmwareVersion ?? row.Hardware?.FirmwareVersion,
                row.Operational, row.Ground, sensors));
        }
        return result;
    }

    private static FieldClusterConfiguration? ReadCluster(string? payload)
    {
        if (payload is null) return null;
        try { return JsonSerializer.Deserialize<FieldClusterConfiguration>(payload, JsonSerializerOptions.Web); }
        catch (JsonException) { return null; } // A legacy snapshot cannot identify hardware or wiring.
    }
}
