using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class GatewayCredentialTests(ApiFactory factory)
{
    [Fact]
    public async Task Sensor_gateway_can_authenticate_and_record_contact_without_a_uav()
    {
        var gateway = await Gateway("SENSOR_GATEWAY");
        using var human = await Login();
        var key = (await Create(human, gateway.Id)).GetProperty("apiKey").GetString()!;
        using var device = Device(gateway.Code, key);
        var response = await Data(await device.PostAsync($"/api/device/gateways/{gateway.Id}/heartbeat", null));
        var metadata = await Data(await human.GetAsync($"/api/gateways/{gateway.Id}"));
        Assert.Equal("ONLINE", metadata.GetProperty("status").GetString());
        Assert.Equal(response.GetProperty("lastSeenAt").GetDateTimeOffset().ToUnixTimeMilliseconds(),
            metadata.GetProperty("lastSeenAt").GetDateTimeOffset().ToUnixTimeMilliseconds());
        Assert.Equal(JsonValueKind.Null, metadata.GetProperty("uavId").ValueKind);
    }

    [Fact]
    public async Task Heartbeat_authenticates_device_and_catalog_expires_contact()
    {
        var gateway = await Gateway();
        using var human = await Login();
        var key = (await Create(human, gateway.Id)).GetProperty("apiKey").GetString()!;
        using var device = Device(gateway.Code, key);
        var path = $"/api/device/gateways/{gateway.Id}/heartbeat";
        Assert.Equal("OFFLINE", (await Data(await human.GetAsync($"/api/gateways/{gateway.Id}"))).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await human.PostAsync(path, null)).StatusCode);
        using var wrong = Device(gateway.Code, "invalid-key");
        Assert.Equal(HttpStatusCode.Unauthorized, (await wrong.PostAsync(path, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await device.PostAsync($"/api/device/gateways/{gateway.Id + 10000}/heartbeat", null)).StatusCode);
        var beat = await Data(await device.PostAsync(path, null));
        Assert.Equal("ONLINE", beat.GetProperty("status").GetString());
        Assert.Equal("ONLINE", (await Data(await human.GetAsync($"/api/gateways/{gateway.Id}"))).GetProperty("status").GetString());
        var list = await Data(await human.GetAsync($"/api/gateways?search={gateway.Code}"));
        Assert.Equal("ONLINE", list[0].GetProperty("status").GetString());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Gateways.Where(x => x.Id == gateway.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.LastSeenAt, DateTimeOffset.UtcNow.AddSeconds(-91)));
        Assert.Equal("OFFLINE", (await Data(await human.GetAsync($"/api/gateways/{gateway.Id}"))).GetProperty("status").GetString());
        // Human metadata cannot spoof connectivity.
        (await human.PutAsJsonAsync($"/api/gateways/{gateway.Id}", new { code = gateway.Code, name = gateway.Name,
            gatewayType = gateway.GatewayType, status = "ONLINE", lastSeenAt = DateTimeOffset.UtcNow })).EnsureSuccessStatusCode();
        Assert.Equal("OFFLINE", (await Data(await human.GetAsync($"/api/gateways/{gateway.Id}"))).GetProperty("status").GetString());
        var uav = new Uav { Code = Guid.NewGuid().ToString("N"), Name = "Heartbeat reserved UAV", CreatedAt = DateTimeOffset.UtcNow };
        db.Uavs.Add(uav);
        await db.SaveChangesAsync();
        var reserved = new FlightTest { GatewayId = gateway.Id, UavId = uav.Id,
            RequestedByUserId = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync(),
            RequestKey = Guid.NewGuid().ToString("N"), Status = FlightTestStatus.CLAIMED,
            CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(2) };
        db.FlightTests.Add(reserved);
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.OK, (await device.PostAsync(path, null)).StatusCode);
        Assert.Equal(FlightTestStatus.CLAIMED, (await db.FlightTests.AsNoTracking().SingleAsync(x => x.Id == reserved.Id)).Status);
        await db.Gateways.Where(x => x.Id == gateway.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false));
        Assert.Equal(HttpStatusCode.Unauthorized, (await device.PostAsync(path, null)).StatusCode);
    }

    [Fact]
    public async Task Create_returns_key_once_and_persists_only_hash_with_creator()
    {
        var gateway = await Gateway();
        using var human = await Login();
        var empty = await Data(await human.GetAsync(Path(gateway.Id) + "/status"));
        Assert.False(empty.GetProperty("hasCredential").GetBoolean());
        Assert.False(empty.GetProperty("isActive").GetBoolean());
        var created = await Create(human, gateway.Id);
        var key = created.GetProperty("apiKey").GetString()!;
        Assert.True(key.Length >= 43); // At least the encoded length of 32 random bytes.
        Assert.Equal(gateway.Id, created.GetProperty("gatewayId").GetInt32());
        Assert.Equal(gateway.Code, created.GetProperty("gatewayCode").GetString());
        Assert.True(created.GetProperty("createdAt").GetDateTimeOffset() <= DateTimeOffset.UtcNow);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.GatewayCredentials.SingleAsync(x => x.GatewayId == gateway.Id);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))), stored.KeyHash, ignoreCase: true);
        Assert.NotEqual(key, stored.KeyHash);
        Assert.Equal(64, stored.KeyHash.Length);
        Assert.True(stored.IsActive);
        Assert.Null(stored.RevokedAt);
        Assert.Null(stored.LastUsedAt);
        Assert.Equal(await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync(), stored.CreatedByUserId);
        Assert.Equal(HttpStatusCode.Conflict, (await human.PostAsync(Path(gateway.Id), null)).StatusCode);
    }

    [Fact]
    public async Task Raw_key_authenticates_existing_sync_and_telemetry_headers_and_updates_last_used()
    {
        var gateway = await Gateway();
        using var human = await Login();
        var key = (await Create(human, gateway.Id)).GetProperty("apiKey").GetString()!;
        using var device = Device(gateway.Code, key);
        // The key is valid, but an unleased UAV Gateway must not collect operational data.
        Assert.Equal(HttpStatusCode.Forbidden, (await Sync(device, gateway.Id)).StatusCode);
        int missionId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var mission = new Mission { Name = "Credential telemetry", GatewayId = gateway.Id,
                Farm = new Farm { Name = "Credential farm", CreatedAt = DateTimeOffset.UtcNow },
                Status = MissionStatus.RUNNING, CreatedAt = DateTimeOffset.UtcNow,
                CreatedByUserId = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync() };
            db.Missions.Add(mission);
            await db.SaveChangesAsync();
            missionId = mission.Id;
        }
        var telemetry = new { missionId, gatewayId = gateway.Id, recordedAt = DateTimeOffset.UtcNow, batteryPercent = 80 };
        Assert.Equal(HttpStatusCode.Created, (await device.PostAsJsonAsync("/api/device/telemetry", telemetry)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await human.PostAsJsonAsync("/api/device/telemetry", telemetry)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Sync(human, gateway.Id)).StatusCode);
        var status = await Data(await human.GetAsync(Path(gateway.Id) + "/status"));
        Assert.NotEqual(JsonValueKind.Null, status.GetProperty("lastUsedAt").ValueKind);
        Assert.False(status.TryGetProperty("pairedAt", out var pairedAt) && pairedAt.ValueKind != JsonValueKind.Null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await device.GetAsync(Path(gateway.Id) + "/status")).StatusCode);
    }

    [Theory]
    [InlineData("wrong-key")]
    [InlineData("wrong-code")]
    [InlineData("missing-key")]
    [InlineData("missing-code")]
    public async Task Invalid_or_missing_device_headers_are_rejected(string fault)
    {
        var gateway = await Gateway();
        using var human = await Login();
        var key = (await Create(human, gateway.Id)).GetProperty("apiKey").GetString()!;
        using var device = Device(fault == "wrong-code" ? "unknown-" + gateway.Code : gateway.Code,
            fault == "wrong-key" ? key + "invalid" : key);
        if (fault == "missing-key") device.DefaultRequestHeaders.Remove("X-Api-Key");
        if (fault == "missing-code") device.DefaultRequestHeaders.Remove("X-Gateway-Code");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Sync(device, gateway.Id)).StatusCode);
    }

    [Fact]
    public async Task Revoke_immediately_rejects_key_preserves_history_and_is_idempotent()
    {
        var gateway = await Gateway();
        using var human = await Login();
        var key = (await Create(human, gateway.Id)).GetProperty("apiKey").GetString()!;
        using var device = Device(gateway.Code, key);
        Assert.Equal(HttpStatusCode.Forbidden, (await Sync(device, gateway.Id)).StatusCode);
        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.NoContent, (await human.DeleteAsync(Path(gateway.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Sync(device, gateway.Id)).StatusCode);
        var status = await Data(await human.GetAsync(Path(gateway.Id) + "/status"));
        Assert.True(status.GetProperty("hasCredential").GetBoolean());
        Assert.False(status.GetProperty("isActive").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, status.GetProperty("revokedAt").ValueKind);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var credential = await db.GatewayCredentials.SingleAsync(x => x.GatewayId == gateway.Id);
        Assert.False(credential.IsActive);
        Assert.NotNull(credential.RevokedAt);
        Assert.Equal(HttpStatusCode.Conflict, (await human.PostAsync(Path(gateway.Id) + "/rotate", null)).StatusCode);
        await Create(human, gateway.Id);
    }

    [Fact]
    public async Task Rotation_invalidates_previous_key_and_new_key_authenticates()
    {
        var gateway = await Gateway();
        using var human = await Login();
        var previous = (await Create(human, gateway.Id)).GetProperty("apiKey").GetString()!;
        var response = await human.PostAsync(Path(gateway.Id) + "/rotate", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rotated = await Data(response);
        var key = rotated.GetProperty("apiKey").GetString()!;
        Assert.NotEqual(previous, key);
        Assert.Equal(gateway.Code, rotated.GetProperty("gatewayCode").GetString());
        using var oldDevice = Device(gateway.Code, previous);
        using var newDevice = Device(gateway.Code, key);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Sync(oldDevice, gateway.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Sync(newDevice, gateway.Id)).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<AppDbContext>().GatewayCredentials.Where(x => x.GatewayId == gateway.Id).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Single(rows, x => x.IsActive && x.RevokedAt == null);
        Assert.Single(rows, x => !x.IsActive && x.RevokedAt != null);
    }

    [Fact]
    public async Task Status_and_gateway_catalog_never_disclose_key_or_hash()
    {
        var gateway = await Gateway();
        using var human = await Login();
        var key = (await Create(human, gateway.Id)).GetProperty("apiKey").GetString()!;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        foreach (var path in new[] { Path(gateway.Id) + "/status", $"/api/gateways/{gateway.Id}", "/api/gateways" })
        {
            var response = await human.GetAsync(path);
            response.EnsureSuccessStatusCode();
            var text = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(key, text);
            Assert.DoesNotContain(hash, text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("keyHash", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("apiKey", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("engineer@example.com", HttpStatusCode.Forbidden)]
    public async Task All_management_operations_require_ManageDevices(string? email, HttpStatusCode expected)
    {
        var gateway = await Gateway();
        using var client = email == null ? factory.CreateApiClient() : await Login(email);
        Assert.Equal(expected, (await client.GetAsync(Path(gateway.Id) + "/status")).StatusCode);
        Assert.Equal(expected, (await client.PostAsync(Path(gateway.Id), null)).StatusCode);
        Assert.Equal(expected, (await client.PostAsync(Path(gateway.Id) + "/rotate", null)).StatusCode);
        Assert.Equal(expected, (await client.DeleteAsync(Path(gateway.Id))).StatusCode);
    }

    [Fact]
    public async Task Owner_cannot_manage_gateway_credentials()
    {
        var gateway = await Gateway();
        using var owner = await Login("owner@example.com");
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsync(Path(gateway.Id), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(Path(gateway.Id) + "/status")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsync(Path(gateway.Id) + "/rotate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.DeleteAsync(Path(gateway.Id))).StatusCode);
    }

    [Fact]
    public async Task Inactive_gateway_rejects_authentication_and_create_or_rotate()
    {
        var gateway = await Gateway();
        using var human = await Login();
        var key = (await Create(human, gateway.Id)).GetProperty("apiKey").GetString()!;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Gateways.FindAsync(gateway.Id))!.IsActive = false;
            await db.SaveChangesAsync();
        }
        using var device = Device(gateway.Code, key);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Sync(device, gateway.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await human.PostAsync(Path(gateway.Id), null)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await human.PostAsync(Path(gateway.Id) + "/rotate", null)).StatusCode);
        var status = await Data(await human.GetAsync(Path(gateway.Id) + "/status"));
        Assert.True(status.GetProperty("hasCredential").GetBoolean());
        Assert.False(status.GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task Missing_gateways_return_404_and_rotate_without_credential_returns_409()
    {
        using var human = await Login();
        var missing = Path(int.MaxValue);
        Assert.Equal(HttpStatusCode.NotFound, (await human.GetAsync(missing + "/status")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await human.PostAsync(missing, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await human.PostAsync(missing + "/rotate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await human.DeleteAsync(missing)).StatusCode);
        var gateway = await Gateway();
        Assert.Equal(HttpStatusCode.Conflict, (await human.PostAsync(Path(gateway.Id) + "/rotate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await human.DeleteAsync(Path(gateway.Id))).StatusCode);
    }

    [Fact]
    public async Task Concurrent_creates_have_one_winner_and_database_rejects_second_active_credential()
    {
        var gateway = await Gateway();
        using var human = await Login();
        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => human.PostAsync(Path(gateway.Id), null)));
        Assert.Single(responses, x => x.StatusCode == HttpStatusCode.Created);
        Assert.Equal(3, responses.Count(x => x.StatusCode == HttpStatusCode.Conflict));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.GatewayCredentials.CountAsync(x => x.GatewayId == gateway.Id && x.IsActive));
        db.GatewayCredentials.Add(new GatewayCredential { GatewayId = gateway.Id, IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow, KeyHash = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)) });
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(error.InnerException).SqlState);
    }

    [Fact]
    public async Task Concurrent_rotation_and_revocation_leave_no_active_key()
    {
        var gateway = await Gateway();
        using var human = await Login();
        var original = (await Create(human, gateway.Id)).GetProperty("apiKey").GetString()!;
        var results = await Task.WhenAll(human.PostAsync(Path(gateway.Id) + "/rotate", null), human.DeleteAsync(Path(gateway.Id)));
        Assert.Contains(results[0].StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict });
        Assert.Equal(HttpStatusCode.NoContent, results[1].StatusCode);
        using var oldDevice = Device(gateway.Code, original);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Sync(oldDevice, gateway.Id)).StatusCode);
        if (results[0].StatusCode == HttpStatusCode.OK)
        {
            var rotated = (await Data(results[0])).GetProperty("apiKey").GetString()!;
            using var newDevice = Device(gateway.Code, rotated);
            Assert.Equal(HttpStatusCode.Unauthorized, (await Sync(newDevice, gateway.Id)).StatusCode);
        }
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().GatewayCredentials.AnyAsync(x => x.GatewayId == gateway.Id && x.IsActive));
    }

    [Fact]
    public async Task Legacy_configured_key_cannot_authenticate_without_database_credential()
    {
        var gateway = await Gateway();
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await using var configured = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DeviceAuthentication:Credentials:0:GatewayCode"] = gateway.Code,
                ["DeviceAuthentication:Credentials:0:KeyHash"] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))
            })));
        using var device = configured.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        device.DefaultRequestHeaders.Add("X-Gateway-Code", gateway.Code);
        device.DefaultRequestHeaders.Add("X-Api-Key", key);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Sync(device, gateway.Id)).StatusCode);
    }

    [Fact]
    public async Task Migration_upgrades_existing_gateway_without_automatically_issuing_credentials()
    {
        await using var upgrading = new ApiFactory { InitialMigration = "20261013014617_SeedSampleAdministrator" };
        await upgrading.InitializeAsync();
        await using var scope = upgrading.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var gateway = new Gateway { Code = "existing-gateway", Name = "Existing", GatewayType = "ESP32", Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow };
        gateway.Id = await db.Database.SqlQuery<int>($"INSERT INTO gateways (code,name,gateway_type,status,is_active,created_at) VALUES ({gateway.Code},{gateway.Name},{gateway.GatewayType},{gateway.Status},true,{gateway.CreatedAt}) RETURNING id AS \"Value\"").AsAsyncEnumerable().FirstAsync();
        await db.GetService<IMigrator>().MigrateAsync();
        Assert.Empty(await db.GatewayCredentials.ToListAsync());
        Assert.True(await db.Gateways.AnyAsync(x => x.Id == gateway.Id && x.Code == "existing-gateway"));
        var upgraded = await db.Gateways.SingleAsync(x => x.Id == gateway.Id);
        Assert.Equal("UNCLASSIFIED", upgraded.GatewayType);
        Assert.Equal("ESP32", upgraded.HardwareType);
        Assert.Equal("ESP32", upgraded.LegacyGatewayType);
        Assert.Null(upgraded.SerialNumber); Assert.Null(upgraded.Manufacturer); Assert.Null(upgraded.CommissionedAt); Assert.Null(upgraded.WarrantyUntil);
        var columns = await db.Database.SqlQueryRaw<string>("SELECT column_name AS \"Value\" FROM information_schema.columns WHERE table_name='gateway_credentials'").ToArrayAsync();
        Assert.DoesNotContain("api_key", columns);
        Assert.DoesNotContain("raw_key", columns);
        Assert.Contains("key_hash", columns);
        Assert.Equal("YES", await db.Database.SqlQueryRaw<string>("SELECT is_identity AS \"Value\" FROM information_schema.columns WHERE table_name='gateway_credentials' AND column_name='id'").SingleAsync());
        var indexes = await db.Database.SqlQueryRaw<string>("SELECT indexdef AS \"Value\" FROM pg_indexes WHERE tablename='gateway_credentials'").ToArrayAsync();
        Assert.Contains(indexes, x => x.Contains("UNIQUE") && x.Contains("(gateway_id)") && x.Contains("WHERE is_active"));
        await db.GetService<IMigrator>().MigrateAsync();
        Assert.Empty(await db.GatewayCredentials.ToListAsync());
    }

    private static string Path(int id) => $"/api/gateways/{id}/credential";
    [Fact]
    public async Task Pi_discovery_verifies_signature_physical_pattern_and_approval_before_first_key()
    {
        using var admin = await Login();
        using var owner = await Login("owner@example.com");
        using var client = factory.CreateApiClient();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        var fingerprint = Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo()));
        var proof = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var proofHash = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(proof)));
        var boardSerial = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        const string root = "https://localhost/api/device/pi-discovery/";
        const string list = "/api/gateways/discoveries";
        const string model = "Raspberry Pi 4 Model B Rev 1.5";
        async Task<string> Challenge() => (await Data(await client.PostAsJsonAsync(root + "challenge", new { publicKey })))
            .GetProperty("challenge").GetString()!;
        Task<HttpResponseMessage> Send(string challenge, Guid? shown = null, bool tamper = false, bool canBlink = true)
        {
            var message = string.Join('\n', "SmartFarm-Pi-v1", challenge, boardSerial, model, proofHash,
                canBlink ? "1" : "0", shown?.ToString("D") ?? "");
            var signature = Convert.ToBase64String(key.SignData(Encoding.ASCII.GetBytes(message), HashAlgorithmName.SHA256,
                DSASignatureFormat.Rfc3279DerSequence));
            return client.PostAsJsonAsync(root + "announce", new { publicKey, challenge, boardSerial, model, proofHash,
                canBlink = tamper ? !canBlink : canBlink, shown, signature });
        }
        var gateway = await InventoryPi();
        var device = new { gatewayCode = gateway.Code, gateway.SerialNumber };
        var path = $"/api/gateways/{gateway.Id}/discoveries/{fingerprint}";
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(list)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(root.Replace("https:", "http:") + "challenge", new { publicKey })).StatusCode);
        var challenge = await Challenge();
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(challenge, tamper: true)).StatusCode);
        Assert.DoesNotContain(fingerprint, (await Data(await admin.GetAsync(list))).GetRawText());
        var initial = await Data(await Send(challenge, canBlink: false));
        Assert.Equal("WAITING", initial.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(challenge)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/identify", device)).StatusCode);
        await Data(await Send(await Challenge()));
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(path + "/identify", device)).StatusCode);
        foreach (var wrong in new[] { true, false })
        {
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(path + "/identify", device)).StatusCode);
            var identify = await Data(await Send(await Challenge()));
            var verificationId = identify.GetProperty("verificationId").GetGuid();
            var pattern = identify.GetProperty("pattern").GetString()!;
            Assert.Matches("^[1-4]{4}$", pattern);
            var body = new { device.gatewayCode, device.SerialNumber, boardSerial, verificationId, pattern };
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/confirm", body)).StatusCode);
            await Data(await Send(await Challenge(), verificationId));
            var pending = (await Data(await admin.GetAsync(list))).EnumerateArray()
                .Single(x => x.GetProperty("fingerprint").GetString() == fingerprint);
            Assert.True(pending.GetProperty("shown").GetBoolean());
            Assert.False(pending.TryGetProperty("pattern", out _));
            Assert.False(pending.TryGetProperty("proofHash", out _));
            Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(path + "/confirm", body)).StatusCode);
            if (wrong)
            {
                Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/confirm",
                    new { device.gatewayCode, device.SerialNumber, boardSerial, verificationId, pattern = "0000" })).StatusCode);
                Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/confirm", body)).StatusCode);
            }
            else Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(path + "/confirm", body)).StatusCode);
        }
        var binding = await Data(await Send(await Challenge()));
        Assert.Equal("APPROVED", binding.GetProperty("status").GetString());
        Assert.Equal(gateway.Id, binding.GetProperty("gatewayId").GetInt32());
        Assert.DoesNotContain(fingerprint, (await Data(await admin.GetAsync(list))).GetRawText());
        var poll = "https://localhost/api/device/pi-pairings/" + binding.GetProperty("pairingId").GetGuid() + "/poll";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(poll, new { proof = new string('a', 64), boardSerial })).StatusCode);
        var delivered = await Data(await client.PostAsJsonAsync(poll, new { proof, boardSerial }));
        var receivedKey = delivered.GetProperty("apiKey").GetString()!;
        using var authenticated = Device(gateway.Code, receivedKey);
        var beat = $"/api/device/gateways/{gateway.Id}/heartbeat";
        Assert.Equal(HttpStatusCode.Unauthorized, (await authenticated.PostAsync(beat, null)).StatusCode);
        var ack = await Data(await client.PostAsJsonAsync(poll, new { proof, boardSerial, receivedKey }));
        Assert.Equal("PAIRED", ack.GetProperty("status").GetString());
        var paired = await Data(await admin.GetAsync(Path(gateway.Id) + "/status"));
        Assert.NotEqual(default, paired.GetProperty("pairedAt").GetDateTimeOffset());
        Assert.Equal(HttpStatusCode.OK, (await authenticated.PostAsync(beat, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(root + "challenge", new { publicKey })).StatusCode);
    }

    [Theory]
    [InlineData("ack")]
    [InlineData("cancel")]
    [InlineData("expire")]
    [InlineData("rotate")]
    [InlineData("revoke")]
    [InlineData("already-revoked")]
    public async Task Pi_repair_pins_credentials_and_switches_only_on_durable_ack(string action)
    {
        var gateway = await InventoryPi();
        using var admin = await Login();
        using var owner = await Login("owner@example.com");
        using var pi = factory.CreateApiClient();
        var oldKey = (await Create(admin, gateway.Id)).GetProperty("apiKey").GetString()!;
        var boardSerial = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        var path = $"/api/gateways/{gateway.Id}";
        var target = new { gatewayCode = gateway.Code, gateway.SerialNumber, rePair = true };
        if (action == "already-revoked")
            Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(Path(gateway.Id))).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var keys = db.GatewayCredentials.AsNoTracking().Where(k => k.GatewayId == gateway.Id);
        var original = await keys.SingleAsync();
        var beat = $"/api/device/gateways/{gateway.Id}/heartbeat";
        using var oldDevice = Device(gateway.Code, oldKey);

        // A clean OS produces a different discovery fingerprint on the same physical Pi.
        for (var pass = 0; pass < (action == "ack" ? 2 : 1); pass++)
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
            var fingerprint = Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo()));
            var proof = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            var proofHash = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(proof)));
            const string root = "https://localhost/api/device/pi-discovery/";
            async Task<JsonElement> Announce(Guid? shown = null)
            {
                var challenge = (await Data(await pi.PostAsJsonAsync(root + "challenge", new { publicKey })))
                    .GetProperty("challenge").GetString();
                const string model = "Raspberry Pi 4 Model B Rev 1.5";
                var message = string.Join('\n', "SmartFarm-Pi-v1", challenge, boardSerial, model, proofHash,
                    "1", shown?.ToString("D") ?? "");
                var signature = Convert.ToBase64String(key.SignData(Encoding.ASCII.GetBytes(message),
                    HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
                return await Data(await pi.PostAsJsonAsync(root + "announce",
                    new { publicKey, challenge, boardSerial, model, proofHash, canBlink = true, shown, signature }));
            }

            var route = $"{path}/discoveries/{fingerprint}";
            await Announce();
            var candidate = (await Data(await admin.GetAsync("/api/gateways/discoveries"))).EnumerateArray()
                .Single(x => x.GetProperty("fingerprint").GetString() == fingerprint);
            if (pass == 1)
            {
                Assert.Equal(gateway.Id, candidate.GetProperty("boundGatewayId").GetInt32());
                var other = await InventoryPi();
                await Create(admin, other.Id);
                Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(
                    $"/api/gateways/{other.Id}/discoveries/{fingerprint}/identify",
                    new { gatewayCode = other.Code, other.SerialNumber, rePair = true })).StatusCode);
            }
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/pairings", target)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(route + "/identify",
                new { target.gatewayCode, target.SerialNumber })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(route + "/identify", target)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(route + "/identify", target)).StatusCode);
            var instruction = await Announce();
            var verificationId = instruction.GetProperty("verificationId").GetGuid();
            var pattern = instruction.GetProperty("pattern").GetString()!;
            var body = new { target.gatewayCode, target.SerialNumber, boardSerial, verificationId, pattern, rePair = true };
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(route + "/confirm", body)).StatusCode);
            await Announce(verificationId);
            Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(route + "/confirm", body)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(route + "/confirm", body)).StatusCode);
            var id = (await Announce(verificationId)).GetProperty("pairingId").GetGuid();
            var open = (await Data(await admin.GetAsync("/api/gateways/pairings"))).EnumerateArray()
                .Single(x => x.GetProperty("id").GetGuid() == id);
            Assert.True(open.GetProperty("rePair").GetBoolean());
            var poll = $"https://localhost/api/device/pi-pairings/{id}/poll";
            var delivered = await Data(await pi.PostAsJsonAsync(poll, new { proof, boardSerial }));
            var receivedKey = delivered.GetProperty("apiKey").GetString()!;
            Assert.Equal(receivedKey, (await Data(await pi.PostAsJsonAsync(poll, new { proof, boardSerial })))
                .GetProperty("apiKey").GetString());
            Assert.Equal(pass + 1, await keys.CountAsync());
            var beforeAck = await Data(await admin.GetAsync(Path(gateway.Id) + "/status"));
            if (pass == 0)
                Assert.False(beforeAck.TryGetProperty("pairedAt", out var pairedAt) && pairedAt.ValueKind != JsonValueKind.Null);
            Assert.Equal(original.IsActive, (await keys.SingleAsync(k => k.Id == original.Id)).IsActive);
            using var next = Device(gateway.Code, receivedKey);
            Assert.Equal(HttpStatusCode.Unauthorized, (await next.PostAsync(beat, null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await pi.PostAsJsonAsync(poll, new { proof, boardSerial, receivedKey = oldKey })).StatusCode);
            if (pass == 0 && original.IsActive)
                Assert.Equal(HttpStatusCode.OK, (await oldDevice.PostAsync(beat, null)).StatusCode);

            if (action == "cancel")
                Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"{path}/pairings/{id}")).StatusCode);
            if (action == "expire")
                await db.Set<GatewayPairing>().Where(x => x.Id == id).ExecuteUpdateAsync(q =>
                    q.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddDays(-1)));
            if (action == "rotate")
                (await admin.PostAsync(Path(gateway.Id) + "/rotate", null)).EnsureSuccessStatusCode();
            if (action == "revoke")
                (await admin.DeleteAsync(Path(gateway.Id))).EnsureSuccessStatusCode();
            Task<HttpResponseMessage> Ack() => pi.PostAsJsonAsync(poll, new { proof, boardSerial, receivedKey });
            if (action is "cancel" or "expire" or "rotate" or "revoke")
            {
                Assert.Equal(action is "cancel" or "expire" ? HttpStatusCode.Forbidden : HttpStatusCode.Conflict,
                    (await Ack()).StatusCode);
                Assert.Equal(action == "rotate" ? 2 : 1, await keys.CountAsync());
                Assert.Equal(action is "cancel" or "expire", (await keys.SingleAsync(k => k.Id == original.Id)).IsActive);
                Assert.Equal(HttpStatusCode.Unauthorized, (await next.PostAsync(beat, null)).StatusCode);
                return;
            }
            foreach (var result in await Task.WhenAll(Ack(), Ack()))
                Assert.Equal("PAIRED", (await Data(result)).GetProperty("status").GetString());
            Assert.Equal(HttpStatusCode.Unauthorized, (await oldDevice.PostAsync(beat, null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await next.PostAsync(beat, null)).StatusCode);
            Assert.Equal(pass + 2, await keys.CountAsync());
            Assert.NotNull((await keys.SingleAsync(k => k.Id == original.Id)).RevokedAt);
            var record = await db.Set<GatewayPairing>().AsNoTracking().SingleAsync(x => x.Id == id);
            Assert.Equal(original.Id, record.PreviousCredentialId);
            Assert.Equal(original.IsActive, record.PreviousCredentialActive);
            original = await keys.SingleAsync(k => k.IsActive);
            Assert.Equal(original.Id, record.CredentialId);
            var resultStatus = await Data(await admin.GetAsync(Path(gateway.Id) + "/status"));
            Assert.Equal(record.ClosedAt, resultStatus.GetProperty("pairedAt").GetDateTimeOffset());
            Assert.Equal(gateway.SerialNumber, record.SerialNumber);
        }
    }

    private async Task<Gateway> InventoryPi()
    {
        var gateway = await Gateway();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var product = new InventoryDeviceType { Title = "Raspberry Pi", Active = true, DeploymentRole = "UAV_GATEWAY" };
        var receipt = new StockImport { ActorId = await db.Users.Select(u => u.Id).MinAsync(), CreatedAt = DateTimeOffset.UtcNow };
        db.AddRange(product, receipt);
        await db.SaveChangesAsync();
        gateway.SerialNumber = "PI-" + Guid.NewGuid().ToString("N");
        await db.Gateways.Where(x => x.Id == gateway.Id).ExecuteUpdateAsync(q => q.SetProperty(x => x.SerialNumber, gateway.SerialNumber));
        db.Add(new InventoryDevice { DeviceCode = gateway.SerialNumber, ProductId = product.Id,
            StockImportId = receipt.Id, ImportDate = DateOnly.FromDateTime(DateTime.UtcNow), Status = InventoryDeviceStatus.Available });
        await db.SaveChangesAsync();
        return gateway;
    }

    [Fact]
    public async Task Pi_pairing_requires_inventory_admin_live_proof_and_durable_receipt_before_authentication()
    {
        using var admin = await Login();
        using var owner = await Login("owner@example.com");
        using var pi = factory.CreateApiClient();
        var gateway = await InventoryPi();
        var path = $"/api/gateways/{gateway.Id}/pairings";
        var identity = new { gatewayCode = gateway.Code, gateway.SerialNumber };
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(path, identity)).StatusCode);
        var sensor = await Gateway("SENSOR_GATEWAY");
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync($"/api/gateways/{sensor.Id}/pairings", identity)).StatusCode);
        var prepared = await admin.PostAsJsonAsync(path, identity);
        Assert.True(prepared.Headers.CacheControl?.NoStore);
        var invite = await Data(prepared);
        var ticket = invite.GetProperty("ticket").GetString()!;
        var id = invite.GetProperty("pairingId").GetGuid();
        var poll = $"https://localhost/api/device/pi-pairings/{id}/poll";
        var approve = $"{path}/{id}/approve";
        var boardSerial = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        var review = new { identity.gatewayCode, gateway.SerialNumber, boardSerial };
        var proof = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(approve, review)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await pi.PostAsJsonAsync(poll, new { proof, boardSerial })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await pi.PostAsJsonAsync(poll.Replace("https:", "http:"), new { ticket, proof, boardSerial })).StatusCode);
        var pending = await Data(await pi.PostAsJsonAsync(poll, new { ticket, proof, boardSerial }));
        Assert.Equal("PENDING", pending.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await pi.PostAsJsonAsync(poll, new { ticket, proof = new string('a', 64), boardSerial })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(approve, review)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(approve, new { identity.gatewayCode, serialNumber = "other", boardSerial })).StatusCode);
        var list = await Data(await admin.GetAsync("/api/gateways/pairings"));
        Assert.Contains(boardSerial, list.GetRawText());
        Assert.DoesNotContain(proof, list.GetRawText());
        Assert.DoesNotContain(ticket, list.GetRawText());
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(approve, review)).StatusCode);
        var delivered = await pi.PostAsJsonAsync(poll, new { proof, boardSerial });
        Assert.True(delivered.Headers.CacheControl?.NoStore);
        var key = (await Data(delivered)).GetProperty("apiKey").GetString()!;
        Assert.Equal(43, key.Length);
        Assert.Equal(key, (await Data(await pi.PostAsJsonAsync(poll, new { proof, boardSerial }))).GetProperty("apiKey").GetString());
        using var authenticated = Device(gateway.Code, key);
        var heartbeat = $"/api/device/gateways/{gateway.Id}/heartbeat";
        Assert.Equal(HttpStatusCode.Unauthorized, (await authenticated.PostAsync(heartbeat, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await pi.PostAsJsonAsync(poll, new { proof, boardSerial, receivedKey = new string('a', 43) })).StatusCode);
        for (var i = 0; i < 2; i++)
        {
            var done = await Data(await pi.PostAsJsonAsync(poll, new { proof, boardSerial, receivedKey = key }));
            Assert.Equal("PAIRED", done.GetProperty("status").GetString());
            Assert.DoesNotContain(key, done.GetRawText());
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await pi.PostAsJsonAsync(poll, new { proof, boardSerial })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await authenticated.PostAsync(heartbeat, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path, identity)).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.Set<GatewayPairing>().SingleAsync(x => x.Id == id);
        Assert.Null(stored.DeliverySalt);
        Assert.Null(stored.ProofHash);
        Assert.Null(stored.InvitationHash);
        Assert.Single(await db.GatewayCredentials.Where(x => x.GatewayId == gateway.Id).ToListAsync());
    }

    [Fact]
    public async Task Pi_pairing_cancellation_expiration_and_manual_issue_block_delivery()
    {
        using var admin = await Login();
        var gateway = await InventoryPi();
        var path = $"/api/gateways/{gateway.Id}/pairings";
        var identity = new { gatewayCode = gateway.Code, gateway.SerialNumber };
        using var pi = factory.CreateApiClient();
        foreach (var action in new[] { "cancel", "expire", "manual" })
        {
            var invite = await Data(await admin.PostAsJsonAsync(path, identity));
            var id = invite.GetProperty("pairingId").GetGuid();
            var body = new { ticket = invite.GetProperty("ticket").GetString(),
                proof = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)), boardSerial = "0000000000000abc" };
            var poll = $"https://localhost/api/device/pi-pairings/{id}/poll";
            await Data(await pi.PostAsJsonAsync(poll, body));
            if (action == "cancel")
                Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"{path}/{id}")).StatusCode);
            else if (action == "expire")
            {
                await using var scope = factory.Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<GatewayPairing>().Where(x => x.Id == id)
                    .ExecuteUpdateAsync(q => q.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddHours(-2)));
            }
            else
            {
                Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"{path}/{id}/approve",
                    new { identity.gatewayCode, gateway.SerialNumber, body.boardSerial })).StatusCode);
                await Create(admin, gateway.Id);
            }
            Assert.Equal(action == "manual" ? HttpStatusCode.Conflict : HttpStatusCode.Forbidden,
                (await pi.PostAsJsonAsync(poll, body)).StatusCode);
        }
    }

    private async Task<Gateway> Gateway(string type = "UAV_GATEWAY")
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var gateway = new Gateway { Code = "credential-" + Guid.NewGuid().ToString("N"), Name = "Credential test gateway",
            GatewayType = type, Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow };
        db.Gateways.Add(gateway);
        await db.SaveChangesAsync();
        return gateway;
    }
    private async Task<HttpClient> Login(string email = "admin@example.com")
    {
        var client = factory.CreateApiClient();
        var data = await Data(await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", data.GetProperty("accessToken").GetString());
        return client;
    }
    private HttpClient Device(string code, string key)
    {
        var client = factory.CreateApiClient();
        client.DefaultRequestHeaders.Add("X-Gateway-Code", code);
        client.DefaultRequestHeaders.Add("X-Api-Key", key);
        return client;
    }
    private static Task<HttpResponseMessage> Sync(HttpClient client, int gatewayId) =>
        client.PostAsJsonAsync($"/api/device/gateways/{gatewayId}/sync", new { batchKey = Guid.NewGuid().ToString("N"), records = Array.Empty<object>() });
    private static async Task<JsonElement> Create(HttpClient client, int id)
    {
        var response = await client.PostAsync(Path(id), null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await Data(response);
    }
    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }
}
