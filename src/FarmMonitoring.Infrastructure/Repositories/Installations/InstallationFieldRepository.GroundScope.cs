using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using static FarmMonitoring.Domain.Entities.InstallationGroundTestLifecycle;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    private static GroundReadiness Block(string code) => new(false, false, [code], null);

    private async Task<GroundReadiness> GroundScopeAsync(Scope scope, int[] serials, CancellationToken ct)
    {
        var jobId = scope.Job.Id;
        var now = clock.GetUtcNow();
        var farm = scope.Request.FarmId;
        if (!scope.Technician || scope.Job.Status != InstallationJobStatus.IN_PROGRESS || scope.Expansion != null ||
            scope.Crop != null || scope.Request.RentalSupplementId != null)
            return Block("JOB_NOT_INSTALLING");
        if (!await db.UserFarms.AnyAsync(x => x.FarmId == farm && x.UserId == scope.Request.OwnerId, ct))
            return Block("FARM_SCOPE_CHANGED");
        var trip = await Trips.AsNoTracking().Where(t => t.JobId == jobId).OrderByDescending(t => t.Number).FirstOrDefaultAsync(ct);
        if (trip?.InstallationStartedAt == null || trip.InstallationCompletedAt != null || trip.TechnicianId != scope.Job.TechnicianId)
            return Block("TRIP_NOT_OPEN");
        var receivers = await GroundPiSetups().Where(s => s.StockSerial.Report.JobId == jobId && s.FarmId == farm)
            .Select(s => s.GatewayId).ToArrayAsync(ct);
        if (receivers.Length != 1 || receivers[0] is not int pi) return Block("GROUND_PI_REQUIRED");
        var gateway = await db.Gateways.FromSqlInterpolated($"SELECT * FROM gateways WHERE id = {pi} FOR SHARE")
            .AsNoTracking().SingleAsync(ct);
        if (gateway.UavId.HasValue || !gateway.IsActive) return Block("GROUND_PI_REQUIRED");
        if (!await db.GatewayCredentials.FromSqlInterpolated($"SELECT * FROM gateway_credentials WHERE gateway_id = {pi} FOR SHARE")
            .AnyAsync(k => k.IsActive && k.RevokedAt == null, ct)) return Block("PI_CREDENTIAL_REQUIRED");
        var reserved = FlightReservation.Active(db, now).Where(x => x.GatewayId == pi).Select(_ => 1);
        if (await db.Missions.Where(x => x.GatewayId == pi &&
                (x.Status == MissionStatus.SCHEDULED || x.Status == MissionStatus.RUNNING))
                .Select(_ => 1).Concat(reserved).AnyAsync(ct) ||
            await TestAttempts.FromSqlInterpolated($"""
                SELECT *, xmin FROM installation_test_attempts
                WHERE ("SnapshotJson"->>'gatewayId')::int = {pi} AND "State" IN ('Prepared','Flying','Syncing')
                """).AnyAsync(ct)) return Block("GATEWAY_BUSY");

        var blockers = new HashSet<string>();
        if (gateway.LastSeenAt is not DateTimeOffset seen || seen > now || seen <= now.AddMinutes(-2))
            blockers.Add("PI_HEARTBEAT_REQUIRED");
        var rows = await DeviceConfigurationRows(pi).AsNoTracking()
            .Include(x => x.SensorGatewaySetup).ThenInclude(x => x.StockSerial).ThenInclude(x => x.Device)
            .Where(x => x.JobId == jobId && x.Registration.UavGatewayId == pi &&
                serials.Contains(x.SensorGatewaySetup.StockSerialId)).OrderBy(x => x.SensorGatewaySetup.StockSerialId).ToArrayAsync(ct);
        if (rows.Length == 0 || !rows.Select(r => r.SensorGatewaySetup.StockSerialId).SequenceEqual(serials))
            return Block("TARGET_OUTSIDE_SCOPE");
        var targets = new List<GroundTarget>();
        foreach (var row in rows)
        {
            var cluster = ConfigurationView(row).Configuration;
            var board = row.SensorGatewaySetup;
            if (cluster.FarmId != farm || !await db.SensorNodes.AnyAsync(n =>
                n.Id == row.Registration.SensorNodeId && n.ZoneId == cluster.ZoneId && n.Zone.FarmId == farm, ct))
                return Block("ZONE_SCOPE_CHANGED");
            if (cluster.CommissioningScope != "GROUND_COMMISSIONING" || cluster.MountedUavId.HasValue ||
                !cluster.WiringValidated || cluster.SetupSensors is not { Length: > 0 } desired ||
                cluster.SensorGatewaySerialId != board.StockSerialId || cluster.SensorGatewaySerial != board.StockSerial.Device.DeviceCode ||
                board.GatewayId != row.Registration.SensorGatewayId || board.ZoneId != cluster.ZoneId ||
                !await ConfigurationCurrentAsync(row, now, ct)) return Block("CLUSTER_NOT_CURRENT");
            var reg = await db.GatewaySensorRegistrations.FromSqlInterpolated(
                $"SELECT * FROM gateway_sensor_registrations WHERE \"Id\" = {row.RegistrationId} FOR SHARE")
                .AsNoTracking().SingleOrDefaultAsync(ct);
            if (reg is null || reg.RevokedAt != null || reg.UavGatewayId != pi || reg.SensorGatewayId != board.GatewayId ||
                reg.SensorNodeId != row.Registration.SensorNodeId) return Block("REGISTRATION_CHANGED");
            var head = await ProvisioningRows(pi).AsNoTracking().SingleOrDefaultAsync(x =>
                x.JobId == jobId && x.SensorGatewaySetupId == board.Id, ct);
            if (head is null || head.SavedAt < row.SavedAt || !await ProvisioningCurrentAsync(head, pi, now, ct))
                return Block("FIRMWARE_NOT_CURRENT");
            var payload = Read<DynamicSensorPayload>(head.PayloadJson);
            var report = await InstalledReportAsync(board.GatewayId, ct);
            if (report is null || report.DemoMode || report.ManifestHash != payload.ManifestHash ||
                report.BoardType != payload.BoardType || report.FirmwareVersion != payload.FirmwareVersion)
                return Block("PHYSICAL_FIRMWARE_REQUIRED");
            if (payload.MeasurementSchemaVersion != 2 || payload.SensorNodeId != reg.SensorNodeId ||
                payload.SensorGatewayId != reg.SensorGatewayId || payload.SensorNodeCode != cluster.NodeCode ||
                payload.ZoneId != cluster.ZoneId || payload.FarmId != farm || payload.Sensors.Length != cluster.Sensors.Length ||
                !AutomaticWiring.SameIntent(desired, payload) ||
                DynamicSensorRules.Hash(DynamicSensorRules.Canonical(System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(head.PayloadJson))) != head.PayloadHash)
                return Block("FIRMWARE_MAPPING_CHANGED");
            if (report.LastReportedAt > now || report.LastReportedAt <= now.AddMinutes(-2)) blockers.Add("CAPABILITY_STALE");
            if (!row.UavGatewayAcknowledgedAt.HasValue) blockers.Add("PI_CLUSTER_ACK_REQUIRED");
            var ack = await db.Set<SensorProvisioningReceipt>().AsNoTracking().Where(x => x.ConfigurationId == head.Id)
                .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
            if (ack is not { Status: "APPLIED" } || ack.GatewayId != pi || ack.SensorGatewayId != reg.SensorGatewayId ||
                ack.SensorNodeId != reg.SensorNodeId || ack.Version != head.Version || ack.PayloadHash != head.PayloadHash)
                blockers.Add("FIRMWARE_APPLIED_REQUIRED");
            var setupIds = payload.Sensors.Select(s => s.SetupId).ToArray();
            var bound = await (from link in db.Set<InstallationChannelBinding>()
                join channel in db.SensorChannels on link.SensorChannelId equals channel.Id
                where setupIds.Contains(link.SetupId) && link.ReleasedAt == null && channel.IsActive &&
                    channel.SensorNodeId == reg.SensorNodeId
                orderby channel.Id
                select new { link.SetupId, Channel = new GroundChannel(channel.Id, channel.ChannelCode, channel.SensorType.Code) })
                .ToArrayAsync(ct);
            var bindingsBySetup = bound.ToLookup(x => x.SetupId, x => x.Channel);
            var sensors = new List<GroundSensor>();
            foreach (var sensor in payload.Sensors.OrderBy(x => x.SerialId))
            {
                var physical = cluster.Sensors.SingleOrDefault(s => s.SetupId == sensor.SetupId &&
                    s.SerialId == sensor.SerialId && s.Serial == sensor.Serial);
                if (physical is null || physical.Channels.Length != sensor.Channels.Count || sensor.Channels.Count == 0 ||
                    !sensor.Configuration.TryGetProperty("enabled", out var enabled) || enabled.ValueKind != System.Text.Json.JsonValueKind.True)
                    return Block("SENSOR_MAPPING_CHANGED");
                var bindings = bindingsBySetup[sensor.SetupId].ToArray();
                if (!InstallationGroundEvaluation.CoversDriver(sensor.DriverCode, bindings) ||
                    bindings.Length != physical.Channels.Length || bindings.Any(b =>
                    !physical.Channels.Any(p => p.ChannelCode == b.ChannelCode && SameCode(p.MeasurementCode, b.MeasurementCode)) ||
                    !sensor.Channels.Any(p => p.Value == b.ChannelCode && SameCode(p.Key, b.MeasurementCode))))
                    return Block("CHANNEL_MAPPING_CHANGED");
                sensors.Add(new(sensor.SetupId, sensor.SerialId, sensor.Serial, sensor.DriverId, sensor.DriverCode,
                    sensor.DriverVersion, sensor.SamplingIntervalMs, bindings));
            }
            targets.Add(new(cluster.ZoneId, board.StockSerialId, board.Id, reg.SensorGatewayId, reg.SensorNodeId,
                payload.SensorNodeCode, reg.Id, payload.BoardType, payload.FirmwareVersion, payload.ManifestHash,
                row.Id, row.Version, row.PayloadHash, head.Id, head.Version, head.PayloadHash, sensors.ToArray()));
        }
        return new(true, blockers.Count == 0, blockers.ToArray(), new(farm, pi, trip.Id, targets.ToArray()));
    }

    private static bool SameCode(string left, string right) => DeviceSetupRules.Measurement(left) == DeviceSetupRules.Measurement(right);
}
