using System.Security.Cryptography;
using System.Text;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    private DbSet<InstallationGatewayConfiguration> Configurations => db.Set<InstallationGatewayConfiguration>();

    private sealed record ConnectionAsset(InstallationDeviceSetup Setup, FieldConnectionAsset View, InventoryDeviceType Product)
    {
        public ConfigurationProfile Profile => new(Product.DriverCode, Product.SensorBoardCode, Product.DeploymentRole);
    }

    internal readonly record struct ConfigurationProfile(string? DriverCode, string? SensorBoardCode, string? DeploymentRole)
    {
        // Legacy payloads without a board remain valid only while the SKU also has no explicit board.
        public bool MatchesBoard(string? configuredBoard) =>
            SensorBoardCode == configuredBoard ||
            (SensorBoardCode is null && DeploymentRole == GatewayTypes.Sensor && configuredBoard == InstallationHardwareCatalog.NodeMcu);
    }

    private IQueryable<InstallationDeviceSetup> ConnectionSetups(int farmId) => Setups.Where(setup =>
        setup.ReleasedAt == null && setup.StockSerial.ReleasedAt == null &&
        (setup.ServicePlanId != null || setup.StockSerial.Report.Status == InstallationStockReportStatus.Approved &&
        setup.StockSerial.Report.Job.InstallationRequest.FarmId == farmId &&
         Trips.Any(trip => trip.Id == setup.TripId && trip.JobId == setup.StockSerial.Report.JobId)) &&
        setup.StockSerial.Device.Status == InventoryDeviceStatus.Issued &&
        (setup.FarmId == farmId || db.Zones.Any(zone => zone.Id == setup.ZoneId && zone.FarmId == farmId)));

    // Only a local, issued Farm receiver confirmed by the current technician during an open installation.
    // Only a simulated report may recheck its submitted trip. Device APIs always require an open installation.
    private IQueryable<InstallationDeviceSetup> GroundPiSetups(int? sampleReviewJobId = null) => Setups.Where(s =>
        s.ServicePlanId == null && s.ReleasedAt == null && s.EquipmentScope == "FARM" && s.ZoneId == null &&
        s.StockSerial.ProposalLineId != null && s.StockSerial.FieldUnavailableAt == null && s.StockSerial.ReleasedAt == null &&
        s.StockSerial.Report.Status == InstallationStockReportStatus.Approved && s.StockSerial.Device.Status == InventoryDeviceStatus.Issued &&
        s.StockSerial.Report.Job.TechnicianId == s.ConfirmedByUserId &&
        s.StockSerial.Report.Job.InstallationRequest.FarmId == s.FarmId &&
        s.StockSerial.Report.Job.InstallationRequest.Proposal!.ApprovedRentalFarmJson != null &&
        s.StockSerial.Report.Job.InstallationRequest.RentalSupplementId == null &&
        s.StockSerial.Report.Job.InstallationRequest.CropConversionEstimateId == null &&
        !Faults.Any(f => f.StockSerialId == s.StockSerialId) &&
        (s.StockSerial.Report.Job.Status == InstallationJobStatus.IN_PROGRESS &&
            Trips.Any(t => t.JobId == s.StockSerial.Report.JobId && t.InstallationStartedAt != null && t.InstallationCompletedAt == null) ||
         sampleReviewJobId != null && s.StockSerial.Report.JobId == sampleReviewJobId &&
            s.StockSerial.Report.Job.Status == InstallationJobStatus.REPORT_SUBMITTED) &&
        db.Gateways.Any(g => g.Id == s.GatewayId && g.GatewayType == GatewayTypes.Uav && g.IsActive &&
            g.UavId == null && g.SerialNumber == s.StockSerial.Device.DeviceCode));

    private async Task<ConnectionAsset[]> ConnectionAssetsAsync(Scope scope, Layout layout, DateTimeOffset now, CancellationToken ct)
    {
        var jobId = scope.Job.Id;
        var allowFarm = CanLinkFarm(scope, layout) || CanConfigureFarm(scope) || scope.Admin && (farmRentalTesting?.Enabled == true || scope.Pair is not null) && scope.Expansion is null ||
            await HasFarmFaultReplacementAsync(scope, null, ct);
        var reuse = scope.Expansion is not null || scope.Request.RentalSupplementId is not null || scope.Crop is not null;
        var retained = scope.Crop?.Plan.Items.Where(x => x.Before is not null &&
                x.Action is CropConversionAction.Keep or CropConversionAction.Relocate)
            .Select(x => x.Before!.SetupId).ToArray() ?? [];
        var trip = await Trips.AsNoTracking().Where(x => x.JobId == jobId).OrderByDescending(x => x.Number).FirstOrDefaultAsync(ct);
        if (layout.Survey is not null)
            layout = WithActualGeometry(layout, Draft(trip?.ReportDraftJson)?.Geometry ?? (await LatestSnapshotAsync(jobId, ct))?.ActualGeometry);
        var setups = await ConnectionSetups(scope.Request.FarmId).Include(x => x.StockSerial).ThenInclude(x => x.Device)
            .Include(x => x.StockSerial.Report).Include(x => x.Channels)
            .Where(x => x.StockSerial.Report.JobId == jobId && (x.ZoneId != null || allowFarm) || reuse && x.StockSerial.Report.JobId != jobId &&
                (retained.Contains(x.Id) || x.GatewayId != null &&
                    db.Gateways.Any(g => g.Id == x.GatewayId && g.GatewayType == GatewayTypes.Uav && g.IsActive)))
            .OrderBy(x => x.StockSerialId).ToArrayAsync(ct);
        var gatewayIds = setups.Where(x => x.GatewayId.HasValue).Select(x => x.GatewayId!.Value).Distinct().ToArray();
        var gateways = await db.Gateways.Where(x => gatewayIds.Contains(x.Id) && x.IsActive)
            .ToDictionaryAsync(x => x.Id, ct);
        var uavIds = setups.Select(x => x.UavId).Concat(gateways.Values.Select(x => x.UavId))
            .OfType<int>().Distinct().ToArray();
        int[] activeUavs = uavIds.Length == 0 ? [] : await db.Uavs.Where(x => uavIds.Contains(x.Id) && x.IsActive)
            .Select(x => x.Id).ToArrayAsync(ct);
        var typeIds = setups.Select(x => x.StockSerial.Device.ProductId).Distinct().ToArray();
        var types = await HardwareProducts.Where(x => typeIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var retainedIds = setups.Where(x => x.StockSerial.Report?.JobId != jobId && retained.Contains(x.Id) &&
            x.ZoneId == scope.Crop?.Conversion.ZoneId).Select(x => x.Id).ToArray();
        var retainedInRental = retainedIds.Length > 0 && scope.Crop is { } crop
            ? await db.Set<RentalInstalledSerial>().Where(x => x.RentalZoneId == crop.Conversion.RentalZoneId &&
                retainedIds.Contains(x.SetupId)).Select(x => x.SetupId).ToHashSetAsync(ct)
            : [];
        var assets = new List<ConnectionAsset>();
        foreach (var setup in setups)
        {
            var serial = setup.StockSerial;
            var type = types[serial.Device.ProductId];
            var local = serial.Report?.JobId == jobId;
            var line = local ? layout.Lines.SingleOrDefault(x => x.Id == serial.LineKey) : null;
            if (local && (line is null || line.TypeId != type.Id || line.ZoneId != setup.ZoneId)) continue;
            var gateway = setup.GatewayId is int id ? gateways.GetValueOrDefault(id) : null;
            var driver = InstallationHardwareCatalog.Driver(type.DriverCode);
            var retainedInZone = retainedInRental.Contains(setup.Id);
            if (!local && !retainedInZone && (gateway is null || !await CanReuseGatewayAsync(scope.Request, gateway.Id, now, ct))) continue;
            var kind = gateway?.GatewayType switch
            {
                GatewayTypes.Uav => "UAV_GATEWAY",
                GatewayTypes.Sensor => "SENSOR_GATEWAY",
                _ when setup.UavId is int uav && activeUavs.Contains(uav) => "UAV",
                _ when setup.GatewayId is null && setup.UavId is null && (driver is not null || line?.Measurements.Length > 0) => "SENSOR",
                _ => null,
            };
            if (kind is null || line?.DeploymentRole is { } role && kind != role) continue;
            var boundary = setup.ZoneId is int zoneId ? layout.Zones.SingleOrDefault(zone => zone.Id == zoneId)?.Boundary : layout.Farm;
            if (local && kind is not ("UAV_GATEWAY" or "UAV") && (boundary is null || setup.Latitude is not decimal lat ||
                setup.Longitude is not decimal lng || !BoundaryGeometry.Covers(boundary, lat, lng))) continue;
            var mountedOn = gateway?.UavId is int mounted
                ? setups.SingleOrDefault(x => x.UavId == mounted && x.StockSerial.Report?.JobId == jobId)?.StockSerialId : null;
            assets.Add(new(setup, new(serial.Id, serial.Device.DeviceCode, type.Sku, type.Title, kind,
                kind is "UAV" or "UAV_GATEWAY" ? null : setup.ZoneId, setup.Latitude, setup.Longitude,
                mountedOn, driver?.Measurements.ToArray() ?? line?.Measurements ?? [], type.DriverCode, BoardCode(type),
                kind == "UAV_GATEWAY" && (gateway?.UavId is int mountedUav ? activeUavs.Contains(mountedUav) :
                    local && CanLinkFarm(scope, layout) && await GroundPiSetups().AnyAsync(s => s.Id == setup.Id, ct)), retainedInZone),
                type));
        }
        return [.. assets];
    }

    private async Task<bool> CanReuseGatewayAsync(InstallationRequest request, int gatewayId, DateTimeOffset now, CancellationToken ct) =>
        (await entitlements.AuthorizeAsync(new(request.FarmId, request.OwnerId, RentalEntitlementResource.UavGateway,
            gatewayId, null, now), ct)).Allowed;

    private static ConnectionAsset ConnectionAssetFor(ConnectionAsset[] assets, int serialId, string kind) =>
        assets.SingleOrDefault(asset => asset.View.SerialId == serialId && asset.View.Kind == kind)
        ?? throw new ConflictException("Serial chưa được xác nhận, sai loại thiết bị hoặc nằm ngoài phạm vi công việc.");

    public async Task<FieldConnectionView> ConnectionsAsync(int jobId, int actor, DateTimeOffset now, CancellationToken ct)
    {
        await using var snapshot = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var scope = await ScopeAsync(jobId, actor, false, ct);
        var assets = await ConnectionAssetsAsync(scope, await LayoutAsync(scope, ct), now, ct);
        var rows = await Configurations.AsNoTracking().Include(x => x.Registration).ThenInclude(x => x.UavGateway)
            .Where(x => x.JobId == jobId && x.SupersededAt == null &&
            x.Registration.RevokedAt == null).OrderBy(x => x.Id).ToArrayAsync(ct);
        var setupIds = assets.Select(x => x.Setup.Id).ToHashSet();
        var profiles = assets.ToDictionary(x => x.Setup.Id, x => x.Profile);
        var views = rows.Select(row => (row, view: ConfigurationView(row))).Where(x =>
            setupIds.Contains(x.row.SensorGatewaySetupId) && setupIds.Contains(x.row.UavGatewaySetupId) &&
            x.row.Registration.UavGateway.UavId == x.view.Configuration.MountedUavId &&
            x.view.Configuration.Sensors.All(sensor => setupIds.Contains(sensor.SetupId)))
            .Select(x => x.row.HardwareInvalidatedAt is null && ConfigurationProfilesMatch(x.view.Configuration, x.row.SensorGatewaySetupId, profiles) ? x.view :
                x.view with { UavGatewayAcknowledgedAt = null, SensorGatewayAcknowledgedAt = null, RequiresReview = true }).ToArray();
        var trip = await Trips.Where(x => x.JobId == jobId).OrderByDescending(x => x.Number).FirstOrDefaultAsync(ct);
        return new(assets.Select(x => x.View).ToArray(), views, scope.Technician &&
            trip is { InstallationStartedAt: not null, InstallationCompletedAt: null }, scope.Job.Revision,
            await BootstrapAvailabilityAsync(scope, assets, now, ct));
    }

    public async Task AssignFieldUavAsync(int jobId, int actor, FieldUavAssignment input, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7040501)", ct);
        await FlightReservation.LockAsync(db, ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        Require(scope, false, input.ExpectedRevision);
        await RequireInstallationAsync(jobId, ct);
        await RequireNoTestInProgressAsync(jobId, ct);
        if (input.ConfirmPiOnly || input.ConfirmFarm || input.Latitude.HasValue || input.Longitude.HasValue)
        {
            await LinkFarmAsync(scope, input, actor, now, ct);
            await tx.CommitAsync(ct);
            return;
        }
        var assets = await ConnectionAssetsAsync(scope, await LayoutAsync(scope, ct), now, ct);
        var uav = ConnectionAssetFor(assets, input.UavSerialId ?? throw new ValidationException("Hãy chọn UAV."), "UAV").Setup;
        var mounted = ConnectionAssetFor(assets, input.UavGatewaySerialId, "UAV_GATEWAY").Setup;
        if (uav.StockSerial.Report.JobId != jobId || mounted.StockSerial.Report.JobId != jobId)
            throw new ConflictException("Chỉ xác nhận ghép UAV và UAV Gateway đã xuất cho công việc hiện tại.");
        var uavId = uav.UavId!.Value;
        var gateway = await db.Gateways.SingleAsync(x => x.Id == mounted.GatewayId, ct);
        if (gateway.UavId == uavId) return;
        if (gateway.UavId.HasValue || await db.Gateways.AnyAsync(x => x.Id != gateway.Id && x.UavId == uavId && x.IsActive, ct))
            throw new ConflictException("UAV hoặc UAV Gateway đã có thiết bị được gắn.");
        if (await FlightReservation.Active(db, now).AnyAsync(x => x.GatewayId == gateway.Id || x.UavId == uavId, ct) ||
            await db.Missions.AnyAsync(x => (x.GatewayId == gateway.Id || x.UavId == uavId) &&
                (x.Status == MissionStatus.SCHEDULED || x.Status == MissionStatus.RUNNING), ct))
            throw new ConflictException("UAV hoặc UAV Gateway đang được giữ cho lượt bay.");
        db.Set<AssetHistory>().Add(EquipmentService.ApplyUavAssignment(gateway, uavId, actor, now)!);
        scope.Job.Revision++;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<FieldConfigurationVersion> SaveClusterAsync(int jobId, int serialId, int actor, FieldClusterInput input,
        DateTimeOffset now, CancellationToken ct)
    {
        if (input.Sensors is not { Length: <= 1000 } || input.Sensors.Any(x => x is null || x.Channels is { Length: > 100 } ||
            x.Channels?.Any(channel => channel is null || channel.MeasurementCode?.Trim() is not { Length: > 0 and <= 100 } ||
                channel.ChannelCode?.Trim() is not { Length: > 0 and <= 100 } || channel.ChannelCode.Any(char.IsControl)) == true) ||
            input.Sensors.Select(x => x.SerialId).Distinct().Count() != input.Sensors.Length)
            throw new ValidationException("Cần serial và mã kênh hợp lệ.");

        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        await FlightReservation.LockAsync(db, ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        Require(scope, false, input.ExpectedRevision);
        await RequireInstallationAsync(jobId, ct);
        await RequireNoTestInProgressAsync(jobId, ct);
        if (scope.Crop is { } crop)
            await CropConversionInstallation.RequireZoneEquipmentAsync(db, crop.Conversion.ZoneId,
                CropConversionInstallation.AffectedSetups(crop.Plan.Items), now, ct);
        if (input.SetupSensors is not null)
        {
            if (!scope.Technician) throw AccessDeniedException.OutsideScope();
            if (scope.Job.Status != InstallationJobStatus.IN_PROGRESS) throw new ConflictException("Công việc không còn cho phép thiết lập.");
            await ValidateSetupSelectionAsync(scope, serialId, input, ct);
            await EnsureSetupIdentityAsync(scope, serialId, now, ct);
        }
        var layout = await LayoutAsync(scope, ct);
        var assets = await ConnectionAssetsAsync(scope, layout, now, ct);
        var sensorGateway = ConnectionAssetFor(assets, serialId, "SENSOR_GATEWAY");
        var uavGateway = ConnectionAssetFor(assets, input.UavGatewaySerialId, "UAV_GATEWAY");
        var reuseSensorGateway = scope.Crop is not null && sensorGateway.View.ExistingRental;
        if (sensorGateway.Setup.ZoneId is not int zoneId || sensorGateway.Setup.Latitude is not decimal latitude ||
            sensorGateway.Setup.Longitude is not decimal longitude || !reuseSensorGateway && sensorGateway.Setup.StockSerial.Report.JobId != jobId)
            throw new ConflictException("Sensor Gateway phải có vị trí đã xác nhận trong Zone của công việc.");
        var uavGatewayId = uavGateway.Setup.GatewayId!.Value;
        var sensorGatewayId = sensorGateway.Setup.GatewayId!.Value;
        if (!uavGateway.View.CanConnectSensors)
            throw new ConflictException("Hãy xác nhận Raspberry Pi hợp lệ cho công việc này.");
        var mountedUavId = await db.Gateways.Where(x => x.Id == uavGatewayId).Select(x => x.UavId).SingleAsync(ct);
        var baseline = reuseSensorGateway ? await Configurations.AsNoTracking()
            .Where(x => x.JobId != jobId && x.Registration.SensorGatewayId == sensorGatewayId &&
                x.Registration.UavGatewayId == uavGatewayId && x.Registration.RevokedAt == null && x.SupersededAt == null &&
                x.HardwareInvalidatedAt == null && x.UavGatewayAcknowledgedAt != null && x.SensorGatewayAcknowledgedAt != null)
            .OrderByDescending(x => x.Id).Select(x => new { x.PayloadJson, x.Version }).FirstOrDefaultAsync(ct) : null;
        if (reuseSensorGateway && baseline is null)
            throw new ConflictException("Sensor Gateway đang thuê cần cấu hình đã ACK và giữ nguyên cặp gateway để thực hiện chuyển đổi.");
        var retainedSetupIds = assets.Where(x => x.View.ExistingRental).Select(x => x.Setup.Id).ToHashSet();
        var cropDraftActions = scope.Crop is null ? [] :
            Draft((await LatestTripAsync(jobId, ct)).ReportDraftJson)?.Report.CropActions ?? [];
        var measuredPositions = cropDraftActions.Where(x => x.Latitude.HasValue && x.Longitude.HasValue)
            .ToDictionary(x => x.SetupId);
        if (measuredPositions.TryGetValue(sensorGateway.Setup.Id, out var movedGateway))
        {
            latitude = movedGateway.Latitude!.Value;
            longitude = movedGateway.Longitude!.Value;
        }
        var retainedSensors = baseline is null ? [] : Read<FieldClusterConfiguration>(baseline.PayloadJson).Sensors
            .Where(x => retainedSetupIds.Contains(x.SetupId))
            .Select(x => measuredPositions.TryGetValue(x.SetupId, out var movedSensor)
                ? x with { Latitude = movedSensor.Latitude!.Value, Longitude = movedSensor.Longitude!.Value } : x).ToArray();

        var history = input.Sensors.Any(x => x.Channels is null) ? await Configurations.AsNoTracking()
            .Where(x => x.JobId == jobId && x.Registration.SensorGatewayId == sensorGatewayId)
            .OrderByDescending(x => x.Version).Select(x => x.PayloadJson).ToArrayAsync(ct) : [];
        var previousChannels = history.SelectMany(json => Read<FieldClusterConfiguration>(json).Sensors)
            .SelectMany(sensor => sensor.Channels.Select(channel => (sensor.SerialId, Channel: channel)))
            .ToLookup(x => (x.SerialId, x.Channel.MeasurementCode.ToUpperInvariant()), x => x.Channel.ChannelCode);
        var automaticSerials = input.Sensors.Where(x => x.Channels is null).Select(x => x.SerialId).ToArray();
        var setupIdsForChannels = assets.Where(x => automaticSerials.Contains(x.View.SerialId)).Select(x => x.Setup.Id).ToArray();
        var existingChannels = await db.Set<InstallationChannelBinding>().AsNoTracking()
            .Where(x => setupIdsForChannels.Contains(x.SetupId) && x.ReleasedAt == null)
            .Join(db.SensorChannels, binding => binding.SensorChannelId, channel => channel.Id,
                (binding, channel) => new { binding.SetupId, channel.ChannelCode, channel.SensorType.Code, channel.SensorType.Name })
            .ToArrayAsync(ct);
        var selections = input.Sensors.OrderBy(x => x.SerialId).Select(x =>
        {
            var asset = ConnectionAssetFor(assets, x.SerialId, "SENSOR");
            var channels = x.Channels ?? asset.View.Measurements.Select(measurement =>
                new FieldClusterChannelInput(measurement, existingChannels.FirstOrDefault(channel => channel.SetupId == asset.Setup.Id &&
                    (string.Equals(channel.Code, measurement, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(channel.Name, measurement, StringComparison.OrdinalIgnoreCase)))?.ChannelCode
                    ?? previousChannels[(x.SerialId, measurement.ToUpperInvariant())].FirstOrDefault()
                    ?? AutomaticChannelCode(x.SerialId, measurement))).ToArray();
            if (input.SetupSensors is not null || tx is null)
                channels = channels.Select(c => c with { ChannelCode = c.ChannelCode.Replace('-', '_') }).ToArray();
            return (asset, channels: channels
                .Select(c => c with { MeasurementCode = c.MeasurementCode.Trim(), ChannelCode = c.ChannelCode.Trim() })
                .OrderBy(c => c.MeasurementCode, StringComparer.Ordinal).ToArray());
        }).ToArray();
        var channelCodes = selections.SelectMany(x => x.channels).Concat(retainedSensors.SelectMany(x => x.Channels))
            .Select(x => x.ChannelCode).ToArray();
        if (channelCodes.Distinct(StringComparer.Ordinal).Count() != channelCodes.Length)
            throw new ValidationException("Mã kênh phải riêng biệt trong cùng Sensor Gateway.");
        if (selections.Any(x => x.asset.Setup.ZoneId != zoneId || x.asset.Setup.Latitude is null || x.asset.Setup.Longitude is null ||
            x.asset.Setup.StockSerial.Report.JobId != jobId))
            throw new ConflictException("Các cảm biến phải được xác nhận trong cùng Zone với Sensor Gateway.");
        var board = InstallationHardwareCatalog.Board(sensorGateway.View.SensorBoardCode);
        var occupied = new HashSet<string>(StringComparer.Ordinal);
        foreach (var sensor in retainedSensors)
            InstallationHardwareCatalog.ValidateSignalPin(InstallationHardwareCatalog.Driver(sensor.DriverCode)
                ?? throw new ConflictException("Thiếu driver của cảm biến đang thuê."), board, sensor.SignalPin, occupied);
        var chosenPins = input.Sensors.ToDictionary(x => x.SerialId, x => x.SignalPin?.Trim());
        foreach (var (asset, channels) in selections)
        {
            var driver = InstallationHardwareCatalog.Driver(asset.View.DriverCode);
            var pin = chosenPins[asset.View.SerialId];
            if (driver is null)
            {
                if (pin is not null || channels.Any(x => x.Pin is not null))
                    throw new ValidationException("Chỉ cấu hình chân cho SKU đã có driver.");
                continue;
            }
            if (!channels.Select(x => x.MeasurementCode).Order(StringComparer.Ordinal)
                    .SequenceEqual(driver.Measurements.Order(StringComparer.Ordinal)))
                throw new ValidationException("Các chức năng đo phải khớp đầy đủ với driver của SKU.");
            InstallationHardwareCatalog.ValidateSignalPin(driver, board, pin, occupied);
            if (channels.Any(x => x.Pin is not null && x.Pin != pin))
                throw new ValidationException("Các kênh của một cảm biến phải dùng cùng chân tín hiệu.");
        }
        var previous = await Configurations.Include(x => x.Registration).Where(x =>
            x.JobId == jobId && x.Registration.SensorGatewayId == sensorGatewayId).OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
        var selectedIds = selections.Select(x => x.asset.View.SerialId).ToHashSet();
        var other = await Configurations.AsNoTracking().Where(x => x.JobId == jobId && x.SupersededAt == null &&
            x.Registration.SensorGatewayId != sensorGatewayId && x.Registration.RevokedAt == null &&
            x.SensorGatewaySetup.ReleasedAt == null && x.UavGatewaySetup.ReleasedAt == null)
            .Select(x => x.PayloadJson).ToArrayAsync(ct);
        if (other.SelectMany(json => Read<FieldClusterConfiguration>(json).Sensors).Any(sensor => selectedIds.Contains(sensor.SerialId)))
            throw new ConflictException("Cảm biến đã được chọn cho Sensor Gateway khác trong công việc.");

        var existing = await db.GatewaySensorRegistrations.Include(x => x.SensorNode).SingleOrDefaultAsync(
            x => x.SensorGatewayId == sensorGatewayId && x.RevokedAt == null, ct);
        if (existing is not null && (existing.SensorNode.ZoneId != zoneId || !existing.SensorNode.IsActive ||
            scope.Crop is not null && !reuseSensorGateway && existing.SensorNode.PendingCropConversionId != scope.Crop.Conversion.Id ||
            existing.UavGatewayId != uavGatewayId && existing.Id != previous?.RegistrationId))
            throw new ConflictException("Sensor Gateway đang có liên kết khác còn hiệu lực.");
        var prior = existing is null ? await GatewayRedeployment.PreviousEnrollmentAsync(db, sensorGateway.Setup.Id,
            sensorGatewayId, uavGatewayId, ct) : null;
        if (prior != null && input.SetupSensors is null)
            throw new ConflictException("Tái cấp phát ESP8266 cần cấu hình cảm biến có chữ ký qua Raspberry Pi cũ.");
        var node = existing?.SensorNode ?? new SensorNode
        {
            DeviceCode = prior is null ? $"MF01-SG-{sensorGatewayId}" : $"MF01-SG-{sensorGatewayId}-R{serialId}", Name = sensorGateway.View.Name, ZoneId = zoneId, IsActive = true,
            Status = "OFFLINE", CreatedAt = now, PendingRentalSupplementId = scope.Request.RentalSupplementId,
            PendingCropConversionId = scope.Crop?.Conversion.Id,
        };
        if (existing is null && await db.SensorNodes.AnyAsync(x => x.DeviceCode == node.DeviceCode, ct))
            throw new ConflictException("Mã Node của Sensor Gateway đang được sử dụng.");

        if (input.SetupSensors is not null)
        {
            var types = await db.Set<SensorType>().AsNoTracking().ToArrayAsync(ct);
            var normalized = new List<DynamicSensorInput>();
            foreach (var desired in input.SetupSensors)
            {
                var selected = selections.Single(x => x.asset.View.SerialId == desired.SerialId);
                var mapping = new Dictionary<string, string>();
                foreach (var measurement in desired.Channels.Keys)
                {
                    var matches = selected.channels.Where(channel =>
                        DeviceSetupRules.Measurement(channel.MeasurementCode) == DeviceSetupRules.Measurement(measurement) ||
                        types.Any(type => MatchesMeasurement(type, channel.MeasurementCode) && MatchesMeasurement(type, measurement))).ToArray();
                    if (matches.Length != 1)
                        throw new ConflictException("Định nghĩa đo của driver chưa khớp loại đo trong hệ thống. Quản trị viên cần đối soát catalog.");
                    mapping.Add(measurement, matches[0].ChannelCode);
                }
                if (mapping.Values.Distinct().Count() != selected.channels.Length)
                    throw new ConflictException("Driver phải bao phủ đầy đủ kênh đo của cảm biến.");
                normalized.Add(desired with { Channels = mapping });
            }
            input = input with { SetupSensors = normalized.OrderBy(x => x.SerialId).ToArray() };
        }
        var payload = new FieldClusterConfiguration(scope.Request.FarmId, zoneId, mountedUavId, uavGateway.View.SerialId, uavGateway.View.Serial,
            serialId, sensorGateway.View.Serial, sensorGateway.View.Sku, node.DeviceCode, latitude, longitude,
            selections.Length + retainedSensors.Length > 0 && selections.All(x => x.asset.View.DriverCode is not null),
            [.. retainedSensors, .. selections.Select(x => new FieldClusterSensor(x.asset.Setup.Id, x.asset.View.SerialId, x.asset.View.Serial,
                x.asset.View.Sku, x.asset.View.DriverCode, x.asset.Setup.Latitude!.Value, x.asset.Setup.Longitude!.Value,
                x.channels.Select(channel => channel with { Pin = null }).ToArray(), chosenPins[x.asset.View.SerialId]))], board?.Code, input.SetupSensors,
            mountedUavId is null ? "GROUND_COMMISSIONING" : null);
        var json = Write(payload);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();
        if (previous is { SupersededAt: null, HardwareInvalidatedAt: null } && previous.Registration.RevokedAt is null &&
            previous.SensorGatewaySetupId == sensorGateway.Setup.Id && previous.UavGatewaySetupId == uavGateway.Setup.Id)
        {
            var saved = Read<FieldClusterConfiguration>(previous.PayloadJson);
            var comparable = saved with
            {
                Sensors = saved.Sensors.Select(sensor => sensor with
                {
                    DriverCode = InstallationHardwareCatalog.CanonicalDriverCode(sensor.DriverCode)
                }).ToArray()
            };
            if ((input.SetupSensors is null || previous.SavedByUserId == actor) &&
                (previous.PayloadHash == hash || Write(comparable) == json)) return ConfigurationView(previous);
        }

        // The field report snapshot owns official installation coordinates; do not publish
        // a new gateway position before Admin approves that report.
        if (existing is null) db.SensorNodes.Add(node);
        if (existing is not null && existing.UavGatewayId != uavGatewayId)
        {
            existing.RevokedAt = now;
            existing.RevokedByUserId = actor;
        }
        if (previous is { SupersededAt: null }) previous.SupersededAt = now;
        var previousSetupIds = previous is null || tx is null ? [] : Read<FieldClusterConfiguration>(previous.PayloadJson).Sensors.Select(x => x.SetupId).ToArray();
        var chosenSetupIds = selections.Select(x => x.asset.Setup.Id).ToHashSet();
        foreach (var asset in assets.Where(x => !x.View.ExistingRental &&
                     (chosenSetupIds.Contains(x.Setup.Id) || previousSetupIds.Contains(x.Setup.Id))))
        {
            foreach (var binding in asset.Setup.Channels.Where(binding => binding.ReleasedAt == null)) binding.ReleasedAt = now;
            asset.Setup.FunctionalCheck = false;
            if (!chosenSetupIds.Contains(asset.Setup.Id)) asset.Setup.SensorNodeId = null;
        }
        await db.SaveChangesAsync(ct);
        var registration = reuseSensorGateway && existing?.UavGatewayId == uavGatewayId ? existing :
            await RecordGatewaySensorRegistrationAsync(scope, jobId, zoneId, sensorGatewayId, uavGatewayId, node.Id, actor, now, ct);
        foreach (var (asset, channels) in selections)
        {
            var line = layout.Lines.Single(x => x.Id == asset.Setup.StockSerial.LineKey);
            await BindSensorAsync(asset.Setup, line with { Measurements = asset.View.Measurements }, node.DeviceCode,
                channels.Select(x => new FieldChannel(x.MeasurementCode, x.ChannelCode)).ToArray(),
                now, scope.Request.RentalSupplementId, ct, node, scope.Crop?.Conversion.Id, allowRentedNode: reuseSensorGateway);
        }
        var row = new InstallationGatewayConfiguration
        {
            JobId = jobId, Registration = registration, SensorGatewaySetupId = sensorGateway.Setup.Id, UavGatewaySetupId = uavGateway.Setup.Id,
            Version = Math.Max(previous?.Version ?? 0, baseline?.Version ?? 0) + 1,
            PayloadJson = json, PayloadHash = hash, SavedByUserId = actor, SavedAt = now,
        };
        Configurations.Add(row);
        if (tx is not null) scope.Job.Revision++;
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return ConfigurationView(row);
    }

    private IQueryable<InstallationGatewayConfiguration> DeviceConfigurationRows(int gatewayId,
        bool requireOpenInstallation = true, int? sampleReviewJobId = null) =>
        EligibleConfigurations(gatewayId, requireOpenInstallation, sampleReviewJobId)
            .Include(x => x.Job).ThenInclude(job => job.InstallationRequest)
            .Include(x => x.Registration).ThenInclude(x => x.UavGateway)
            .Include(x => x.ServicePlan).ThenInclude(p => p!.Job).ThenInclude(j => j.Incident)
            .Include(x => x.UavGatewaySetup).ThenInclude(x => x.StockSerial).ThenInclude(x => x.Report);

    private IQueryable<InstallationGatewayConfiguration> EligibleConfigurations(int gatewayId,
        bool requireOpenInstallation = true, int? sampleReviewJobId = null)
    {
        var ground = GroundPiSetups(sampleReviewJobId);
        var allowFarm = farmRentalTesting?.Enabled == true;
        return Configurations.Where(row => row.SupersededAt == null && row.Registration.RevokedAt == null &&
                (row.Registration.SensorGatewayId == gatewayId || row.Registration.UavGatewayId == gatewayId) &&
                row.Registration.SensorGateway.IsActive && row.Registration.UavGateway.IsActive && row.Registration.SensorNode.IsActive &&
                row.SensorGatewaySetup.ReleasedAt == null && row.UavGatewaySetup.ReleasedAt == null &&
                (row.ServicePlanId == null && row.UavGatewaySetup.StockSerial.Report.JobId == row.JobId &&
                    ground.Any(s => s.Id == row.UavGatewaySetupId && s.GatewayId == row.Registration.UavGatewayId) ||
                (row.UavGatewaySetup.ZoneId != null || row.ServicePlanId != null || row.UavGatewaySetup.StockSerial.Report.JobId != row.JobId || allowFarm ||
                    row.UavGatewaySetup.FarmId == row.Job.InstallationRequest.FarmId &&
                    row.Registration.UavGateway.SerialNumber == row.UavGatewaySetup.StockSerial.Device.DeviceCode &&
                    Setups.Any(s => s.StockSerial.Report.JobId == row.JobId && s.ReleasedAt == null && s.UavId != null &&
                        s.UavId == row.Registration.UavGateway.UavId && s.StockSerial.Device.DeviceCode == row.Registration.UavGateway.Uav!.SerialNumber)) &&
                row.Registration.UavGateway.UavId != null && db.Uavs.Any(u => u.Id == row.Registration.UavGateway.UavId && u.IsActive)) &&
                (row.ServicePlanId != null ? row.ServicePlan!.InstalledAt != null && row.ServicePlan.Job.Status != ServiceJobStatus.CLOSED &&
                    (row.ServicePlan.Status == ServicePlanStatus.APPROVED || row.ServicePlan.Status == ServicePlanStatus.EXECUTED)
                  : !requireOpenInstallation || row.Job.Status == InstallationJobStatus.IN_PROGRESS &&
                Trips.Any(trip => trip.JobId == row.JobId && trip.InstallationStartedAt != null && trip.InstallationCompletedAt == null)));
    }

    private async Task<bool> ConfigurationCurrentAsync(InstallationGatewayConfiguration row, DateTimeOffset now, CancellationToken ct,
        int? sampleReviewJobId = null)
    {
        if (row.HardwareInvalidatedAt.HasValue) return false;
        var request = row.Job?.InstallationRequest;
        if (request != null && row.UavGatewaySetup.StockSerial.Report?.JobId != row.JobId &&
            !await CanReuseGatewayAsync(request, row.Registration.UavGatewayId, now, ct)) return false;
        var payload = Read<FieldClusterConfiguration>(row.PayloadJson);
        return await ConfigurationMatchesAsync(row, payload, row.Registration.UavGateway.UavId,
            request?.FarmId ?? row.ServicePlan!.Job.Incident!.FarmId, row.Job?.TechnicianId, sampleReviewJobId, ct);
    }

    private async Task<bool> ConfigurationMatchesAsync(InstallationGatewayConfiguration row, FieldClusterConfiguration payload,
        int? mountedUavId, int farmId, int? technicianId, int? sampleReviewJobId, CancellationToken ct)
    {
        if (mountedUavId != payload.MountedUavId) return false;
        var sensors = payload.Sensors.Select(x => x.SetupId).ToArray();
        var ids = sensors.Append(row.SensorGatewaySetupId).Append(row.UavGatewaySetupId).ToArray();
        var installed = ConnectionSetups(farmId);
        if (payload.MountedUavId is null)
        {
            if (payload.CommissioningScope != "GROUND_COMMISSIONING" || row.ServicePlanId != null ||
                farmId != payload.FarmId || row.SavedByUserId != technicianId) return false;
            // Read the Pi eligibility and the device profiles in the same statement.
            var eligible = GroundPiSetups(sampleReviewJobId).Where(s => s.Id == row.UavGatewaySetupId &&
                s.StockSerial.Report.JobId == row.JobId && s.GatewayId == row.Registration.UavGatewayId &&
                s.StockSerialId == payload.UavGatewaySerialId);
            installed = installed.Where(_ => eligible.Any());
        }
        var devices = await installed.Where(x => ids.Contains(x.Id))
            .Join(db.Set<InventoryDeviceType>(), setup => setup.StockSerial.Device.ProductId, type => type.Id,
                (setup, type) => new { setup.Id, setup.SensorNodeId, type.DriverCode, type.SensorBoardCode, type.DeploymentRole })
            .ToArrayAsync(ct);
        if (devices.Length != ids.Length) return false;
        var profiles = devices.ToDictionary(x => x.Id, x => new ConfigurationProfile(x.DriverCode, x.SensorBoardCode, x.DeploymentRole));
        var sensorIds = sensors.ToHashSet();
        return ConfigurationProfilesMatch(payload, row.SensorGatewaySetupId, profiles) &&
            devices.Count(x => sensorIds.Contains(x.Id) && x.SensorNodeId == row.Registration.SensorNodeId) == sensors.Length;
    }

    private static bool ConfigurationProfilesMatch(FieldClusterConfiguration configuration, int gatewaySetupId,
        IReadOnlyDictionary<int, ConfigurationProfile> profiles) =>
        profiles[gatewaySetupId].MatchesBoard(configuration.SensorBoardCode) &&
        configuration.Sensors.All(sensor => InstallationHardwareCatalog.CanonicalDriverCode(profiles[sensor.SetupId].DriverCode) ==
            InstallationHardwareCatalog.CanonicalDriverCode(sensor.DriverCode));

    private static string AutomaticChannelCode(int serialId, string measurement)
    {
        var normalized = measurement.ToLowerInvariant();
        var suffix = normalized is "air_temperature" or "air_humidity" or "soil_moisture" ? normalized :
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();
        return FormattableString.Invariant($"mf01-{serialId}-{suffix}");
    }

    public async Task<FieldConfigurationVersion[]> DeviceConfigurationsAsync(int gatewayId, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await DeviceConfigurationRows(gatewayId).AsNoTracking().OrderBy(x => x.Id).ToArrayAsync(ct);
        var active = new List<FieldConfigurationVersion>();
        foreach (var row in rows)
            if (await ConfigurationCurrentAsync(row, now, ct)) active.Add(ConfigurationView(row));
        return [.. active];
    }

    public async Task<FieldConfigurationVersion> AcknowledgeConfigurationAsync(int gatewayId, int configurationId,
        FieldConfigurationAcknowledgement input, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        var owner = await DeviceConfigurationRows(gatewayId).Where(x => x.Id == configurationId)
            .Select(x => new { x.JobId, ServiceJob = (int?)x.ServicePlan!.JobId }).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Bộ thu này chưa có cấu hình khả dụng.");
        if (owner.JobId is int jobId)
            await db.InstallationJobs.FromSqlInterpolated($"SELECT * FROM installation_jobs WHERE id = {jobId} FOR UPDATE").LoadAsync(ct);
        else
            await db.ServiceJobs.FromSqlInterpolated($"SELECT * FROM service_jobs WHERE id = {owner.ServiceJob} FOR UPDATE").LoadAsync(ct);
        var row = await DeviceConfigurationRows(gatewayId).SingleOrDefaultAsync(x => x.Id == configurationId, ct)
            ?? throw new NotFoundException("Bộ thu này chưa có cấu hình khả dụng.");
        if (input.Version != row.Version || !string.Equals(input.Hash, row.PayloadHash, StringComparison.Ordinal) ||
            !await ConfigurationCurrentAsync(row, now, ct))
            throw new ConflictException("Phiên bản cấu hình không còn hiện hành.");
        if (row.Registration.UavGatewayId == gatewayId) row.UavGatewayAcknowledgedAt ??= now;
        else row.SensorGatewayAcknowledgedAt ??= now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ConfigurationView(row);
    }

    internal static FieldConfigurationVersion ConfigurationView(InstallationGatewayConfiguration row) =>
        new(row.Id, row.JobId, row.Version, row.PayloadHash, Read<FieldClusterConfiguration>(row.PayloadJson), row.SavedAt,
            row.UavGatewayAcknowledgedAt, row.SensorGatewayAcknowledgedAt, ServicePlanId: row.ServicePlanId);
}
