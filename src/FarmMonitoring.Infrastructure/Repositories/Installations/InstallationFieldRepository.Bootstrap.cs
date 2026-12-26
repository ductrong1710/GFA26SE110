using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    private async Task<InstallationBootstrapTarget> BootstrapTargetAsync(Scope scope, int serialId, DateTimeOffset now, CancellationToken ct,
        GroundPreview? preview = null)
    {
        if (scope.Job.Status != InstallationJobStatus.IN_PROGRESS)
            throw new ConflictException("Công việc không còn ở trạng thái cho phép thiết lập ESP8266.");
        if (preview is null) await RequireInstallationAsync(scope.Job.Id, ct);
        if (scope.Crop is not null) CropConversionInstallation.RequireReady(scope.Crop, now);
        var board = await ConnectionSetups(scope.Request.FarmId).AsNoTracking()
            .Include(x => x.StockSerial).ThenInclude(x => x.Device)
            .Where(x => x.StockSerialId == serialId && x.StockSerial.Report.JobId == scope.Job.Id)
            .Join(HardwareProducts, x => x.StockSerial.Device.ProductId, type => type.Id,
                (setup, type) => new { Setup = setup, Product = type,
                    ZoneMatches = db.Zones.Any(zone => zone.Id == setup.ZoneId && zone.FarmId == scope.Request.FarmId) })
            .SingleOrDefaultAsync(ct)
            ?? throw new ConflictException("Serial không thuộc thiết bị đã cấp và xác nhận của công việc, hoặc đã thu hồi.");
        var setup = board.Setup;
        var product = board.Product;
        if (!product.Active || product.DeploymentRole != GatewayTypes.Sensor ||
            InstallationHardwareCatalog.Board(BoardCode(product))?.BoardType != "ESP8266")
            throw new ConflictException("Thiết bị không có hardware profile ESP8266 tương thích.");
        if (setup.Latitude is null || setup.Longitude is null || setup.ZoneId is not int zoneId)
            throw new ConflictException("Cần xác nhận vị trí Sensor Gateway trong Zone trước khi thiết lập ESP8266.");
        if (!board.ZoneMatches)
            throw AccessDeniedException.OutsideScope();
        var registration = await db.GatewaySensorRegistrations.AsNoTracking()
            .Where(x => x.SensorGatewayId == setup.GatewayId && x.RevokedAt == null)
            .Select(x => new
            {
                x.Id, x.UavGatewayId, x.SensorGatewayId, x.SensorNodeId,
                SensorGateway = new { x.SensorGateway.GatewayType, x.SensorGateway.IsActive },
                UavGateway = new { x.UavGateway.GatewayType, x.UavGateway.IsActive },
                SensorNode = new { x.SensorNode.IsActive, x.SensorNode.ZoneId, x.SensorNode.DeviceCode }
            }).SingleOrDefaultAsync(ct)
            ?? throw new ConflictException("Chưa liên kết Sensor Node. Hãy lưu Cấu hình cảm biến cho đúng cặp Gateway trước.");
        if (registration.SensorGateway.GatewayType != GatewayTypes.Sensor || !registration.SensorGateway.IsActive ||
            registration.UavGateway.GatewayType != GatewayTypes.Uav || !registration.UavGateway.IsActive ||
            !registration.SensorNode.IsActive || registration.SensorNode.ZoneId != zoneId)
            throw AccessDeniedException.OutsideScope();
        // Installation setup does not require operational rental activation. Reused Pi assets still require their existing entitlement.
        var piSetup = await ConnectionSetups(scope.Request.FarmId).AsNoTracking()
            .Where(x => x.GatewayId == registration.UavGatewayId)
            .Select(x => new { x.Id, x.StockSerialId, x.StockSerial.Report.JobId }).SingleOrDefaultAsync(ct);
        if (piSetup is null || piSetup.StockSerialId == serialId)
            throw new ConflictException("Pi chưa được cấp hoặc liên kết hợp lệ cho công việc.");
        if (piSetup.JobId != scope.Job.Id && !await CanReuseGatewayAsync(scope.Request, registration.UavGatewayId, now, ct))
            throw AccessDeniedException.OutsideScope();
        var configuration = preview?.Cluster ?? await Configurations.AsNoTracking().Include(x => x.Job).ThenInclude(x => x.InstallationRequest)
            .Include(x => x.Registration).ThenInclude(x => x.UavGateway)
            .Include(x => x.UavGatewaySetup).ThenInclude(x => x.StockSerial).ThenInclude(x => x.Report)
            .SingleOrDefaultAsync(x => x.JobId == scope.Job.Id && x.SensorGatewaySetupId == setup.Id &&
                x.UavGatewaySetupId == piSetup.Id && x.RegistrationId == registration.Id && x.SupersededAt == null, ct);
        if (configuration is null || configuration.JobId != scope.Job.Id || configuration.SensorGatewaySetupId != setup.Id ||
            configuration.UavGatewaySetupId != piSetup.Id || configuration.RegistrationId != registration.Id ||
            configuration.SupersededAt != null || preview is null && !await ConfigurationCurrentAsync(configuration, now, ct))
            throw new ConflictException("Cần lưu Cấu hình cảm biến hiện hành cho đúng serial, Node và cặp Gateway trước khi publish bootstrap.");
        if (!scope.Request.Farm.IsActive &&
            !await PendingFarmTargetAsync(scope, configuration, setup, zoneId, registration.UavGatewayId, ct))
            throw AccessDeniedException.OutsideScope();
        var snapshot = Read<FieldClusterConfiguration>(configuration.PayloadJson);
        if (snapshot.SetupSensors is not null && configuration.SavedByUserId != scope.Job.TechnicianId)
            throw new ConflictException("Phân công đã đổi. KTV hiện tại cần xác nhận lại thiết lập.");
        if (snapshot.FarmId != scope.Request.FarmId || snapshot.ZoneId != zoneId || snapshot.NodeCode != registration.SensorNode.DeviceCode ||
            snapshot.SensorGatewaySerialId != serialId || snapshot.UavGatewaySerialId != piSetup.StockSerialId ||
            snapshot.Latitude != setup.Latitude || snapshot.Longitude != setup.Longitude)
            throw new ConflictException("Mapping hoặc vị trí đã đổi. Cần lưu lại Cấu hình cảm biến trước khi thiết lập ESP8266.");
        var target = new InstallationBootstrapTarget(scope.Job.Id, serialId, registration.UavGatewayId, registration.SensorGatewayId,
            registration.SensorNodeId, registration.SensorNode.DeviceCode, scope.Request.FarmId, zoneId);
        if (target.SensorNodeCode != $"MF01-SG-{target.SensorGatewayId}-R{serialId}") return target;
        var old = await GatewayRedeployment.PreviousEnrollmentAsync(db, setup.Id, target.SensorGatewayId, target.GatewayId, ct)
            ?? throw new ConflictException("Không xác định được lần thu hồi của ESP8266.");
        return old.GatewayId == target.GatewayId
            ? target with { PreviousEnrollment = old }
            : target with { TransferSource = old };
    }

    public async Task<InstallationBootstrapTarget> InstallationBootstrapTargetAsync(int jobId, int serialId, int actor, DateTimeOffset now, CancellationToken ct)
    {
        var scope = await ScopeAsync(jobId, actor, false, ct);
        if (!scope.Technician) throw AccessDeniedException.OutsideScope();
        return await BootstrapTargetAsync(scope, serialId, now, ct);
    }

    public async Task<InstallationBootstrapTarget[]> InstallationBootstrapTargetsAsync(int jobId, int gatewayId, DateTimeOffset now, CancellationToken ct)
    {
        var job = await db.InstallationJobs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == jobId, ct)
            ?? throw AccessDeniedException.OutsideScope();
        // Validate the assigned technician and the same installation rules, without impersonating a web principal.
        var scope = await ScopeAsync(jobId, job.TechnicianId, false, ct, includeLayout: false);
        if (!scope.Technician) throw AccessDeniedException.OutsideScope();
        var serials = await ConnectionSetups(scope.Request.FarmId).AsNoTracking()
            .Where(x => x.StockSerial.Report.JobId == jobId && db.GatewaySensorRegistrations.Any(reg =>
                reg.SensorGatewayId == x.GatewayId && reg.UavGatewayId == gatewayId && reg.RevokedAt == null))
            .Select(x => x.StockSerialId).ToArrayAsync(ct);
        var targets = new List<InstallationBootstrapTarget>();
        foreach (var serial in serials)
        {
            try { targets.Add(await BootstrapTargetAsync(scope, serial, now, ct)); }
            catch (ConflictException) { /* An incomplete sibling must not authorize or block another target. */ }
        }
        return targets.Where(x => x.GatewayId == gatewayId).ToArray();
    }

    private async Task<FieldBootstrapAvailability[]> BootstrapAvailabilityAsync(Scope scope, ConnectionAsset[] assets, DateTimeOffset now, CancellationToken ct)
    {
        var candidates = await db.Set<InstallationStockSerial>().AsNoTracking()
            .Where(x => x.Report.JobId == scope.Job.Id && x.ReleasedAt == null)
            .Join(db.Set<InventoryDeviceType>(), x => x.Device.ProductId, type => type.Id,
                (serial, type) => new { serial.Id, type.DeploymentRole, type.SensorBoardCode }).ToArrayAsync(ct);
        var result = new List<FieldBootstrapAvailability>();
        foreach (var candidate in candidates.Where(x => x.DeploymentRole == GatewayTypes.Sensor &&
            InstallationHardwareCatalog.Board(x.SensorBoardCode ?? InstallationHardwareCatalog.NodeMcu)?.BoardType == "ESP8266"))
        {
            string? blocked = !scope.Technician ? "Chỉ kỹ thuật viên đang được phân công công việc được sao chép cấu hình tại đây." : null;
            if (blocked is null)
            {
                try
                {
                    if ((await BootstrapTargetAsync(scope, candidate.Id, now, ct)).RequiresWirelessTransfer)
                        blocked = "Chuyển ESP8266 sang Pi khác bằng ghép nối không dây trong bước thiết lập.";
                }
                catch (ConflictException error) { blocked = error.Message; }
                catch (AccessDeniedException) { blocked = "Mapping Farm/Zone/Gateway không hợp lệ hoặc quyền đã thay đổi."; }
            }
            result.Add(new(candidate.Id, "ESP8266", blocked is null, blocked));
        }
        foreach (var asset in assets.Select(x => x.View).Where(x => x.Kind == "SENSOR_GATEWAY" &&
            InstallationHardwareCatalog.Board(x.SensorBoardCode)?.BoardType == "ESP8266" && !result.Any(r => r.SerialId == x.SerialId)))
            result.Add(new(asset.SerialId, "ESP8266", false,
                "Thiết bị giữ lại từ công việc cũ chưa thuộc phạm vi cấp bootstrap của công việc này. Cần người quản trị kiểm tra quy trình tái cấp phát."));
        return result.ToArray();
    }
}
