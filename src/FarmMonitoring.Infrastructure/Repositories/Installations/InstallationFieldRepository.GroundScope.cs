using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    private static GroundReadiness Block(string code) => new(false, false, [code], null);

    private async Task<GroundReadiness> GroundScopeAsync(Scope scope, int[] serials, CancellationToken ct, bool previewOnly = false)
    {
        var jobId = scope.Job.Id;
        var now = clock.GetUtcNow();
        var farm = scope.Request.FarmId;
        if (!scope.Technician || scope.Job.Status != InstallationJobStatus.IN_PROGRESS || scope.Expansion != null ||
            scope.Crop != null || scope.Request.RentalSupplementId != null)
            return Block("JOB_NOT_INSTALLING");
        var latestTrip = Trips.Where(t => t.JobId == jobId).OrderByDescending(t => t.Number);
        var receivers = GroundPiSetups().Where(s => s.StockSerial.Report.JobId == jobId && s.FarmId == farm);
        var installation = await db.UserFarms.AsNoTracking()
            .Where(x => x.FarmId == farm && x.UserId == scope.Request.OwnerId)
            .Select(x => new
            {
                Trip = latestTrip.Select(t => new { t.Id, t.TechnicianId, t.InstallationStartedAt, t.InstallationCompletedAt })
                    .FirstOrDefault(),
                Receivers = (from setup in receivers
                             join piGateway in db.Gateways on setup.GatewayId equals piGateway.Id
                             select new
                             {
                                 piGateway.Id, piGateway.LastSeenAt,
                                 HasCredential = previewOnly && db.GatewayCredentials.Any(k =>
                                     k.GatewayId == piGateway.Id && k.IsActive && k.RevokedAt == null)
                             }).ToArray()
            }).FirstOrDefaultAsync(ct);
        if (installation is null) return Block("FARM_SCOPE_CHANGED");
        var trip = installation.Trip;
        if (trip?.InstallationStartedAt == null || trip.InstallationCompletedAt != null || trip.TechnicianId != scope.Job.TechnicianId)
            return Block("TRIP_NOT_OPEN");
        // GroundPiSetups already checks active status, serial, role and absence of a mounted UAV.
        if (installation.Receivers.Length != 1) return Block("GROUND_PI_REQUIRED");
        var receiver = installation.Receivers[0];
        var pi = receiver.Id;
        var lastSeen = receiver.LastSeenAt;
        var authorized = receiver.HasCredential;
        if (!previewOnly)
        {
            var gateway = await db.Gateways.FromSqlInterpolated($"SELECT * FROM gateways WHERE id = {pi} FOR SHARE")
                .AsNoTracking().SingleAsync(ct);
            if (gateway.UavId.HasValue || !gateway.IsActive) return Block("GROUND_PI_REQUIRED");
            lastSeen = gateway.LastSeenAt;
            authorized = await db.GatewayCredentials.FromSqlInterpolated($"SELECT * FROM gateway_credentials WHERE gateway_id = {pi} FOR SHARE")
                .AnyAsync(k => k.IsActive && k.RevokedAt == null, ct);
        }
        if (!authorized) return Block("PI_CREDENTIAL_REQUIRED");
        var reserved = FlightReservation.Active(db, now).Where(x => x.GatewayId == pi).Select(_ => 1);
        var activeTests = TestAttempts.FromSqlInterpolated($"""
                SELECT *, xmin FROM installation_test_attempts
                WHERE ("SnapshotJson"->>'gatewayId')::int = {pi} AND "State" IN ('Prepared','Flying','Syncing')
                """).Select(_ => 1);
        if (await db.Missions.Where(x => x.GatewayId == pi &&
                (x.Status == MissionStatus.SCHEDULED || x.Status == MissionStatus.RUNNING))
                .Select(_ => 1).Concat(reserved).Concat(activeTests).AnyAsync(ct)) return Block("GATEWAY_BUSY");

        var blockers = new HashSet<string>();
        if (lastSeen is not DateTimeOffset seen || seen > now || seen <= now.AddMinutes(-2))
            blockers.Add("PI_HEARTBEAT_REQUIRED");
        // Ground sessions use the same eligibility filter, but do not need the service plan,
        // installation paperwork, inventory device or gateway entities for every board.
        var rows = await EligibleConfigurations(pi).AsNoTracking().Include(x => x.Registration)
            .Where(x => x.JobId == jobId && x.Registration.UavGatewayId == pi &&
                serials.Contains(x.SensorGatewaySetup.StockSerialId)).OrderBy(x => x.SensorGatewaySetup.StockSerialId)
            .Select(x => new
            {
                Row = x, x.Job.TechnicianId, x.Job.InstallationRequest.FarmId, x.Registration.UavGateway.UavId,
                PiJobId = x.UavGatewaySetup.StockSerial.Report.JobId,
                Board = new { x.SensorGatewaySetup.Id, x.SensorGatewaySetup.StockSerialId,
                    x.SensorGatewaySetup.GatewayId, x.SensorGatewaySetup.ZoneId, x.SensorGatewaySetup.StockSerial.Device.DeviceCode },
                NodeZoneId = db.SensorNodes.Where(n => n.Id == x.Registration.SensorNodeId && n.Zone.FarmId == farm)
                    .Select(n => (int?)n.ZoneId).FirstOrDefault()
            }).ToArrayAsync(ct);
        if (rows.Length == 0 || !rows.Select(r => r.Board.StockSerialId).SequenceEqual(serials))
            return Block("TARGET_OUTSIDE_SCOPE");
        var targets = new List<GroundTarget>();
        foreach (var candidate in rows)
        {
            var row = candidate.Row;
            var cluster = Read<FieldClusterConfiguration>(row.PayloadJson);
            var board = candidate.Board;
            if (cluster.FarmId != farm || candidate.NodeZoneId != cluster.ZoneId)
                return Block("ZONE_SCOPE_CHANGED");
            if (cluster.CommissioningScope != "GROUND_COMMISSIONING" || cluster.MountedUavId.HasValue ||
                !cluster.WiringValidated || cluster.SetupSensors is not { Length: > 0 } desired ||
                cluster.SensorGatewaySerialId != board.StockSerialId || cluster.SensorGatewaySerial != board.DeviceCode ||
                board.GatewayId != row.Registration.SensorGatewayId || board.ZoneId != cluster.ZoneId ||
                row.HardwareInvalidatedAt.HasValue || candidate.FarmId != farm ||
                candidate.PiJobId != row.JobId && !await CanReuseGatewayAsync(scope.Request, pi, now, ct) ||
                !await ConfigurationMatchesAsync(row, cluster, candidate.UavId, candidate.FarmId, candidate.TechnicianId, null, ct)) return Block("CLUSTER_NOT_CURRENT");
            var reg = previewOnly ? row.Registration : await db.GatewaySensorRegistrations.FromSqlInterpolated(
                $"SELECT * FROM gateway_sensor_registrations WHERE \"Id\" = {row.RegistrationId} FOR SHARE")
                .AsNoTracking().SingleOrDefaultAsync(ct);
            if (reg is null || reg.RevokedAt != null || reg.UavGatewayId != pi || reg.SensorGatewayId != board.GatewayId ||
                reg.SensorNodeId != row.Registration.SensorNodeId) return Block("REGISTRATION_CHANGED");
            var head = await ProvisioningRows(pi).AsNoTracking().SingleOrDefaultAsync(x =>
                x.JobId == jobId && x.SensorGatewaySetupId == board.Id, ct);
            if (head is null || head.SavedAt < row.SavedAt || !await ProvisioningCurrentAsync(head, pi, now, ct,
                    previewOnly ? new GroundPreview(scope, row) : null))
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
                .OrderByDescending(x => x.Id)
                .Select(x => new { x.Status, x.GatewayId, x.SensorGatewayId, x.SensorNodeId, x.Version, x.PayloadHash })
                .FirstOrDefaultAsync(ct);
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
