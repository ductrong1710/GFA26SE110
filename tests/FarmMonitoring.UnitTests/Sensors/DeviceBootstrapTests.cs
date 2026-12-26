using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Sensors;
using FarmMonitoring.Application.Features.Installations;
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

    [Fact]
    public async Task A_transfer_permits_destination_publication_but_never_manual_installation_export()
    {
        var (bootstrap, store) = Service();
        var target = new InstallationBootstrapTarget(41, 99, 1, 2, 5, "ESP-1", 3, 4)
        {
            TransferSource = new PreviousEnrollment(1, "OLD", 8, 9) { GatewayId = 10 }
        };
        var field = Proxy<IInstallationFieldRepository>((method, _) => method.Name == "InstallationBootstrapTargetsAsync"
            ? Task.FromResult(new[] { target }) : Task.FromResult(target));
        var service = new InstallationBootstrapService(bootstrap, store, field, TimeProvider.System);
        await service.PublishAsync(41, 1, 2, Valid(), default);
        Assert.Equal(5, store.Value!.Configuration.NodeId);
        await Assert.ThrowsAsync<ConflictException>(() => service.ReadAsync(41, 99, 7, default));
        Assert.Equal(0, store.Reads);
    }

    [Fact]
    public async Task Installation_publish_and_read_keep_schema_and_require_current_scope_every_time()
    {
        var (bootstrap, store) = Service();
        var target = new InstallationBootstrapTarget(41, 99, 1, 2, 5, "ESP-1", 3, 4);
        var authorized = true;
        var field = Proxy<IInstallationFieldRepository>((method, args) =>
        {
            if (!authorized) throw AccessDeniedException.OutsideScope();
            Assert.Equal(41, args[0]);
            if (method.Name == "InstallationBootstrapTargetsAsync") return Task.FromResult(new[] { target });
            Assert.Equal(99, args[1]); Assert.Equal(7, args[2]); return Task.FromResult(target);
        });
        var service = new InstallationBootstrapService(bootstrap, store, field, TimeProvider.System);
        await service.PublishAsync(41, 1, 2, Valid(), default);
        var value = await service.ReadAsync(41, 99, 7, default);
        Assert.Equal(1, value.SchemaVersion); Assert.Equal(5, value.NodeId);
        Assert.Equal(41, store.Value!.InstallationJobId); Assert.Equal(99, store.Value.InstallationSerialId);
        Assert.Equal(1, store.Writes);
        authorized = false;
        await Assert.ThrowsAsync<AccessDeniedException>(() => service.ReadAsync(41, 99, 7, default));
        Assert.Equal(1, store.Reads);
    }

    [Theory]
    [InlineData("job")][InlineData("serial")][InlineData("gateway")][InlineData("source")]
    [InlineData("farm")][InlineData("zone")][InlineData("code")][InlineData("expired")]
    public async Task Installation_read_rejects_stale_or_foreign_publication(string mismatch)
    {
        var (bootstrap, store) = Service();
        var target = new InstallationBootstrapTarget(41, 99, 1, 2, 5, "ESP-1", 3, 4);
        var field = Proxy<IInstallationFieldRepository>((method, _) => method.Name == "InstallationBootstrapTargetsAsync"
            ? Task.FromResult(new[] { target }) : Task.FromResult(target));
        var service = new InstallationBootstrapService(bootstrap, store, field, TimeProvider.System);
        await service.PublishAsync(41, 1, 2, Valid(), default);
        var value = store.Value!;
        switch (mismatch)
        {
            case "job": value.InstallationJobId++; break;
            case "serial": value.InstallationSerialId++; break;
            case "gateway": value.GatewayId++; break;
            case "source": value.SensorGatewayId++; break;
            case "farm": value.Configuration.FarmId++; break;
            case "zone": value.Configuration.ZoneId++; break;
            case "code": value.Configuration.DeviceCode = "OTHER"; break;
            case "expired": value.PublishedAt = DateTimeOffset.UtcNow.AddHours(-25); break;
        }
        await Assert.ThrowsAsync<ConflictException>(() => service.ReadAsync(41, 99, 7, default));
        Assert.Equal(1, store.Writes);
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
