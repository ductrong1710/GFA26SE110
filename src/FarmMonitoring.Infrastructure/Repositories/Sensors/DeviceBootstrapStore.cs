using System.Security.Cryptography;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Sensors;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class DeviceBootstrapStore(IDataProtectionProvider protection, IConfiguration configuration) : IDeviceBootstrapStore
{
    private string FilePath(int nodeId)
    {
        var directory = configuration["DeviceBootstrap:Directory"];
        if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory))
            throw new ConflictException("Backend chưa cấu hình kho bootstrap bảo mật (DeviceBootstrap:Directory).");
        if (nodeId <= 0) throw new ArgumentOutOfRangeException(nameof(nodeId));
        return Path.Combine(directory, nodeId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".protected");
    }
    public async Task SaveAsync(StoredDeviceBootstrap value, CancellationToken ct)
    {
        var path = FilePath(value.Configuration.NodeId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var cipher = protection.CreateProtector("SmartFarm.DeviceBootstrap.v1").Protect(JsonSerializer.Serialize(value));
            await File.WriteAllTextAsync(temporary, cipher, ct);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    public async Task<StoredDeviceBootstrap?> ReadAsync(int nodeId, CancellationToken ct)
    {
        var path = FilePath(nodeId);
        if (!File.Exists(path)) return null;
        try
        {
            if (new FileInfo(path).Length > 16384) throw new CryptographicException();
            var cipher = await File.ReadAllTextAsync(path, ct);
            return JsonSerializer.Deserialize<StoredDeviceBootstrap>(protection.CreateProtector("SmartFarm.DeviceBootstrap.v1").Unprotect(cipher))
                ?? throw new CryptographicException();
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            throw new ConflictException("Không đọc được cấu hình bootstrap bảo mật. Kiểm tra khóa Data Protection và yêu cầu Pi gửi lại.");
        }
    }
}
