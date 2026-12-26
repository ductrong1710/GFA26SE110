using System.Security.Cryptography;
using System.Text;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;

namespace FarmMonitoring.Application.Features.Sensors;

// The protected source is only a verifier for a retired enrollment. It cannot be copied
// or used as the new bootstrap. Neither gateway needs to contact the other.
internal sealed class EspTransfer
{
    private readonly DeviceBootstrap source;
    private readonly DeviceBootstrap destination;

    private EspTransfer(DeviceBootstrap source, DeviceBootstrap destination)
        => (this.source, this.destination) = (source, destination);

    public static async Task<EspTransfer> LoadAsync(IDeviceBootstrapStore store, InstallationBootstrapTarget target,
        DateTimeOffset now, CancellationToken ct)
    {
        var prior = target.TransferSource ?? throw AccessDeniedException.OutsideScope();
        var old = await store.ReadAsync(prior.SensorNodeId, ct);
        if (old is null || old.PublishedAt > now || old.SensorGatewayId != target.SensorGatewayId ||
            old.GatewayId != prior.GatewayId || old.GatewayId == target.GatewayId ||
            old.Configuration.NodeId != prior.SensorNodeId || old.Configuration.DeviceCode != prior.SensorNodeCode ||
            old.Configuration.FarmId != prior.FarmId || old.Configuration.ZoneId != prior.ZoneId)
            throw new ConflictException("Không xác minh được hồ sơ ESP8266 cũ. Liên hệ quản trị viên đối soát kho cấu hình bảo mật.");
        var next = await store.ReadAsync(target.SensorNodeId, ct);
        if (next is null || next.PublishedAt > now || next.PublishedAt < now.AddHours(-24) ||
            next.GatewayId != target.GatewayId || next.SensorGatewayId != target.SensorGatewayId ||
            next.InstallationJobId != target.JobId || next.InstallationSerialId != target.SerialId ||
            next.Configuration.NodeId != target.SensorNodeId || next.Configuration.DeviceCode != target.SensorNodeCode ||
            next.Configuration.FarmId != target.FarmId || next.Configuration.ZoneId != target.ZoneId)
            throw new ConflictException("Chờ Raspberry Pi mới gửi cấu hình cho đúng công việc và sê-ri.");
        old.Configuration.Validate();
        next.Configuration.Validate();
        if (target.SensorNodeId <= prior.SensorNodeId || target.SensorNodeCode == prior.SensorNodeCode ||
            next.Configuration.ProvisioningSecret == old.Configuration.ProvisioningSecret ||
            next.Configuration.DeviceSecret == old.Configuration.DeviceSecret)
            throw new ConflictException("Cần định danh và khóa ESP8266 riêng cho lần cấp phát mới.");
        return new(old.Configuration, next.Configuration);
    }

    private static string Identity(DeviceBootstrap d)
        => FormattableString.Invariant($"{d.DeviceCode}\n{d.NodeId}\n{d.FarmId}\n{d.ZoneId}");

    private byte[] Sign(string message) =>
        HMACSHA256.HashData(Encoding.UTF8.GetBytes(source.ProvisioningSecret), Encoding.UTF8.GetBytes(message));

    public string Authorize(string session, string chip, string? salt, string? proof)
    {
        static bool Hex(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigitLower);
        if (!Hex(salt) || !Hex(proof) || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(proof!),
            Sign($"TRANSFER-BOARD-v1\n{session}\n{chip}\n{salt}\n{Identity(source)}")))
            throw new ConflictException("ESP8266 không khớp hồ sơ thu hồi hoặc phiên ghép nối.");
        var d = destination;
        return Convert.ToHexStringLower(Sign($"TRANSFER-SAVE-v1\n{proof}\n{Identity(d)}\n{d.GatewaySsid}\n{d.GatewayPassword}\n{d.GatewayBaseUrl}\n{d.DeviceSecret}\n{d.ProvisioningSecret}"));
    }
}
