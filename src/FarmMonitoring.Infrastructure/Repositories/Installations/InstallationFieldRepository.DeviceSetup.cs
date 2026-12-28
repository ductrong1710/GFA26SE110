using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    private const string ConfirmPiFirst = "Hãy xác nhận Raspberry Pi trong phần thiết bị cấp nông trại.";

    // Installation reads only hardware metadata. Never transfer SKU image bytes on polling paths.
    private IQueryable<InventoryDeviceType> HardwareProducts => db.Set<InventoryDeviceType>().AsNoTracking()
        .Select(x => new InventoryDeviceType
        {
            Id = x.Id, Sku = x.Sku, Title = x.Title, Active = x.Active, DeploymentRole = x.DeploymentRole,
            SensorBoardCode = x.SensorBoardCode, DriverCode = x.DriverCode, FirmwareDriverId = x.FirmwareDriverId,
            ImageType = x.ImageType
        });

    private static string? BoardCode(InventoryDeviceType sku) =>
        sku.SensorBoardCode ?? (sku.DeploymentRole == GatewayTypes.Sensor ? InstallationHardwareCatalog.NodeMcu : null);

    private sealed record FirmwareReport(string BoardType, string FirmwareVersion, string ManifestHash,
        bool DemoMode, DateTimeOffset LastReportedAt);

    private sealed record PublishedDriver(int Id, string DriverCode, string DriverVersion, string InterfaceType,
        string DefinitionJson, string BoardType, string FirmwareVersion, string ManifestHash);

    // Only the fingerprint is compared here. Never duplicate the release manifest per driver.
    private static Task<FirmwareReport?> LatestReportAsync(IQueryable<GatewayDriverReport> reports, CancellationToken ct) =>
        reports.AsNoTracking().OrderByDescending(r => r.LastReportedAt)
            .Select(r => new FirmwareReport(r.BoardType, r.FirmwareVersion, r.ManifestHash, r.DemoMode, r.LastReportedAt))
            .FirstOrDefaultAsync(ct);

    private async Task<FirmwareReport?> InstalledReportAsync(int? gatewayId, CancellationToken ct) =>
        gatewayId is null ? null : await LatestReportAsync(db.GatewayDriverReports
            .Where(r => r.SourceGatewayId == gatewayId && db.GatewaySensorRegistrations.Any(link =>
                link.SensorGatewayId == gatewayId && link.UavGatewayId == r.GatewayId && link.RevokedAt == null)), ct);

    private async Task<PublishedDriver[]> PublishedDriversAsync(FirmwareReport? report, CancellationToken ct)
    {
        var query = db.SensorDriverDefinitions.AsNoTracking()
            .Where(d => d.Status == "ACTIVE" && d.Release.BoardType == "ESP8266");
        if (report is not null)
        {
            if (report.DemoMode || report.BoardType != "ESP8266") return [];
            query = query.Where(d => d.Release.ManifestHash == report.ManifestHash &&
                d.Release.FirmwareVersion == report.FirmwareVersion);
        }
        return await query.Select(d => new PublishedDriver(d.Id, d.DriverCode, d.DriverVersion, d.InterfaceType,
            d.DefinitionJson, d.Release.BoardType, d.Release.FirmwareVersion, d.Release.ManifestHash)).ToArrayAsync(ct);
    }

    private static PublishedDriver? ResolveDriver(InventoryDeviceType sku, PublishedDriver[] published)
    {
        if (!sku.Active) return null;
        // An explicit legacy binding is only a fallback for products without a hardware code.
        if (sku.DriverCode is null) return published.SingleOrDefault(d => d.Id == sku.FirmwareDriverId);
        var profile = InstallationHardwareCatalog.Driver(sku.DriverCode);
        if (profile is null || sku.DeploymentRole != "SENSOR") return null;
        var matches = published.Where(d => d.DriverCode == profile.Code && d.InterfaceType == profile.Signal).Take(2).ToArray();
        // Never guess between releases before a real capability report arrives.
        return matches.Length == 1 ? matches[0] : null;
    }

    private async Task ValidateSetupSelectionAsync(Scope scope, int serialId, FieldClusterInput input, CancellationToken ct)
    {
        if (input.SetupSensors is not { Length: > 0 and <= 20 } || input.SetupSensors.Any(x => x is null) ||
            !input.SetupSensors.Select(x => x.SerialId).Order().SequenceEqual(input.Sensors.Select(x => x.SerialId).Order()))
            throw new ValidationException("Xác nhận cùng danh sách cảm biến và chân nối trong thiết lập.");
        var gateway = await ConnectionSetups(scope.Request.FarmId).Include(x => x.StockSerial).ThenInclude(x => x.Device)
            .SingleOrDefaultAsync(x => x.StockSerialId == serialId && x.StockSerial.Report.JobId == scope.Job.Id, ct)
            ?? throw new ConflictException("Chưa xác nhận vị trí ESP8266 của công việc.");
        var published = await PublishedDriversAsync(await InstalledReportAsync(gateway.GatewayId, ct), ct);
        var serials = input.SetupSensors.Select(x => x.SerialId).ToArray();
        var products = await ConnectionSetups(scope.Request.FarmId)
            .Where(x => serials.Contains(x.StockSerialId) && x.StockSerial.Report.JobId == scope.Job.Id &&
                x.ZoneId == gateway.ZoneId && x.StockSerial.FieldUnavailableAt == null)
            .Join(HardwareProducts, x => x.StockSerial.Device.ProductId, type => type.Id,
                (setup, type) => new { setup.StockSerialId, Product = type })
            .ToDictionaryAsync(x => x.StockSerialId, x => x.Product, ct);
        var pins = new HashSet<string>(); var channels = new HashSet<string>();
        foreach (var selected in input.SetupSensors)
        {
            if (!products.TryGetValue(selected.SerialId, out var product))
                throw new ConflictException("Cảm biến chưa được xác nhận vị trí trong cùng Zone.");
            if (ResolveDriver(product, published) is not { } driver)
                throw new ConflictException("Chưa xác định được driver firmware phù hợp với SKU và ESP8266.");
            var definition = JsonSerializer.Deserialize<JsonElement>(driver.DefinitionJson);
            DynamicSensorRules.Validate(selected, definition, pins, channels);
            var expected = input.Sensors.Single(x => x.SerialId == selected.SerialId).SignalPin;
            if (selected.Pins.Count != 1 || expected is null || DynamicSensorRules.Pin(expected) != DynamicSensorRules.Pin(selected.Pins.Values.Single()))
                throw new ValidationException("GPIO vật lý và firmware phải trùng nhau. Driver nhiều chân cần cấu hình nâng cao.");
        }
    }

    // Called under the existing flight/job locks and SaveCluster transaction; never issues hardware credentials.
    private async Task EnsureSetupIdentityAsync(Scope scope, int serialId, DateTimeOffset now, CancellationToken ct)
    {
        var setup = await ConnectionSetups(scope.Request.FarmId).Include(x => x.StockSerial).ThenInclude(x => x.Device)
            .SingleOrDefaultAsync(x => x.StockSerialId == serialId && x.StockSerial.Report.JobId == scope.Job.Id &&
                x.StockSerial.FieldUnavailableAt == null, ct) ?? throw new ConflictException("Chưa xác nhận vị trí hoặc serial không khả dụng.");
        var product = await HardwareProducts.SingleAsync(x => x.Id == setup.StockSerial.Device.ProductId, ct);
        if (!product.Active || product.DeploymentRole != GatewayTypes.Sensor ||
            InstallationHardwareCatalog.Board(BoardCode(product))?.BoardType != "ESP8266")
            throw new ConflictException("Serial không có profile ESP8266 hợp lệ.");
        if (setup.GatewayId is not null) return;
        var serial = setup.StockSerial.Device.DeviceCode;
        var matches = await db.Gateways.Where(x => x.SerialNumber == serial).ToArrayAsync(ct);
        if (matches.Length > 1) throw new ConflictException("Serial có nhiều Gateway IoT. Quản trị viên cần đối soát.");
        var gateway = matches.SingleOrDefault();
        if (gateway is not null && (!gateway.IsActive || gateway.GatewayType != GatewayTypes.Sensor ||
            await Setups.AnyAsync(x => x.GatewayId == gateway.Id && x.StockSerialId != serialId && x.ReleasedAt == null, ct) ||
            await db.GatewaySensorRegistrations.AnyAsync(x => x.SensorGatewayId == gateway.Id && x.RevokedAt == null, ct)))
            throw new ConflictException("Gateway của serial đã có liên kết khác hoặc không hoạt động.");
        if (gateway is null)
        {
            var code = $"MF01-GW-{serialId}";
            if (await db.Gateways.AnyAsync(x => x.Code == code, ct)) throw new ConflictException("Mã Gateway đã tồn tại với serial khác.");
            gateway = new Gateway { Code = code, Name = product.Title, SerialNumber = serial,
                GatewayType = GatewayTypes.Sensor, Status = "OFFLINE", CreatedAt = now };
            db.Gateways.Add(gateway); await db.SaveChangesAsync(ct);
        }
        setup.GatewayId = gateway.Id;
        await db.SaveChangesAsync(ct);
    }

    private sealed record SetupOptions(Scope Scope, InstallationDeviceSetup? Board, string Serial, string ZoneName,
        InventoryDeviceType Product, FieldConnectionAsset[] Gateways, DeviceSetupSensor[] Sensors, string? BlockedReason);

    private async Task<SetupOptions> SetupOptionsAsync(int jobId, int serialId, int actor, DateTimeOffset now, CancellationToken ct)
    {
        var scope = await ScopeAsync(jobId, actor, false, ct);
        if (!scope.Technician && !scope.Admin) throw AccessDeniedException.OutsideScope();
        var board = await ApprovedSerials(jobId).Where(x => x.Id == serialId && x.ReleasedAt == null)
            .Join(HardwareProducts, x => x.Device.ProductId, type => type.Id,
                (serial, type) => new { serial.LineKey, serial.Device.DeviceCode, Product = type })
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Serial không thuộc công việc.");
        var product = board.Product;
        if (InstallationHardwareCatalog.Board(BoardCode(product))?.BoardType != "ESP8266")
            throw new ConflictException("Thiết bị không có profile ESP8266.");
        var layout = await LayoutAsync(scope, ct);
        var line = layout.Lines.SingleOrDefault(x => x.Id == board.LineKey)
            ?? throw new ConflictException("Thiết bị chưa có dòng phân bổ trong phương án lắp đặt hiện hành.");
        var setup = await Setups.AsNoTracking().SingleOrDefaultAsync(x => x.StockSerialId == serialId && x.ReleasedAt == null, ct);
        var assets = await ConnectionAssetsAsync(scope, layout, now, ct);
        var pi = assets.Where(x => x.View.Kind == "UAV_GATEWAY" && x.View.CanConnectSensors).Select(x => x.View).ToArray();
        var sensors = new List<DeviceSetupSensor>();
        var published = await PublishedDriversAsync(await InstalledReportAsync(setup?.GatewayId, ct), ct);
        foreach (var asset in assets.Where(x => x.View.Kind == "SENSOR" && x.View.ZoneId == line.ZoneId && !x.View.ExistingRental))
        {
            var driver = ResolveDriver(asset.Product, published);
            sensors.Add(new(asset.View.SerialId, asset.View.Serial, asset.View.Name, asset.View.DriverCode,
                driver is null ? null : JsonSerializer.Deserialize<JsonElement>(driver.DefinitionJson),
                driver is null ? "Chờ bản phát hành driver firmware và thông tin tương thích của ESP8266." : null));
        }
        string? blocked = !scope.Technician ? "Chỉ KTV đang được phân công được thiết lập." :
            scope.Job.Status != InstallationJobStatus.IN_PROGRESS ? "Công việc không còn cho phép thiết lập." :
            setup?.Latitude is null || setup.ZoneId is null ? "Chưa xác nhận vị trí ESP8266." :
            pi.Length == 0 ? ConfirmPiFirst : null;
        try { await RequireInstallationAsync(jobId, ct); } catch (ConflictException e) { blocked ??= e.Message; }
        return new(scope, setup, board.DeviceCode, layout.Zones.SingleOrDefault(x => x.Id == line.ZoneId)?.Name ?? "Chưa có Zone",
            product, pi, sensors.ToArray(), blocked);
    }

    public async Task<(DeviceSetupView View, InstallationBootstrapTarget? Target)> DeviceSetupAsync(
        int jobId, int serialId, int actor, DateTimeOffset now, CancellationToken ct)
    {
        var (scope, setup, serial, zoneName, product, pi, sensors, blocked) = await SetupOptionsAsync(jobId, serialId, actor, now, ct);
        var config = await Configurations.AsNoTracking().Where(x => x.JobId == jobId && x.SensorGatewaySetup.StockSerialId == serialId && x.SupersededAt == null)
            .OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
        var reg = setup?.GatewayId is int gatewayId ? await db.GatewaySensorRegistrations.AsNoTracking().Include(x => x.UavGateway)
            .SingleOrDefaultAsync(x => x.SensorGatewayId == gatewayId && x.RevokedAt == null, ct) : null;
        var version = config is null ? null : ConfigurationView(config);
        var transferring = reg is not null && version is not null &&
            version.Configuration.NodeCode == $"MF01-SG-{reg.SensorGatewayId}-R{serialId}";
        var report = reg is null ? null : await db.Set<GatewayDriverReport>().AsNoTracking()
            .Where(x => x.SourceGatewayId == reg.SensorGatewayId && x.GatewayId == reg.UavGatewayId && !x.DemoMode &&
                (!transferring || x.LastReportedAt >= reg.RegisteredAt))
            .OrderByDescending(x => x.LastReportedAt).FirstOrDefaultAsync(ct);
        var dynamic = setup is null ? null : await db.Set<SensorConfigurationRevision>().AsNoTracking()
            .Where(x => x.JobId == jobId && x.SensorGatewaySetupId == setup.Id).OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
        var receipt = dynamic is null ? null : await db.Set<SensorProvisioningReceipt>().AsNoTracking()
            .Where(x => x.ConfigurationId == dynamic.Id).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var needsPiKey = pi.Length == 1 && !await db.Set<GatewayCredential>().AnyAsync(c => c.IsActive && c.RevokedAt == null &&
            Setups.Any(s => s.StockSerialId == pi[0].SerialId && s.ReleasedAt == null && s.GatewayId == c.GatewayId), ct);
        var currentDynamic = dynamic is not null && version is not null && dynamic.SavedAt >= version.SavedAt &&
            reg is not null && await ProvisioningCurrentAsync(dynamic, reg.UavGatewayId, now, ct) &&
            (version.Configuration.SetupSensors is not { } desired ||
                AutomaticWiring.SameIntent(desired, DynamicView(dynamic).Configuration));
        if (!currentDynamic) receipt = null;
        var currentApplied = currentDynamic && reg is not null && dynamic is not null &&
            MatchesAppliedReceipt(receipt, dynamic, reg.UavGatewayId, reg.SensorGatewayId);
        var managed = scope.Crop is null && scope.Expansion is null && scope.Request.RentalSupplementId is null &&
            version?.Configuration.SetupSensors is { Length: > 0 };
        var ground = version?.Configuration.CommissioningScope == "GROUND_COMMISSIONING";
        var checks = new List<DeviceSetupCheck>
        {
            new("revision", "Cấu hình động", currentDynamic ? "SUCCESS" : "WAITING",
                currentDynamic ? $"Phiên bản {dynamic!.Version}" : "Chờ Pi đồng bộ khả năng hỗ trợ của ESP8266."),
            new("identity", "Liên kết Gateway và Sensor Node", reg is null ? "ACTION_REQUIRED" : "SUCCESS", reg is null ? "Lưu và chuẩn bị cấu hình để tạo liên kết." : null),
            new("pi", "Raspberry Pi kết nối Backend", reg?.UavGateway.LastSeenAt is DateTimeOffset seen && seen <= now && seen > now.AddMinutes(-2) ? "SUCCESS" : "WAITING", "Dựa trên heartbeat gần nhất.", reg?.UavGateway.LastSeenAt),
            new("capability", "Đăng ký, xác thực và capability ESP8266", report is not null && report.LastReportedAt <= now && report.LastReportedAt > now.AddMinutes(-2) ? "SUCCESS" : "WAITING", report is null ? "Chờ ESP kết nối và báo capability thật." : "Capability không thay thế ACK cấu hình.", report?.LastReportedAt),
            new("configuration", "ESP8266 áp dụng cấu hình", currentApplied ? "SUCCESS" : receipt?.Status == "ERROR" ? "ERROR" : "WAITING", receipt?.ErrorCode, receipt?.AcknowledgedAt),
            new("readings", "Kết quả đo từng cảm biến", "ACTION_REQUIRED", ground
                ? "Chưa có đối soát mẫu đo mặt đất. ACK cấu hình không xác nhận số liệu hoặc kiểm thử bay."
                : "Chuyển sang Kiểm thử lắp đặt để chạy kiểm thử và xem kết quả đo có xác thực; lưu cấu hình không phải kết quả đo.")
        };
        InstallationBootstrapTarget? target = null;
        if (blocked is null && reg is not null && config is not null)
        {
            try { target = await BootstrapTargetAsync(scope, serialId, now, ct); }
            catch (Exception e) when (e is ConflictException or AccessDeniedException) { /* Readiness only. */ }
        }
        if (target?.RequiresWirelessTransfer == true)
            checks.Add(new("wirelessTransfer", "Tái cấp phát sang Raspberry Pi khác", currentApplied ? "SUCCESS" : "WAITING",
                currentApplied ? "Đã áp dụng cấu hình mới. Dữ liệu cũ được giữ riêng." : report is not null
                    ? "Đã nhận thông tin phần cứng. Chờ xác nhận cấu hình mới."
                    : "Đối chiếu sê-ri. Khi ESP8266 đã khởi động, giữ FLASH khoảng 3 giây rồi thả để mở ghép nối. Không nhấn RST."));
        else if (transferring)
            checks.Add(new("redeployment", "Tái cấp phát qua Raspberry Pi", currentApplied ? "SUCCESS" : "WAITING",
                currentApplied ? "ESP8266 đã xác nhận cấu hình mới. Dữ liệu cũ được giữ riêng." :
                "Bật đúng Pi và ESP8266 đã ghép trước đây, giữ nguyên Wi-Fi. Chờ Pi xác thực và ESP khởi động lại. Nếu vẫn chờ, kiểm tra firmware hỗ trợ tái cấp phát và khóa đã lưu trên Pi."));
        if (needsPiKey)
            checks.Add(new("piCredential", "Xác thực Raspberry Pi", "ACTION_REQUIRED",
                "Đã liên kết Raspberry Pi. Bộ phận kỹ thuật cần cấp khóa truy cập trước khi bay."));
        if (managed)
            checks.Add(new("piManagedEsp", "ESP8266 qua Raspberry Pi", currentApplied ? "SUCCESS" : "WAITING",
                currentApplied ? "ESP8266 đã áp dụng cấu hình qua Raspberry Pi." :
                report is null ? "Chờ ESP8266 ghép nối và đăng ký với Raspberry Pi." : "Chờ ESP8266 xác nhận cấu hình qua Raspberry Pi."));
        else if (scope.Crop is null && scope.Expansion is null && scope.Request.RentalSupplementId is null &&
            config is not null && reg is not null && config.SensorGatewayAcknowledgedAt is null &&
            Draft((await LatestTripAsync(jobId, ct)).ReportDraftJson)?.Report.Wiring?.Any(w => w.GatewaySerialId == serialId) == true)
            checks.Add(new("setupPending", "Cấu hình ESP8266", "ACTION_REQUIRED",
                "Đã lưu đấu nối. Kiểm tra driver cảm biến và lưu lại chân kết nối để chuẩn bị cấu hình qua Raspberry Pi."));
        else if (config is not null && reg is not null && config.SensorGatewayAcknowledgedAt is null &&
            !await db.GatewayCredentials.AnyAsync(c => c.GatewayId == reg.SensorGatewayId && c.IsActive && c.RevokedAt == null, ct))
            checks.Add(new("credential", "Xác thực Sensor Gateway", "ACTION_REQUIRED",
                "ESP8266 dùng kết nối trực tiếp. Liên hệ quản trị viên kiểm tra khóa truy cập máy chủ."));
        if (config is not null && !ground)
        {
            var test = (await TestsAsync(jobId, actor, now, ct)).FirstOrDefault(x => x.ResultCurrent == true && x.FromCurrentTrip == true);
            var passed = test is { State: InstallationTestState.Synchronized, Snapshot.IsPartial: false, Results.Length: > 0 } &&
                test.Results.All(r => r.Status == InstallationTestSensorStatus.Passed);
            checks.Add(new("installationTest", "Kiểm thử lắp đặt", passed ? "SUCCESS" : "WAITING",
                passed ? "Kiểm thử đạt" : "Chưa có kết quả đạt cho toàn bộ cấu hình hiện tại."));
            foreach (var sensor in Read<FieldClusterConfiguration>(config.PayloadJson).Sensors)
            {
                var result = test?.Results?.SingleOrDefault(x => x.Target.SetupId == sensor.SetupId && x.Target.Serial == sensor.Serial);
                checks.Add(new("sensor-" + sensor.SerialId, "Kết quả đo " + sensor.Serial,
                    result?.Status == InstallationTestSensorStatus.Passed ? "SUCCESS" : result is null ? "WAITING" : "ERROR",
                    result is null ? "Chưa có kết quả kiểm thử hiện hành." : result.Observations.Count + " bản ghi; " + result.Status,
                    test?.PreparedAt));
            }
        }
        var view = new DeviceSetupView(jobId, serialId, scope.Job.Revision, scope.Request.Farm.Name, zoneName, serial, product.Title,
            BoardCode(product), blocked is null, blocked, pi, sensors, version, checks.ToArray());
        return (view, target);
    }

    public Task<InstallationBootstrapTarget[]> ManagedSetupTargetsAsync(int gatewayId, DateTimeOffset now, CancellationToken ct)
        => ManagedSetupTargetsForJobAsync(gatewayId, null, now, ct);

    private async Task<InstallationBootstrapTarget[]> ManagedSetupTargetsForJobAsync(int gatewayId, int? jobId, DateTimeOffset now, CancellationToken ct)
    {
        var jobs = await Configurations.AsNoTracking().Where(x => (!jobId.HasValue || x.JobId == jobId) &&
            x.Registration.UavGatewayId == gatewayId && x.SupersededAt == null &&
            x.Job.Status == InstallationJobStatus.IN_PROGRESS && x.SavedByUserId == x.Job.TechnicianId).Where(x => x.JobId != null).Select(x => x.JobId!.Value).Distinct().ToArrayAsync(ct);
        var result = new List<InstallationBootstrapTarget>();
        foreach (var job in jobs)
        {
            InstallationBootstrapTarget[] targets;
            try { targets = await InstallationBootstrapTargetsAsync(job, gatewayId, now, ct); }
            catch (Exception e) when (e is ConflictException or AccessDeniedException or NotFoundException) { continue; }
            if (targets.Length == 0) continue;
            var serials = targets.Select(x => x.SerialId).ToArray();
            var rows = await Configurations.AsNoTracking()
                .Where(x => x.JobId == job && serials.Contains(x.SensorGatewaySetup.StockSerialId) && x.SupersededAt == null)
                .Select(x => new { x.SensorGatewaySetup.StockSerialId, x.PayloadJson, x.SavedByUserId, x.Job!.TechnicianId })
                .ToDictionaryAsync(x => x.StockSerialId, ct);
            foreach (var target in targets)
                if (rows.TryGetValue(target.SerialId, out var row) && row.SavedByUserId == row.TechnicianId &&
                    Read<FieldClusterConfiguration>(row.PayloadJson).SetupSensors is not null)
                    result.Add(target);
        }
        return result.ToArray();
    }

    public async Task<DynamicSensorRevision> ReconcileSetupAsync(int gatewayId, int jobId, int serialId, DateTimeOffset now, CancellationToken ct)
    {
        if (!(await ManagedSetupTargetsForJobAsync(gatewayId, jobId, now, ct)).Any(x => x.JobId == jobId && x.SerialId == serialId))
            throw AccessDeniedException.OutsideScope();
        var row = await Configurations.AsNoTracking().SingleAsync(x => x.JobId == jobId && x.SensorGatewaySetup.StockSerialId == serialId && x.SupersededAt == null, ct);
        var desired = Read<FieldClusterConfiguration>(row.PayloadJson).SetupSensors!;
        var actor = row.SavedByUserId;
        var view = await ReadDynamicSensorsAsync(jobId, serialId, actor, now, 1, ct);
        if (!view.CanEdit) throw new ConflictException(view.BlockedReason ?? "Chờ capability phù hợp.");
        if (view.History.FirstOrDefault() is { } latest && latest.SavedAt >= row.SavedAt)
        {
            var normalized = desired.OrderBy(x => x.SerialId).Select(x => x with
                { Pins = x.Pins.ToDictionary(p => p.Key, p => DynamicSensorRules.Pin(p.Value)) }).ToArray();
            var applied = latest.Configuration.Sensors.OrderBy(x => x.SerialId).Select(x => new DynamicSensorInput(
                x.SerialId, x.Pins, x.Channels, x.SamplingIntervalMs, x.Configuration)).ToArray();
            if (DynamicSensorRules.Canonical(JsonSerializer.SerializeToElement(normalized, Json)) !=
                DynamicSensorRules.Canonical(JsonSerializer.SerializeToElement(applied, Json)))
                throw new ConflictException("Có cấu hình nâng cao mới hơn. KTV cần xác nhận lại thiết lập trước khi tự động áp dụng.");
        }
        return await SaveDynamicSensorsCoreAsync(jobId, serialId, actor,
            new(view.JobRevision, view.History.FirstOrDefault()?.Version ?? 0, desired, 2), now, ct, row.PayloadHash);
    }
}
