using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Installations;

namespace FarmMonitoring.Application.Features.Sensors;

// Deliberately not a record: generated ToString must not expose credentials.
public sealed class DeviceBootstrap
{
    public int SchemaVersion { get; set; }
    public string DeviceCode { get; set; } = "";
    public int NodeId { get; set; }
    public int FarmId { get; set; }
    public int ZoneId { get; set; }
    public string GatewaySsid { get; set; } = "";
    public string GatewayPassword { get; set; } = "";
    public string GatewayBaseUrl { get; set; } = "";
    public string DeviceSecret { get; set; } = "";
    public string ProvisioningSecret { get; set; } = "";

    public void Validate()
    {
        static bool Text(string? s, int min, int max) => s is not null && s.Length >= min && s.Length <= max && s.All(c => c is >= '!' and <= '~');
        if (SchemaVersion != 1 || NodeId <= 0 || FarmId <= 0 || ZoneId <= 0 ||
            !Text(DeviceCode, 1, 64) || !char.IsAsciiLetterOrDigit(DeviceCode[0]) || DeviceCode.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_' and not '.' and not ':') ||
            GatewaySsid is null || GatewaySsid.Length is < 1 or > 32 || GatewaySsid.Any(c => c is < ' ' or > '~') ||
            GatewayPassword is null || GatewayPassword.Length is < 8 or > 63 || GatewayPassword.Any(c => c is < ' ' or > '~') ||
            !Text(DeviceSecret, 1, 128) || !Text(ProvisioningSecret, 32, 128) ||
            ProvisioningSecret == DeviceSecret || ProvisioningSecret == GatewayPassword || DeviceSecret == GatewayPassword ||
            GatewayBaseUrl is null || GatewayBaseUrl.Length > 192 ||
            !Uri.TryCreate(GatewayBaseUrl, UriKind.Absolute, out var url) || url.Scheme != "http" ||
            url.UserInfo.Length != 0 || url.Query.Length != 0 || url.Fragment.Length != 0 || url.AbsolutePath != "/")
            throw new BusinessRuleException("Cấu hình bootstrap ESP8266 thiếu hoặc không hợp lệ. Kiểm tra trusted-node và Wi-Fi trên Pi.");
    }
}

public sealed class StoredDeviceBootstrap
{
    public int? InstallationJobId { get; set; }
    public int? InstallationSerialId { get; set; }
    public int GatewayId { get; set; }
    public int SensorGatewayId { get; set; }
    public DateTimeOffset PublishedAt { get; set; }
    public DeviceBootstrap Configuration { get; set; } = new();
}

public interface IDeviceBootstrapStore
{
    Task SaveAsync(StoredDeviceBootstrap value, CancellationToken ct);
    Task<StoredDeviceBootstrap?> ReadAsync(int nodeId, CancellationToken ct);
}

public sealed class DeviceBootstrapService(IDeviceBootstrapStore store, GatewaySensorRegistrationService registrations,
    FarmAccessService access, TimeProvider clock)
{
    public async Task PublishAsync(int gatewayId, int authenticatedGateway, int sensorGatewayId, DeviceBootstrap input, CancellationToken ct)
    {
        input.Validate();
        await RequireTarget(gatewayId, authenticatedGateway, sensorGatewayId, input, ct);
        await store.SaveAsync(new() { GatewayId = gatewayId, SensorGatewayId = sensorGatewayId,
            PublishedAt = clock.GetUtcNow(), Configuration = input }, ct);
    }

    public async Task<DeviceBootstrap> ReadAsync(int nodeId, CancellationToken ct)
    {
        await access.EnsureAdministratorAsync(ct);
        await access.EnsureAsync(FarmResource.SensorNode, nodeId, ct);
        var stored = await ReadStoredAsync(nodeId, ct);
        await RequireTarget(stored.GatewayId, stored.GatewayId, stored.SensorGatewayId, stored.Configuration, ct);
        return stored.Configuration;
    }

    internal async Task<StoredDeviceBootstrap> ReadStoredAsync(int nodeId, CancellationToken ct)
    {
        var stored = await store.ReadAsync(nodeId, ct)
            ?? throw new ConflictException("Pi chưa cung cấp cấu hình ESP8266. Quản trị viên cần chạy publish-setup trên Pi với trusted-node và Wi-Fi hiện hành.");
        if (stored.Configuration.NodeId != nodeId || stored.PublishedAt > clock.GetUtcNow() ||
            stored.PublishedAt < clock.GetUtcNow().AddHours(-24))
            throw new ConflictException("Cấu hình bootstrap đã hết hạn. Cần Pi xác nhận lại bằng publish-setup trước khi sao chép.");
        stored.Configuration.Validate();
        return stored;
    }

    private async Task RequireTarget(int gatewayId, int authenticatedGateway, int sensorGatewayId, DeviceBootstrap input, CancellationToken ct)
    {
        var targets = await registrations.AuthorizedTargetsAsync(gatewayId, authenticatedGateway, ct);
        if (!targets.Any(t => t.SensorGatewayId == sensorGatewayId && t.SensorNodeId == input.NodeId &&
            t.SensorNodeCode == input.DeviceCode && t.FarmId == input.FarmId && t.ZoneId == input.ZoneId))
            throw AccessDeniedException.OutsideScope();
    }
}

public sealed class InstallationBootstrapService(DeviceBootstrapService bootstrap, IDeviceBootstrapStore store,
    IInstallationFieldRepository field, TimeProvider clock)
{
    public async Task<DeviceBootstrap> ReadAsync(int jobId, int serialId, int actor, CancellationToken ct)
    {
        var target = await field.InstallationBootstrapTargetAsync(jobId, serialId, actor, clock.GetUtcNow(), ct);
        if (target.RequiresWirelessTransfer)
            throw new ConflictException("ESP8266 chuyển sang Pi khác cần ghép nối không dây với xác nhận trên thiết bị.");
        return await ReadTargetAsync(target, ct);
    }

    public async Task<DeviceSetupView> SetupAsync(int jobId, int serialId, int actor, CancellationToken ct)
    {
        var (view, target) = await field.DeviceSetupAsync(jobId, serialId, actor, clock.GetUtcNow(), ct);
        if (!view.CanEdit || target is null || target.RequiresWirelessTransfer) return view;
        try
        {
            await ReadTargetAsync(target, ct);
            return view with { BootstrapReady = true };
        }
        catch (Exception e) when (e is ConflictException or AccessDeniedException) { return view; }
    }

    private async Task<DeviceBootstrap> ReadTargetAsync(InstallationBootstrapTarget target, CancellationToken ct)
    {
        var stored = await bootstrap.ReadStoredAsync(target.SensorNodeId, ct);
        if (stored.InstallationJobId != target.JobId || stored.InstallationSerialId != target.SerialId || stored.GatewayId != target.GatewayId ||
            stored.SensorGatewayId != target.SensorGatewayId || !Matches(stored.Configuration, target))
            throw new ConflictException("Pi chưa publish bootstrap cho mapping hiện tại của công việc. Chạy publish-setup với --job-id của công việc này.");
        return stored.Configuration;
    }

    public async Task PublishAsync(int jobId, int gatewayId, int sensorGatewayId, DeviceBootstrap input, CancellationToken ct)
    {
        input.Validate();
        var targets = await field.InstallationBootstrapTargetsAsync(jobId, gatewayId, clock.GetUtcNow(), ct);
        var target = targets.SingleOrDefault(x => x.GatewayId == gatewayId && x.SensorGatewayId == sensorGatewayId && Matches(input, x))
            ?? throw AccessDeniedException.OutsideScope();
        await store.SaveAsync(new() { InstallationJobId = jobId, InstallationSerialId = target.SerialId, GatewayId = gatewayId, SensorGatewayId = sensorGatewayId,
            PublishedAt = clock.GetUtcNow(), Configuration = input }, ct);
    }

    private static bool Matches(DeviceBootstrap input, InstallationBootstrapTarget target) =>
        input.NodeId == target.SensorNodeId && input.DeviceCode == target.SensorNodeCode &&
        input.FarmId == target.FarmId && input.ZoneId == target.ZoneId;
}
