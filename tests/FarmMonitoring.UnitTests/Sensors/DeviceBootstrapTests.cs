using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Sensors;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using static FarmMonitoring.UnitTests.SyncRetryTests;

namespace FarmMonitoring.UnitTests;

public class DeviceBootstrapTests
{
    private static DeviceBootstrap Valid() => new() { SchemaVersion = 1, DeviceCode = "ESP-1", NodeId = 5,
        FarmId = 3, ZoneId = 4, GatewaySsid = "Test AP", GatewayPassword = "test wifi password",
        GatewayBaseUrl = "http://192.168.7.1", DeviceSecret = "test-collection",
        ProvisioningSecret = "test-provisioning-key-at-least-32-characters" };

    [Theory]
    [InlineData("schema")][InlineData("identity")][InlineData("wifi")][InlineData("url")]
    [InlineData("secret")][InlineData("shared")][InlineData("control")]
    public void Rejects_invalid_bootstrap_without_echoing_secrets(string invalid)
    {
        var input = Valid();
        switch (invalid)
        {
            case "schema": input.SchemaVersion = 2; break;
            case "identity": input.NodeId = 0; break;
            case "wifi": input.GatewayPassword = "short"; break;
            case "url": input.GatewayBaseUrl = "http://user:secret@192.168.7.1"; break;
            case "secret": input.ProvisioningSecret = "short"; break;
            case "shared": input.DeviceSecret = input.ProvisioningSecret; break;
            case "control": input.DeviceCode = "ESP\n1"; break;
        }
        var error = Assert.Throws<BusinessRuleException>(input.Validate);
        Assert.DoesNotContain(input.DeviceSecret, error.Message);
        Assert.DoesNotContain(input.ProvisioningSecret, input.ToString()!);
    }

    [Fact]
    public async Task Publish_and_repeat_read_preserve_existing_credentials()
    {
        var (service, store) = Service();
        var input = Valid();
        await service.PublishAsync(1, 1, 2, input, default);
        Assert.Same(input, await service.ReadAsync(5, default));
        Assert.Same(input, await service.ReadAsync(5, default));
        Assert.Equal(1, store.Writes);
    }

    [Theory]
    [InlineData("gateway")][InlineData("node")][InlineData("farm")][InlineData("zone")][InlineData("code")][InlineData("source")]
    public async Task Publication_rejects_foreign_identity_without_writing(string mismatch)
    {
        var (service, store) = Service(); var input = Valid();
        if (mismatch == "node") input.NodeId++;
        if (mismatch == "farm") input.FarmId++;
        if (mismatch == "zone") input.ZoneId++;
        if (mismatch == "code") input.DeviceCode = "OTHER";
        await Assert.ThrowsAsync<AccessDeniedException>(() => service.PublishAsync(1, mismatch == "gateway" ? 9 : 1,
            mismatch == "source" ? 9 : 2, input, default));
        Assert.Equal(0, store.Writes);
    }

    [Theory]
    [InlineData("missing")][InlineData("expired")][InlineData("future")][InlineData("wrong-node")]
    public async Task Missing_or_stale_configuration_fails_closed(string reason)
    {
        var (service, store) = Service();
        if (reason != "missing") await service.PublishAsync(1, 1, 2, Valid(), default);
        if (reason == "expired") store.Value!.PublishedAt = DateTimeOffset.UtcNow.AddHours(-25);
        if (reason == "future") store.Value!.PublishedAt = DateTimeOffset.UtcNow.AddHours(1);
        if (reason == "wrong-node") store.Value!.Configuration.NodeId = 9;
        await Assert.ThrowsAsync<ConflictException>(() => service.ReadAsync(5, default));
    }

    [Theory]
    [InlineData(false, false)][InlineData(true, true)]
    public async Task Unauthorized_or_pending_device_reads_never_touch_secret_storage(bool admin, bool pending)
    {
        var (service, store) = Service(admin, pending);
        await Assert.ThrowsAsync<AccessDeniedException>(() => service.ReadAsync(5, default));
        Assert.Equal(0, store.Reads);
    }

    private static (DeviceBootstrapService Service, Store Store) Service(bool admin = true, bool pending = false)
    {
        var registration = AuthorizedRegistration(new CollectionTargetResponse(2, "SG-2", 5, "ESP-1", 3, 4)).Service;
        var current = Proxy<ICurrentUser>((method, _) => method.Name == "get_UserId" ? 1 : throw new NotSupportedException());
        var user = new User { Id = 1, UserRoles = [new UserRole { Role = new Role { Name = admin ? RoleNames.FarmAdministrator : RoleNames.FarmOwner } }] };
        var users = Proxy<IAuthRepository>((_, _) => Task.FromResult<User?>(user));
        var farms = Proxy<IFarmAccessRepository>((_, _) => Task.FromResult<ResourceFarm?>(new(3, PendingExpansion: pending)));
        var store = new Store();
        return (new(store, registration, new(farms, users, current), TimeProvider.System), store);
    }

    private sealed class Store : IDeviceBootstrapStore
    {
        public StoredDeviceBootstrap? Value; public int Reads; public int Writes;
        public Task SaveAsync(StoredDeviceBootstrap value, CancellationToken ct) { Value = value; Writes++; return Task.CompletedTask; }
        public Task<StoredDeviceBootstrap?> ReadAsync(int nodeId, CancellationToken ct) { Reads++; return Task.FromResult(Value); }
    }
}
