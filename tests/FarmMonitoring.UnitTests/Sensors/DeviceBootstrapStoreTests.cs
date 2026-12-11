using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Sensors;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;

namespace FarmMonitoring.UnitTests;

public class DeviceBootstrapStoreTests
{
    [Fact]
    public async Task Protected_store_recovers_after_restart_and_rejects_corruption()
    {
        var directory = Path.Combine(Path.GetTempPath(), "smartfarm-bootstrap-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
                ["DeviceBootstrap:Directory"] = Path.Combine(directory, "payloads") }).Build();
            DeviceBootstrapStore Store() => new(DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(directory, "keys"))), config);
            var stored = new StoredDeviceBootstrap { GatewayId = 1, SensorGatewayId = 2,
                Configuration = new() { NodeId = 5, DeviceSecret = "test-never-store-plaintext", ProvisioningSecret = "test-separate-signing-key" } };
            Assert.Null(await Store().ReadAsync(5, default));
            await Store().SaveAsync(stored, default);
            var path = Path.Combine(directory, "payloads", "5.protected");
            Assert.DoesNotContain(stored.Configuration.DeviceSecret, await File.ReadAllTextAsync(path));
            Assert.DoesNotContain(stored.Configuration.ProvisioningSecret, await File.ReadAllTextAsync(path));
            Assert.Equal(stored.Configuration.DeviceSecret, (await Store().ReadAsync(5, default))!.Configuration.DeviceSecret);
            await Store().SaveAsync(stored, default);
            Assert.Single(Directory.GetFiles(Path.Combine(directory, "payloads")));
            await File.WriteAllTextAsync(path, "corrupted");
            await Assert.ThrowsAsync<ConflictException>(() => Store().ReadAsync(5, default));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task Unconfigured_store_fails_closed()
    {
        var store = new DeviceBootstrapStore(new EphemeralDataProtectionProvider(), new ConfigurationBuilder().Build());
        await Assert.ThrowsAsync<ConflictException>(() => store.ReadAsync(5, default));
    }
}
