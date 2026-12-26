using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    private sealed record DynamicSetup(int Id, int StockSerialId, int? GatewayId, int? UavId, int? ZoneId,
        int? SensorNodeId, int ProductId, string DeviceCode);

    private sealed record DynamicRegistration(int SensorNodeId, int SensorGatewayId, int UavGatewayId,
        DateTimeOffset RegisteredAt, string NodeCode, string GatewayCode, int NodeZoneId, bool NodeActive,
        bool PiActive, string PiType);

    private sealed record DynamicContext(DynamicSetup GatewaySetup, DynamicRegistration? Registration,
        FirmwareReport? Report, DynamicSensorOption[] Options, string? BlockedReason);

    private async Task<DynamicContext> DynamicContextAsync(Scope scope, int serialId, DateTimeOffset now, CancellationToken ct)
    {
        var setups = await ConnectionSetups(scope.Request.FarmId).AsNoTracking()
            .Where(x => x.StockSerial.Report.JobId == scope.Job.Id)
            .Select(x => new DynamicSetup(x.Id, x.StockSerialId, x.GatewayId, x.UavId, x.ZoneId, x.SensorNodeId,
                x.StockSerial.Device.ProductId, x.StockSerial.Device.DeviceCode)).ToArrayAsync(ct);
        var gatewaySetup = setups.SingleOrDefault(x => x.StockSerialId == serialId && x.GatewayId != null)
            ?? throw new NotFoundException("Sensor Gateway serial không thuộc công việc hoặc đã thu hồi.");
        var gatewayId = gatewaySetup.GatewayId!.Value;
        if (!await db.Gateways.AnyAsync(x => x.Id == gatewayId && x.GatewayType == "SENSOR_GATEWAY" && x.IsActive, ct) ||
            gatewaySetup.ZoneId is null) throw new ConflictException("Sensor Gateway chưa có Zone hợp lệ.");
        var registration = await db.GatewaySensorRegistrations.AsNoTracking()
            .Where(x => x.SensorGatewayId == gatewayId && x.RevokedAt == null)
            .Select(x => new DynamicRegistration(x.SensorNodeId, x.SensorGatewayId, x.UavGatewayId, x.RegisteredAt,
                x.SensorNode.DeviceCode, x.SensorGateway.Code, x.SensorNode.ZoneId, x.SensorNode.IsActive,
                x.UavGateway.IsActive, x.UavGateway.GatewayType)).SingleOrDefaultAsync(ct);
        var identityValid = registration is { NodeActive: true, PiActive: true, PiType: "UAV_GATEWAY" } &&
            registration.NodeZoneId == gatewaySetup.ZoneId;
        var report = identityValid ? await LatestReportAsync(db.GatewayDriverReports
            .Where(x => x.SourceGatewayId == gatewayId && x.GatewayId == registration!.UavGatewayId &&
                (registration.NodeCode != $"MF01-SG-{gatewayId}-R{gatewaySetup.StockSerialId}" ||
                 x.LastReportedAt >= registration.RegisteredAt)), ct) : null;
        string? blocked = !identityValid ? "Chưa có liên kết Sensor Gateway/Node hợp lệ; hoàn thành bước identity trước." :
            report is null || report.DemoMode || report.LastReportedAt > now || report.BoardType != "ESP8266"
                ? "Cần capability ESP8266 thật, đúng gateway và firmware đã được báo cáo." : null;
        var published = await PublishedDriversAsync(report, ct);
        var products = await HardwareProducts
            .Where(x => setups.Select(s => s.ProductId).Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var options = new List<DynamicSensorOption>();
        foreach (var setup in setups.Where(x => x.ZoneId == gatewaySetup.ZoneId && x.GatewayId == null && x.UavId == null))
        {
            var product = products[setup.ProductId];
            if (product.DeploymentRole != "SENSOR" && product.FirmwareDriverId is null) continue;
            var driver = ResolveDriver(product, published);
            var reason = blocked;
            if (driver is null) reason ??= "Không có driver firmware đang hoạt động khớp SKU và manifest của ESP8266.";
            else if (report is null || driver.BoardType != report.BoardType || driver.FirmwareVersion != report.FirmwareVersion ||
                driver.ManifestHash != report.ManifestHash) reason ??= "Driver không khớp capability/board/firmware của Sensor Gateway.";
            if (setup.SensorNodeId is int nodeId && nodeId != registration?.SensorNodeId) reason ??= "Serial đang thuộc Node khác.";
            options.Add(new(setup.StockSerialId, setup.Id, setup.DeviceCode, product.Title,
                driver?.Id, driver?.DriverCode, driver?.DriverVersion,
                driver is null ? null : JsonSerializer.Deserialize<JsonElement>(driver.DefinitionJson), reason is null, reason));
        }
        return new(gatewaySetup, registration, report, options.OrderBy(x => x.SerialId).ToArray(), blocked);
    }

    private static DynamicSensorRevision DynamicView(SensorConfigurationRevision row) => new(row.Id, row.Version,
        row.PayloadHash, "SAVED", row.SavedByUserId, row.SavedAt, Read<DynamicSensorPayload>(row.PayloadJson));

    public Task<DynamicSensorView> DynamicSensorsAsync(int jobId, int serialId, int actor, DateTimeOffset now, CancellationToken ct)
        => ReadDynamicSensorsAsync(jobId, serialId, actor, now, 50, ct);

    private async Task<DynamicSensorView> ReadDynamicSensorsAsync(int jobId, int serialId, int actor,
        DateTimeOffset now, int historyLimit, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var scope = await ScopeAsync(jobId, actor, false, ct);
        var setup = await Setups.AsNoTracking().Where(x => x.StockSerialId == serialId && x.StockSerial.Report.JobId == jobId)
            .OrderByDescending(x => x.ReleasedAt == null).ThenByDescending(x => x.Id).Select(x => new { x.Id }).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Serial không thuộc công việc.");
        var history = await db.Set<SensorConfigurationRevision>().AsNoTracking()
            .Where(x => x.JobId == jobId && x.SensorGatewaySetupId == setup.Id)
            .OrderByDescending(x => x.Version).Take(historyLimit).ToArrayAsync(ct);
        DynamicContext context;
        try { context = await DynamicContextAsync(scope, serialId, now, ct); }
        catch (Exception error) when (history.Length > 0 && error is NotFoundException or ConflictException)
        {
            var snapshot = DynamicView(history[0]).Configuration;
            return new(scope.Job.Revision, false, "Chỉ xem lịch sử; binding hiện hành đã thay đổi hoặc thu hồi.",
                snapshot.SensorNodeId, snapshot.SensorNodeCode, snapshot.BoardType, snapshot.FirmwareVersion, [], history.Select(DynamicView).ToArray());
        }
        var trip = await Trips.AsNoTracking().Where(x => x.JobId == jobId).OrderByDescending(x => x.Number)
            .Select(x => new { x.InstallationStartedAt, x.InstallationCompletedAt }).FirstOrDefaultAsync(ct);
        return new(scope.Job.Revision, scope.Technician && trip is { InstallationStartedAt: not null, InstallationCompletedAt: null }
            && context.BlockedReason is null, context.BlockedReason, context.Registration?.SensorNodeId,
            context.Registration?.NodeCode, context.Report?.BoardType, context.Report?.FirmwareVersion,
            context.Options, history.Select(DynamicView).ToArray());
    }

    public Task<DynamicSensorRevision> SaveDynamicSensorsAsync(int jobId, int serialId, int actor,
        SaveDynamicSensors input, DateTimeOffset now, CancellationToken ct) =>
        SaveDynamicSensorsCoreAsync(jobId, serialId, actor, input, now, ct);

    private async Task<DynamicSensorRevision> SaveDynamicSensorsCoreAsync(int jobId, int serialId, int actor,
        SaveDynamicSensors input, DateTimeOffset now, CancellationToken ct, string? setupHash = null)
    {
        if (input.Sensors is not { Length: > 0 and <= 20 } || input.Sensors.Any(x => x is null) ||
            input.Sensors.Select(x => x.SerialId).Distinct().Count() != input.Sensors.Length || input.ExpectedConfigurationVersion < 0 ||
            input.MeasurementSchemaVersion is not (null or 1 or 2))
            throw new ValidationException("Chọn 1–20 serial khác nhau và phiên bản hợp lệ.");
        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        // Same order as inventory changes: catalog, flight reservations, then job/user.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7040501)", ct);
        await FlightReservation.LockAsync(db, ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        if (!scope.Technician) throw AccessDeniedException.OutsideScope();
        await RequireInstallationAsync(jobId, ct);
        // Only the authenticated Pi reconciling the locked setup may materialize it during flight.
        if (setupHash is null) await RequireNoTestInProgressAsync(jobId, ct);
        if (setupHash is not null && (scope.Job.Status != InstallationJobStatus.IN_PROGRESS || !await Configurations.AnyAsync(x => x.JobId == jobId &&
            x.SensorGatewaySetup.StockSerialId == serialId && x.SupersededAt == null && x.PayloadHash == setupHash &&
            x.SavedByUserId == actor && x.HardwareInvalidatedAt == null, ct)))
            throw new ConflictException("Thiết lập đã thay đổi. Pi cần nhận yêu cầu hiện hành.");
        var context = await DynamicContextAsync(scope, serialId, now, ct);
        if (context.BlockedReason is not null) throw new ConflictException(context.BlockedReason);
        var registration = context.Registration!; var report = context.Report!;
        var pins = new HashSet<string>(StringComparer.Ordinal); var channels = new HashSet<string>(StringComparer.Ordinal);
        var sensors = new List<DynamicSensorSnapshot>();
        // Fetch ownership once for this node. Keep validation and conflict ordering per serial.
        var bindings = await (from channel in db.SensorChannels
            join link in db.Set<InstallationChannelBinding>() on channel.Id equals link.SensorChannelId
            where channel.SensorNodeId == registration.SensorNodeId && link.ReleasedAt == null
            select new { channel.ChannelCode, link.SetupId }).ToArrayAsync(ct);
        var owners = bindings.ToLookup(b => b.ChannelCode, b => b.SetupId, StringComparer.Ordinal);
        foreach (var inputSensor in input.Sensors.OrderBy(x => x.SerialId))
        {
            var option = context.Options.SingleOrDefault(x => x.SerialId == inputSensor.SerialId);
            if (option is not { Available: true, Definition: not null, DriverId: not null })
                throw new ConflictException(option?.UnavailableReason ?? "Serial ngoài job/Zone hoặc chưa được xuất/nhận.");
            DynamicSensorRules.Validate(inputSensor, option.Definition.Value, pins, channels);
            if (inputSensor.Channels.Values.Any(code => owners[code].Any(owner => owner != option.SetupId)))
                throw new ConflictException("Channel đang thuộc serial khác; không được ghi đè ownership.");
            sensors.Add(new(option.SerialId, option.SetupId, option.Serial, option.DriverId.Value, option.DriverCode!, option.DriverVersion!,
                inputSensor.Pins.ToDictionary(x => x.Key, x => DynamicSensorRules.Pin(x.Value)), inputSensor.Channels,
                inputSensor.SamplingIntervalMs, inputSensor.Configuration));
        }
        var otherHeads = await db.Set<SensorConfigurationRevision>().AsNoTracking().Where(x => x.JobId == jobId &&
            !Configurations.Any(c => c.JobId == jobId && c.SensorGatewaySetupId == x.SensorGatewaySetupId &&
                c.SupersededAt != null && c.SupersededAt > x.SavedAt) &&
            x.SensorGatewaySetupId != context.GatewaySetup.Id && Setups.Any(setup => setup.Id == x.SensorGatewaySetupId && setup.ReleasedAt == null) &&
            !db.Set<SensorConfigurationRevision>().Any(newer =>
                newer.JobId == x.JobId && newer.SensorGatewaySetupId == x.SensorGatewaySetupId && newer.Version > x.Version))
            .Select(x => x.PayloadJson).ToArrayAsync(ct);
        if (otherHeads.SelectMany(x => Read<DynamicSensorPayload>(x).Sensors).Any(x => sensors.Any(s => s.SerialId == x.SerialId)))
            throw new ConflictException("Serial đã nằm trong bản cấu hình mới nhất của Gateway khác.");
        var payload = new DynamicSensorPayload(1, scope.Request.FarmId, context.GatewaySetup.ZoneId!.Value,
            registration.SensorGatewayId, registration.GatewayCode, registration.SensorNodeId,
            registration.NodeCode, report.BoardType, report.FirmwareVersion, report.ManifestHash, sensors.ToArray(), input.MeasurementSchemaVersion);
        var json = DynamicSensorRules.Canonical(JsonSerializer.SerializeToElement(payload, Json));
        if (System.Text.Encoding.UTF8.GetByteCount(json) > 65536) throw new ValidationException("Cấu hình vượt 64 KiB.");
        var hash = DynamicSensorRules.Hash(json);
        var latest = await db.Set<SensorConfigurationRevision>().Where(x => x.JobId == jobId && x.SensorGatewaySetupId == context.GatewaySetup.Id)
            .OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
        // GPS-only changes can produce identical firmware bytes under a new installation snapshot.
        // A superseded snapshot's receipt cannot certify that new installation.
        var reusable = latest is not null && latest.PayloadHash == hash && (setupHash is null ||
            !await Configurations.AnyAsync(c => c.JobId == jobId && c.SensorGatewaySetupId == context.GatewaySetup.Id &&
                c.SupersededAt == null && c.SavedAt > latest.SavedAt, ct));
        if (reusable && latest is not null && latest.SavedByUserId == actor &&
            input.ExpectedConfigurationVersion == latest.Version - 1) return DynamicView(latest);
        Require(scope, false, input.ExpectedRevision);
        if (input.ExpectedConfigurationVersion != (latest?.Version ?? 0)) throw new ConflictException("Cấu hình đã thay đổi. Tải lại phiên bản hiện hành.");
        if (reusable) return DynamicView(latest!);
        var row = new SensorConfigurationRevision { JobId = jobId, SensorGatewaySetupId = context.GatewaySetup.Id,
            SensorNodeId = registration.SensorNodeId, Version = (latest?.Version ?? 0) + 1, PayloadJson = json,
            PayloadHash = hash, SavedByUserId = actor, SavedAt = now };
        db.Add(row);
        if (tx is not null) scope.Job.Revision++;
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return DynamicView(row);
    }
}
