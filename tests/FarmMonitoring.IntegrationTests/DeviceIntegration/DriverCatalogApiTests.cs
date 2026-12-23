using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using FarmMonitoring.Application.Features.DeviceIntegration.DriverCatalog;
using FarmMonitoring.Domain.Entities;
using Microsoft.Extensions.Hosting;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class DriverCatalogApiTests(ApiFactory factory)
{
    private const string AdminPath = "/api/admin/sensor-drivers";
    private static string Board() => "TEST_" + Guid.NewGuid().ToString("N").ToUpperInvariant();
    private static JsonObject Manifest(string board, string version = "1.1.0")
    {
        var doc = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures/esp8266-driver-manifest.json")))!.AsObject();
        doc["boardType"] = board; doc["firmwareVersion"] = version;
        foreach (var driver in doc["drivers"]!.AsArray()) driver!["supportedBoardTypes"] = new JsonArray(board);
        return doc;
    }
    [Fact]
    public async Task Startup_publishes_physical_ESP8266_once_without_users_and_preserves_retirement()
    {
        await using var isolated = new ApiFactory { SeedAccounts = false };
        await isolated.InitializeAsync();
        await using var restarted = isolated.WithWebHostBuilder(_ => { });
        await using var scope = restarted.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var seeder = scope.ServiceProvider.GetServices<IHostedService>().OfType<OfficialDriverSeeder>().Single();
        var release = await db.DriverManifestReleases.AsNoTracking().Include(x => x.Drivers).SingleAsync();
        Assert.Null(release.PublishedByUserId);
        Assert.Equal(OfficialDriverSeeder.Source, release.Source);
        Assert.Equal("ESP8266", release.BoardType);
        Assert.Equal("1.3.0", release.FirmwareVersion);
        var observed = DriverManifestRules.Parse(JsonSerializer.SerializeToElement(Manifest("ESP8266", "1.3.0")));
        Assert.Equal(observed.Hash, release.ManifestHash);
        Assert.Equal(new[] { "DHT11", "SOIL_MOISTURE" }, release.Drivers.Select(x => x.DriverCode).Order());
        Assert.All(release.Drivers, d => { Assert.Equal("ACTIVE", d.Status); Assert.Equal(1, d.Revision); });
        Assert.Empty(await db.GatewayDriverReports.ToListAsync());
        Assert.Empty(await db.Users.ToListAsync());

        await db.SensorDriverDefinitions.Where(d => d.DriverCode == "DHT11")
            .ExecuteUpdateAsync(set => set.SetProperty(d => d.Status, "DEPRECATED").SetProperty(d => d.Revision, 2));
        await Task.WhenAll(seeder.StartAsync(default), seeder.StartAsync(default));
        Assert.Equal(release.Id, await db.DriverManifestReleases.Select(x => x.Id).SingleAsync());
        var retired = await db.SensorDriverDefinitions.SingleAsync(d => d.DriverCode == "DHT11");
        Assert.Equal("DEPRECATED", retired.Status);
        Assert.Equal(2, retired.Revision);
        var audit = await db.DriverCatalogAudits.SingleAsync();
        Assert.Equal("SYSTEM_PUBLISHED", audit.Action);
        Assert.Null(audit.ActorUserId);
        Assert.Equal(release.ManifestHash, audit.ManifestHash);
    }

    [Theory]
    [InlineData("1.1.0")]
    [InlineData("1.3.0")]
    [InlineData("1.4.0")]
    public async Task Startup_preserves_existing_admin_catalog_without_conflicting_or_ambiguous_drivers(string version)
    {
        await using var isolated = new ApiFactory();
        await isolated.InitializeAsync();
        await using var scope = isolated.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var admin = await db.Users.Where(x => x.Email == isolated.SeedAdminEmail).Select(x => x.Id).SingleAsync();
        var manifest = Manifest("ESP8266", version);
        manifest["drivers"]![0]!["displayName"] = "Previously reviewed DHT11";
        var catalog = scope.ServiceProvider.GetRequiredService<IDriverCatalogRepository>();
        var original = await catalog.PublishAsync(DriverManifestRules.Parse(JsonSerializer.SerializeToElement(manifest)),
            "Reviewed artifact", admin, DateTimeOffset.UtcNow, default);
        await using var restarted = isolated.WithWebHostBuilder(_ => { });
        await using var check = restarted.Services.CreateAsyncScope();
        var after = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var preserved = await after.DriverManifestReleases.SingleAsync();
        Assert.Equal(original.Id, preserved.Id);
        Assert.Equal(original.ManifestHash, preserved.ManifestHash);
        Assert.Equal(admin, preserved.PublishedByUserId);
        Assert.Equal(2, await after.SensorDriverDefinitions.CountAsync());
        Assert.Equal("PUBLISHED", (await after.DriverCatalogAudits.SingleAsync()).Action);
    }

    [Fact]
    public async Task Offline_publication_is_idempotent_immutable_and_preserves_deprecated_history()
    {
        using var admin = await Login(); var board = Board(); var manifest = Manifest(board);
        var published = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => admin.PostAsJsonAsync(AdminPath + "/manifests", new { manifest, source = "Reviewed firmware artifact test" })));
        var ids = new List<int>();
        foreach (var result in published) ids.Add((await Data(result)).GetProperty("id").GetInt32());
        Assert.Single(ids.Distinct());
        var rows = await Data(await admin.GetAsync(AdminPath + "/DHT11?pageSize=100"));
        var row = rows.EnumerateArray().Single(x => x.GetProperty("boardType").GetString() == board);
        Assert.Equal(JsonValueKind.Null, row.GetProperty("lastReportedAt").ValueKind);
        var update = new { boardType = board, firmwareVersion = "1.1.0", expectedRevision = 1, status = "DEPRECATED", reason = "Retired test firmware" };
        var changes = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => admin.PatchAsJsonAsync(AdminPath + "/DHT11/status", update)));
        Assert.Single(changes, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(changes, x => x.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PatchAsJsonAsync(AdminPath + "/DHT11/status", update)).StatusCode);
        (await admin.PostAsJsonAsync(AdminPath + "/manifests", new { manifest = Manifest(board, "1.2.0"), source = "New artifact" })).EnsureSuccessStatusCode();
        var conflict = Manifest(board); conflict["drivers"]![0]!["displayName"] = "Tampered";
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(AdminPath + "/manifests", new { manifest = conflict, source = "Altered artifact" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(AdminPath + "/manifests", new { manifest = Manifest(board, "1.0.0"), source = "Older artifact" })).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(2, await db.DriverManifestReleases.CountAsync(x => x.BoardType == board));
        Assert.Equal("DEPRECATED", await db.SensorDriverDefinitions.Where(x => x.Release.BoardType == board && x.Release.FirmwareVersion == "1.1.0" && x.DriverCode == "DHT11").Select(x => x.Status).SingleAsync());
        Assert.Equal(3, await db.DriverCatalogAudits.CountAsync(x => x.BoardType == board));
        Assert.All(await db.DriverCatalogAudits.Where(x => x.BoardType == board).ToListAsync(), x => Assert.NotNull(x.ActorUserId));
    }
    [Fact]
    public async Task Gateway_observation_does_not_publish_and_retries_do_not_duplicate_or_downgrade()
    {
        using var admin = await Login(); var (gateway, device) = await Device(admin); using var client = device;
        var board = Board(); var manifest = Manifest(board); var path = $"/api/device/gateways/{gateway.Id}/driver-catalog";
        var replies = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => client.PutAsJsonAsync(path, new { sourceGatewayId = gateway.Id, manifest })));
        foreach (var reply in replies) Assert.False((await Data(reply)).GetProperty("matchesPublishedManifest").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(AdminPath + "/UNKNOWN_DRIVER")).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.DriverManifestReleases.AnyAsync(x => x.BoardType == board));
        Assert.Equal(1, await db.GatewayDriverReports.CountAsync(x => x.BoardType == board));
        Assert.Equal(1, await db.DriverCatalogAudits.CountAsync(x => x.BoardType == board));
        (await admin.PostAsJsonAsync(AdminPath + "/manifests", new { manifest, source = "Reviewed artifact after observation" })).EnsureSuccessStatusCode();
        var matched = await Data(await client.PutAsJsonAsync(path, new { sourceGatewayId = gateway.Id, manifest }));
        Assert.True(matched.GetProperty("matchesPublishedManifest").GetBoolean());
        var rows = await Data(await admin.GetAsync(AdminPath + "/DHT11?pageSize=100"));
        Assert.NotEqual(JsonValueKind.Null, rows.EnumerateArray().Single(x => x.GetProperty("boardType").GetString() == board).GetProperty("lastReportedAt").ValueKind);
        var altered = Manifest(board); altered["drivers"]![0]!["displayName"] = "Changed capability";
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(path, new { sourceGatewayId = gateway.Id, manifest = altered })).StatusCode);
        (await client.PutAsJsonAsync(path, new { sourceGatewayId = gateway.Id, manifest = Manifest(board, "1.10.0") })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(path, new { sourceGatewayId = gateway.Id, manifest = Manifest(board, "1.9.0") })).StatusCode);
        Assert.Equal(1, await db.GatewayDriverReports.CountAsync(x => x.BoardType == board));
        var latest = await db.GatewayDriverReports.AsNoTracking().SingleAsync(x => x.BoardType == board);
        Assert.Equal("1.10.0", latest.FirmwareVersion);
        using var stored = JsonDocument.Parse(latest.ManifestJson);
        Assert.Equal(latest.FirmwareVersion, stored.RootElement.GetProperty("firmwareVersion").GetString());
        Assert.Equal(3, await db.DriverCatalogAudits.CountAsync(x => x.BoardType == board));
        Assert.Single((await Data(await admin.GetAsync(AdminPath + "/reports/latest?search=" + board))).EnumerateArray());
        Assert.Equal(3, (await Data(await admin.GetAsync(AdminPath + "/audit/events?search=" + board))).GetArrayLength());
    }
    [Fact]
    public async Task Human_and_device_authorities_cannot_substitute_for_each_other()
    {
        using var anonymous = factory.CreateApiClient(); using var admin = await Login(); using var owner = await Login("owner@example.com"); using var engineer = await Login("engineer@example.com");
        var (gateway, device) = await Device(admin); using var client = device;
        var manifest = Manifest(Board()); var path = $"/api/device/gateways/{gateway.Id}/driver-catalog";
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(AdminPath)).StatusCode);
        foreach (var human in new[] { owner, engineer })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await human.GetAsync(AdminPath)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await human.PostAsJsonAsync(AdminPath + "/manifests", new { manifest, source = "Unauthorized" })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(AdminPath + "/manifests", new { manifest, source = "Device cannot publish" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.PutAsJsonAsync(path, new { sourceGatewayId = gateway.Id, manifest })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(path, new { sourceGatewayId = gateway.Id, manifest })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync($"/api/device/gateways/{gateway.Id + 99999}/driver-catalog", new { sourceGatewayId = gateway.Id, manifest })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(path, new { sourceGatewayId = gateway.Id + 99999, manifest })).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Gateways.Where(x => x.Id == gateway.Id).ExecuteUpdateAsync(x => x.SetProperty(g => g.IsActive, false));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutAsJsonAsync(path, new { sourceGatewayId = gateway.Id, manifest })).StatusCode);
    }
    [Fact]
    public async Task Invalid_payloads_leave_no_publication_or_audit_and_real_esp_manifest_is_accepted()
    {
        // A second host on the shared fixture can auto-publish 1.3.0. Exercise first
        // publication of the historical C++ fixture in its own empty catalog.
        await using var isolated = new ApiFactory();
        await isolated.InitializeAsync();
        using var admin = await Login(host: isolated); var board = Board();
        foreach (var malformed in new[] { Manifest(board).ToJsonString().Replace("\"schemaVersion\":1", "\"schemaVersion\":\"1\""),
            Manifest(board).ToJsonString().Replace("\"type\":\"integer\"", "\"type\":\"script\""),
            Manifest(board).ToJsonString().Replace("\"default\":4", "\"$ref\":\"http://example.com/schema\""),
            Manifest(board).ToJsonString().Replace("\"DHT11\"", "\"" + new string('X', 70000) + "\"") })
        {
            using var content = new StringContent("{\"source\":\"Invalid artifact\",\"manifest\":" + malformed + "}", System.Text.Encoding.UTF8, "application/json");
            var result = await admin.PostAsync(AdminPath + "/manifests", content);
            Assert.Contains(result.StatusCode, new[] { HttpStatusCode.BadRequest, HttpStatusCode.RequestEntityTooLarge });
        }
        await using var scope = isolated.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.DriverManifestReleases.AnyAsync(x => x.BoardType == board));
        Assert.False(await db.DriverCatalogAudits.AnyAsync(x => x.BoardType == board));
        Assert.False(await db.DriverManifestReleases.AnyAsync(x => x.BoardType == "ESP8266"));
        var actual = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures/esp8266-driver-manifest.json")));
        var published = await Data(await admin.PostAsJsonAsync(AdminPath + "/manifests", new { manifest = actual, source = "Phase4 real serializer; hardware mocked" }));
        Assert.Equal("ESP8266", published.GetProperty("boardType").GetString());
        Assert.Equal(2, await db.SensorDriverDefinitions.CountAsync(x => x.Release.BoardType == "ESP8266"));
    }
    [Fact]
    public async Task Relayed_sensor_report_requires_current_registration_and_retains_history_after_revocation()
    {
        using var admin = await Login(); var (gateway, device) = await Device(admin, "UAV_GATEWAY"); using var client = device;
        var (sensor, unused) = await Device(admin); unused.Dispose(); var board = Board();
        var body = new { sourceGatewayId = sensor.Id, manifest = Manifest(board) }; var path = $"/api/device/gateways/{gateway.Id}/driver-catalog";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(path, body)).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var actor = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
        var node = new SensorNode { Name = "Report source node", DeviceCode = Guid.NewGuid().ToString("N"), Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow,
            Zone = new Zone { Name = "Report zone", CreatedAt = DateTimeOffset.UtcNow, Farm = new Farm { Name = "Report farm", CreatedAt = DateTimeOffset.UtcNow } } };
        db.SensorNodes.Add(node); await db.SaveChangesAsync();
        var link = new GatewaySensorRegistration { UavGatewayId = gateway.Id, SensorGatewayId = sensor.Id, SensorNodeId = node.Id,
            RegisteredByUserId = actor, RegisteredAt = DateTimeOffset.UtcNow };
        db.GatewaySensorRegistrations.Add(link); await db.SaveChangesAsync();
        (await client.PutAsJsonAsync(path, body)).EnsureSuccessStatusCode();
        link.RevokedAt = DateTimeOffset.UtcNow; link.RevokedByUserId = actor; await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(path, body)).StatusCode);
        Assert.Single(await db.GatewayDriverReports.Where(x => x.BoardType == board).ToListAsync());
        Assert.Single(await db.DriverCatalogAudits.Where(x => x.BoardType == board).ToListAsync());
    }
    [Fact]
    public async Task Invalid_schema_defaults_and_nul_are_400_for_both_publish_and_report()
    {
        using var admin = await Login(); var (gateway, device) = await Device(admin); using var client = device;
        var board = Board();
        foreach (var schema in new[] {
            "{\"type\":\"object\",\"properties\":{\"pin\":{\"type\":\"string\",\"default\":\"\\u0000\"}}}",
            "{\"type\":\"object\",\"properties\":{\"pin\":{\"type\":\"string\",\"minLength\":3,\"default\":\"x\"}}}" })
        {
            var manifest = Manifest(board); manifest["drivers"]![0]!["configurationSchema"] = JsonNode.Parse(schema);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(AdminPath + "/manifests", new { manifest, source = "Invalid default test" })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/device/gateways/{gateway.Id}/driver-catalog", new { sourceGatewayId = gateway.Id, manifest })).StatusCode);
        }
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.DriverCatalogAudits.AnyAsync(x => x.BoardType == board));
        Assert.False(await db.GatewayDriverReports.AnyAsync(x => x.BoardType == board));
    }
    [Fact]
    public async Task Driver_codes_named_audit_or_reports_still_have_detail_routes()
    {
        using var admin = await Login(); var manifest = Manifest(Board());
        manifest["drivers"]![0]!["driverCode"] = "AUDIT";
        manifest["drivers"]![1]!["driverCode"] = "REPORTS";
        (await admin.PostAsJsonAsync(AdminPath + "/manifests", new { manifest, source = "Route collision regression fixture" })).EnsureSuccessStatusCode();
        foreach (var code in new[] { "AUDIT", "REPORTS" })
        {
            var entries = await Data(await admin.GetAsync(AdminPath + "/" + code));
            Assert.NotEmpty(entries.EnumerateArray());
            Assert.All(entries.EnumerateArray(), x => Assert.Equal(code, x.GetProperty("driverCode").GetString()));
        }
    }
    [Fact]
    public async Task Additive_migration_preserves_existing_gateway_and_has_unique_constraints()
    {
        await using var historical = new ApiFactory { InitialMigration = "20261204075554_B913FarmStockQuantityApproval" };
        await historical.InitializeAsync();
        await using var scope = historical.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var gateway = new Gateway { Code = Guid.NewGuid().ToString("N"), Name = "Existing gateway", GatewayType = "SENSOR_GATEWAY", CreatedAt = DateTimeOffset.UtcNow };
        db.Gateways.Add(gateway); await db.SaveChangesAsync();
        var users = await db.Users.CountAsync();
        await db.GetService<IMigrator>().MigrateAsync();
        Assert.Equal(users, await db.Users.CountAsync());
        Assert.Equal("Existing gateway", await db.Gateways.Where(x => x.Id == gateway.Id).Select(x => x.Name).SingleAsync());
        Assert.Empty(await db.DriverManifestReleases.ToArrayAsync());
        Assert.False(db.Database.HasPendingModelChanges());
        var indexes = await db.Database.SqlQueryRaw<string>("SELECT indexdef AS \"Value\" FROM pg_indexes WHERE tablename IN ('driver_manifest_releases','gateway_driver_reports','sensor_driver_definitions')").ToArrayAsync();
        Assert.Contains(indexes, x => x.Contains("UNIQUE") && x.Contains("board_type, firmware_version"));
        Assert.Contains(indexes, x => x.Contains("UNIQUE") && x.Contains("gateway_id, source_gateway_id, board_type"));
    }
    private async Task<HttpClient> Login(string email = "admin@example.com", ApiFactory? host = null)
    {
        var client = (host ?? factory).CreateApiClient(); var response = await Data(await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", response.GetProperty("accessToken").GetString()); return client;
    }
    private async Task<(Gateway, HttpClient)> Device(HttpClient admin, string type = "SENSOR_GATEWAY")
    {
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var gateway = new Gateway { Code = "catalog-" + Guid.NewGuid().ToString("N"), Name = "Catalog gateway", GatewayType = type, CreatedAt = DateTimeOffset.UtcNow };
        db.Gateways.Add(gateway); await db.SaveChangesAsync();
        var key = (await Data(await admin.PostAsync($"/api/gateways/{gateway.Id}/credential", null))).GetProperty("apiKey").GetString();
        var client = factory.CreateApiClient(); client.DefaultRequestHeaders.Add("X-Gateway-Code", gateway.Code); client.DefaultRequestHeaders.Add("X-Api-Key", key); return (gateway, client);
    }
    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }
}
