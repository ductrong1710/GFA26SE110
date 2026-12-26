using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.Sensors;
using static FarmMonitoring.UnitTests.SyncRetryTests;

namespace FarmMonitoring.UnitTests;

public sealed class EspPairingTests
{
    private InstallationBootstrapTarget target = new(41, 99, 1, 2, 5, "ESP-1", 3, 4);
    private readonly Clock clock = new();
    private bool granted = true;
    private int revision = 1;

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Dictionary<int, StoredDeviceBootstrap> records = [];

    private void Transfer()
    {
        target = target with { TransferSource = new PreviousEnrollment(1, "OLD", 8, 9) { GatewayId = 10 } };
        records[1] = new() { GatewayId = 10, SensorGatewayId = 2, PublishedAt = clock.Now.AddDays(-30),
            Configuration = Settings(1, "OLD", 8, 9, 'a') };
        records[5] = new() { GatewayId = 1, SensorGatewayId = 2, InstallationJobId = 41, InstallationSerialId = 99,
            PublishedAt = clock.Now, Configuration = Settings(5, "ESP-1", 3, 4, 'b') };
    }

    private static DeviceBootstrap Settings(int node, string code, int farm, int zone, char key) => new()
    {
        SchemaVersion = 1, NodeId = node, DeviceCode = code, FarmId = farm, ZoneId = zone,
        GatewaySsid = "test", GatewayPassword = "example-test", GatewayBaseUrl = "http://192.168.4.1",
        DeviceSecret = new string(key, 64), ProvisioningSecret = new string(key, 32)
    };

    [Theory]
    [InlineData("lost")]
    [InlineData("wrong-source")]
    [InlineData("wrong-serial")]
    [InlineData("expired")]
    [InlineData("reused-keys")]
    public async Task Transfer_requires_the_exact_retired_board_and_fresh_new_assignment(string reason)
    {
        Transfer();
        if (reason == "lost") records.Remove(1);
        if (reason == "wrong-source") records[1].SensorGatewayId++;
        if (reason == "wrong-serial") records[5].InstallationSerialId++;
        if (reason == "expired") records[5].PublishedAt = clock.Now.AddDays(-2);
        if (reason == "reused-keys") records[5].Configuration.ProvisioningSecret = records[1].Configuration.ProvisioningSecret;
        var svc = Create();
        await svc.PiAsync(1, new("poll"), default);
        await Assert.ThrowsAsync<ConflictException>(() => svc.TechnicianAsync(41, 99, 7, new("start"), default));
    }

    private EspPairingService Create()
    {
        var field = Proxy<IInstallationFieldRepository>((method, args) =>
        {
            if (method.Name == "ManagedSetupTargetsAsync") return Task.FromResult(new[] { target });
            if (!granted || !Equals(args[2], 7)) throw AccessDeniedException.OutsideScope();
            if (method.Name == "InstallationBootstrapTargetAsync") return Task.FromResult(target);
            var cluster = new FieldClusterConfiguration(3, 4, null, 6, "PI", 99, "SG", null, "ESP-1", 1, 2, true, [], SetupSensors: [new(17, [], [], 5000, default)]);
            var version = new FieldConfigurationVersion(10, 41, revision, "hash", cluster, clock.Now, null, null);
            var view = new DeviceSetupView(41, 99, 1, "F", "Z", "SG", "ESP", "ESP8266", true, null, [], [], version, []);
            return Task.FromResult<(DeviceSetupView, InstallationBootstrapTarget?)>((view, target));
        });
        var store = Proxy<IDeviceBootstrapStore>((method, args) => Task.FromResult(records.GetValueOrDefault((int)args[0]!)));
        return new(new EspPairingSessions(), field, clock, store);
    }

    [Fact]
    public async Task Only_recent_poll_from_assigned_gateway_enables_discovery()
    {
        var svc = Create();
        Task<EspPairingView> Start() => svc.TechnicianAsync(41, 99, 7, new("start"), default);
        await svc.PiAsync(2, new("poll"), default);
        await Assert.ThrowsAsync<ConflictException>(Start);
        await svc.PiAsync(1, new("poll"), default);
        clock.Now = clock.Now.AddMinutes(1);
        await Assert.ThrowsAsync<ConflictException>(Start);
        await svc.PiAsync(1, new("poll"), default);
        var scan = await Start();
        Assert.Equal("SCANNING", scan.Status);
        Assert.Equal(scan.SessionId, (await Start()).SessionId);
    }

    [Theory]
    [InlineData("success")]
    [InlineData("transfer")]
    [InlineData("expired")]
    [InlineData("reassigned")]
    [InlineData("changed")]
    [InlineData("cancelled")]
    public async Task Delivery_is_single_use_and_bound_to_both_endpoints_and_current_scope(string scenario)
    {
        if (scenario == "transfer") Transfer();
        var svc = Create();
        await svc.PiAsync(1, new("poll"), default);
        var id = (await svc.TechnicianAsync(41, 99, 7, new("start"), default)).SessionId;
        await Assert.ThrowsAsync<AccessDeniedException>(() => svc.TechnicianAsync(41, 99, 8, new("status", id), default));
        Assert.Equal("IDLE", (await svc.PiAsync(3, new("poll"), default)).Status);
        Task<EspPairingView> Pi(string action) => svc.PiAsync(1, new(action, id, "ABCDEF", ["ABCDEF"], "1234523"), default);
        Task<EspPairingView> Web(string action) => svc.TechnicianAsync(41, 99, 7, new(action, id, "ABCDEF", Pattern: "1234523"), default);
        await Assert.ThrowsAsync<AccessDeniedException>(() => svc.TechnicianAsync(41, 98, 7, new("start"), default));
        await Assert.ThrowsAsync<ConflictException>(() => svc.PiAsync(1, new("found", id, Candidates: ["ABCDEF", "ABCDEF"]), default));
        await Pi("found");
        await Assert.ThrowsAsync<ConflictException>(() => svc.TechnicianAsync(41, 99, 7, new("select", id, "123456"), default));
        await Web("select");
        await Pi("compare");
        await Assert.ThrowsAsync<ConflictException>(() => Pi("authorize"));
        await Assert.ThrowsAsync<ConflictException>(() => svc.TechnicianAsync(41, 99, 7, new("confirm", id, "ABCDEF", Pattern: "1111111"), default));
        await Web("confirm");
        await Assert.ThrowsAsync<ConflictException>(() => svc.PiAsync(1, new("authorize", id, "123456"), default));
        if (scenario == "expired") clock.Now = clock.Now.AddMinutes(6);
        if (scenario == "changed") revision++;
        if (scenario == "cancelled") await Web("cancel");
        if (scenario == "reassigned")
        {
            granted = false;
            await Assert.ThrowsAsync<AccessDeniedException>(() => Pi("authorize"));
            return;
        }
        if (scenario == "transfer")
        {
            var salt = new string('c', 64);
            static string Mac(string text) => Convert.ToHexStringLower(System.Security.Cryptography.HMACSHA256.HashData(
                System.Text.Encoding.ASCII.GetBytes(new string('a', 32)), System.Text.Encoding.ASCII.GetBytes(text)));
            var proof = Mac($"TRANSFER-BOARD-v1\n{id}\nABCDEF\n{salt}\nOLD\n1\n8\n9");
            var request = new EspPairingCommand("authorize", id, "ABCDEF", LinkSalt: salt, BoardProof: proof);
            await Assert.ThrowsAsync<ConflictException>(() => Pi("authorize"));
            await Assert.ThrowsAsync<ConflictException>(() => svc.PiAsync(1, request with { LinkSalt = new string('d', 64) }, default));
            var delivery = await svc.PiAsync(1, request, default);
            Assert.Equal(Mac($"TRANSFER-SAVE-v1\n{proof}\nESP-1\n5\n3\n4\ntest\nexample-test\nhttp://192.168.4.1\n{new string('b', 64)}\n{new string('b', 32)}"), delivery.TransferPermit);
            Assert.DoesNotContain("OLD", System.Text.Json.JsonSerializer.Serialize(delivery));
            Assert.Null((await Web("status")).TransferPermit);
            await Assert.ThrowsAsync<ConflictException>(() => svc.PiAsync(1, request, default));
            Assert.Equal("SAVED", (await Pi("saved")).Status);
        }
        if (scenario == "success")
        {
            Assert.Equal("DELIVER", (await Pi("authorize")).Status);
            Assert.Equal("SAVED", (await Pi("saved")).Status);
        }
        await Assert.ThrowsAsync<ConflictException>(() => Pi("authorize"));
    }
}
