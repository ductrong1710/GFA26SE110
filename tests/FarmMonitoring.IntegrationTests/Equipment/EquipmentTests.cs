using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public class EquipmentTests(ApiFactory factory)
{
    [Fact]
    public async Task Inventory_registration_filters_by_role_and_serializes_concurrent_retries()
    {
        using var admin = await Login("admin@example.com");
        using var owner = await Login("owner@example.com");
        const string path = "/api/admin/inventory/registration-candidates?deploymentRole=";
        var sku = "IOT-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var batch = "LOT-" + sku;
        var imported = await admin.PostAsJsonAsync("/api/admin/inventory/imports", new
        {
            newType = true, quantity = 2, entries = new[] { new {
                sku, batchCode = batch, title = "Station " + sku, deploymentRole = "SENSOR_GATEWAY",
                image = new { contentType = "image/png", dataBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=" }
            } }
        });
        Assert.True(imported.IsSuccessStatusCode, await imported.Content.ReadAsStringAsync());
        var query = path + "SENSOR_GATEWAY&search=" + batch + "&pageSize=1";
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(query)).StatusCode);
        var wrong = await admin.GetFromJsonAsync<JsonElement>(path + "UAV&search=" + sku);
        Assert.Empty(wrong.GetProperty("data").EnumerateArray());
        var page = await admin.GetFromJsonAsync<JsonElement>(query);
        Assert.Equal(2, page.GetProperty("pagination").GetProperty("totalItems").GetInt32());
        var row = page.GetProperty("data")[0];
        Assert.Equal("NODEMCU_V2_ESP12E", row.GetProperty("boardProfile").GetString());
        var create = new { inventoryDeviceId = row.GetProperty("inventoryDeviceId").GetInt32(),
            serialNumber = row.GetProperty("deviceCode").GetString(), code = "GW-" + sku,
            name = "IoT station", gatewayType = "SENSOR_GATEWAY", status = "OFFLINE" };
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/uavs", create)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/gateways", create with { serialNumber = "other" })).StatusCode);
        var results = await Task.WhenAll(admin.PostAsJsonAsync("/api/gateways", create), admin.PostAsJsonAsync("/api/gateways", create));
        var id = await Id(results[0]);
        Assert.Equal(id, await Id(results[1]));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/gateways", create with { code = "other" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"/api/gateways/{id}", create with { serialNumber = "other" })).StatusCode);
        var after = await admin.GetFromJsonAsync<JsonElement>(query);
        Assert.Equal(1, after.GetProperty("pagination").GetProperty("totalItems").GetInt32());
        var remaining = after.GetProperty("data")[0];
        var otherId = remaining.GetProperty("inventoryDeviceId").GetInt32();
        Assert.NotEqual(create.inventoryDeviceId, otherId);
        (await admin.PutAsJsonAsync($"/api/admin/inventory/devices/{otherId}/status",
            new { expectedStatus = 0, status = 1, reason = "Failed inspection" })).EnsureSuccessStatusCode();
        var stale = create with { inventoryDeviceId = otherId, serialNumber = remaining.GetProperty("deviceCode").GetString(), code = "ALT-" + sku };
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/gateways", stale)).StatusCode);
        var empty = await admin.GetFromJsonAsync<JsonElement>(query);
        Assert.Empty(empty.GetProperty("data").EnumerateArray());
    }

    private const string BeforePreservation = "20261128120000_SiteVisitReturnJourney";
    private const string Preservation = "20261128121000_PreserveGatewayHardwareTypes";
    private const string Normalization = "20261128122510_NormalizeGatewayTypes";
    private const string BeforeSeparation = "20261201020122_CropConversionEstimateResponses";
    private const string Separation = "20261201020200_SeparateGatewayHardwareMetadata";

    private async Task<HttpClient> Login(string email)
    {
        var client = factory.CreateApiClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        return client;
    }
    private static async Task<int> Id(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
    }

    [Fact]
    public async Task Administrator_manages_equipment_and_assigns_or_detaches_gateway()
    {
        using var op = await Login("admin@example.com");
        var code = $"UAV-{Guid.NewGuid():N}";
        var uavRequest = new { code, name = "Demo UAV", model = "Prototype", status = "OFFLINE", batteryPercent = 75 };
        var uav = await Id(await op.PostAsJsonAsync("/api/uavs", uavRequest));
        Assert.Equal(HttpStatusCode.Conflict, (await op.PostAsJsonAsync("/api/uavs", uavRequest)).StatusCode);
        var gatewayCode = $"GW-{Guid.NewGuid():N}";
        var gatewayRequest = new { code = gatewayCode, name = "Demo Gateway", gatewayType = "UAV_GATEWAY", status = "OFFLINE", firmwareVersion = "1.0", batteryPercent = 60 };
        var gateway = await Id(await op.PostAsJsonAsync("/api/gateways", gatewayRequest));
        Assert.Equal(HttpStatusCode.Conflict, (await op.PostAsJsonAsync("/api/gateways", gatewayRequest)).StatusCode);
        (await op.PostAsJsonAsync($"/api/gateways/{gateway}/assign-uav", new { uavId = uav })).EnsureSuccessStatusCode();
        Assert.Equal(uav, (await op.GetFromJsonAsync<JsonElement>($"/api/gateways/{gateway}")).GetProperty("data").GetProperty("uavId").GetInt32());
        (await op.PostAsJsonAsync($"/api/gateways/{gateway}/assign-uav", new { uavId = (int?)null })).EnsureSuccessStatusCode();
        Assert.Equal(JsonValueKind.Null, (await op.GetFromJsonAsync<JsonElement>($"/api/gateways/{gateway}")).GetProperty("data").GetProperty("uavId").ValueKind);
        (await op.PutAsJsonAsync($"/api/uavs/{uav}", new { code, name = "Updated UAV", status = "ONLINE", batteryPercent = 90 })).EnsureSuccessStatusCode();
        (await op.PutAsJsonAsync($"/api/gateways/{gateway}", new { code = gatewayCode, name = "Updated Gateway", gatewayType = "SENSOR_GATEWAY", status = "ONLINE" })).EnsureSuccessStatusCode();
        (await op.PatchAsJsonAsync($"/api/uavs/{uav}/status", new { status = "OFFLINE", isActive = false })).EnsureSuccessStatusCode();
        (await op.PatchAsJsonAsync($"/api/gateways/{gateway}/status", new { status = "OFFLINE", isActive = false })).EnsureSuccessStatusCode();
        Assert.False((await op.GetFromJsonAsync<JsonElement>($"/api/uavs/{uav}")).GetProperty("data").GetProperty("isActive").GetBoolean());
        Assert.False((await op.GetFromJsonAsync<JsonElement>($"/api/gateways/{gateway}")).GetProperty("data").GetProperty("isActive").GetBoolean());
        Assert.Single((await op.GetFromJsonAsync<JsonElement>($"/api/uavs?search={code}")).GetProperty("data").EnumerateArray());
        Assert.Single((await op.GetFromJsonAsync<JsonElement>($"/api/gateways?search={gatewayCode}")).GetProperty("data").EnumerateArray());
    }

    [Fact]
    public async Task Gateway_type_governs_registration_filter_and_uav_assignment()
    {
        using var admin = await Login("admin@example.com");
        var prefix = Guid.NewGuid().ToString("N");
        var uav = await Id(await admin.PostAsJsonAsync("/api/uavs", new { code = prefix, name = "UAV", status = "OFFLINE" }));
        var mobile = new { code = prefix + "-mobile", name = "Mobile", gatewayType = "UAV_GATEWAY",
            hardwareType = "RASPBERRY_PI", hardwareModel = " Raspberry Pi Zero 2 W ", uavId = uav, status = "OFFLINE" };
        var fixedGateway = new { code = prefix + "-sensor", name = "Fixed", gatewayType = "SENSOR_GATEWAY",
            hardwareType = "RASPBERRY_PI", uavId = (int?)null, status = "OFFLINE" };
        var mobileId = await Id(await admin.PostAsJsonAsync("/api/gateways", mobile));
        var sensorId = await Id(await admin.PostAsJsonAsync("/api/gateways", fixedGateway));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/gateways", fixedGateway with { uavId = uav })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/gateways", fixedGateway with { gatewayType = "ESP32" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/gateways", fixedGateway with { hardwareType = "UAV_GATEWAY" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/gateways?gatewayType=ESP32")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync($"/api/gateways/{sensorId}/assign-uav", new { uavId = uav })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync($"/api/gateways/{sensorId}/flight-tests",
            new { requestKey = "fixed-gateway" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"/api/gateways/{mobileId}",
            fixedGateway with { code = mobile.code })).StatusCode);
        foreach (var (type, id) in new[] { ("UAV_GATEWAY", mobileId), ("SENSOR_GATEWAY", sensorId) })
        {
            var page = await admin.GetFromJsonAsync<JsonElement>($"/api/gateways?search={prefix}&gatewayType={type}&pageSize=1");
            Assert.Equal(1, page.GetProperty("pagination").GetProperty("totalItems").GetInt32());
            var item = Assert.Single(page.GetProperty("data").EnumerateArray());
            Assert.Equal(id, item.GetProperty("id").GetInt32());
            Assert.Equal(type, item.GetProperty("gatewayType").GetString());
            Assert.Equal("RASPBERRY_PI", item.GetProperty("hardwareType").GetString());
        }
        (await admin.PostAsJsonAsync($"/api/gateways/{mobileId}/assign-uav", new { uavId = (int?)null })).EnsureSuccessStatusCode();
        var update = await admin.PutAsJsonAsync($"/api/gateways/{mobileId}", new { mobile.code, mobile.name, mobile.status, gatewayType = "SENSOR_GATEWAY" });
        update.EnsureSuccessStatusCode();
        var detail = (await admin.GetFromJsonAsync<JsonElement>($"/api/gateways/{mobileId}")).GetProperty("data");
        Assert.Equal("SENSOR_GATEWAY", detail.GetProperty("gatewayType").GetString());
        Assert.Equal("RASPBERRY_PI", detail.GetProperty("hardwareType").GetString());
        Assert.Equal("Raspberry Pi Zero 2 W", detail.GetProperty("hardwareModel").GetString());
    }

    [Fact]
    public async Task Open_mission_blocks_retyping_until_the_mission_ends()
    {
        using var admin = await Login("admin@example.com");
        var code = Guid.NewGuid().ToString("N");
        var request = new { code, name = "Mission gateway", gatewayType = "UAV_GATEWAY", status = "OFFLINE" };
        var id = await Id(await admin.PostAsJsonAsync("/api/gateways", request));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var mission = new Mission { GatewayId = id, Name = "Pending mission", Status = MissionStatus.PENDING,
            Farm = new Farm { Name = "Test farm", CreatedAt = DateTimeOffset.UtcNow }, CreatedAt = DateTimeOffset.UtcNow,
            CreatedByUserId = await db.Users.Where(x => x.Email == "owner@example.com").Select(x => x.Id).SingleAsync() };
        db.Missions.Add(mission);
        await db.SaveChangesAsync();
        var edit = request with { gatewayType = "SENSOR_GATEWAY" };
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"/api/gateways/{id}", edit)).StatusCode);
        mission.Status = MissionStatus.CANCELLED;
        await db.SaveChangesAsync();
        (await admin.PutAsJsonAsync($"/api/gateways/{id}", edit)).EnsureSuccessStatusCode();
        Assert.Equal(id, (await db.Missions.AsNoTracking().SingleAsync(x => x.Id == mission.Id)).GatewayId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Migration_keeps_gateway_identity_and_distinguishes_flight_evidence_from_hardware(bool useScript)
    {
        await using var upgrading = new ApiFactory { InitialMigration = "20261119160021_Mf02AssetsAndUavServices" };
        await upgrading.InitializeAsync();
        await using var scope = upgrading.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        var uav = new Uav { Code = "legacy-uav", Name = "Legacy UAV", CreatedAt = now };
        db.Uavs.Add(uav);
        await db.SaveChangesAsync();
        var flying = await AddHistoricalGatewayAsync(db, "mobile", "ESP32", uav.Id);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE gateways SET serial_number = {"LEGACY-ESP32-001"} WHERE id = {flying}");
        var sensor = await AddHistoricalGatewayAsync(db, "fixed", "Sensor Gateway");
        var unknown = await AddHistoricalGatewayAsync(db, "unknown", "RASPBERRY_PI");
        var conflict = await AddHistoricalGatewayAsync(db, "conflict", "SENSOR_GATEWAY", uav.Id);
        var detached = await AddHistoricalGatewayAsync(db, "detached", "Raspberry Pi");
        var other = await AddHistoricalGatewayAsync(db, "other", "Board revision X");
        var esp8266 = await AddHistoricalGatewayAsync(db, "esp8266", "ESP8266");
        var computer = await AddHistoricalGatewayAsync(db, "computer", "Mobile Computer");
        var farm = new Farm { Name = "Test farm", CreatedAt = now };
        db.Farms.Add(farm);
        var credential = new GatewayCredential { GatewayId = detached, KeyHash = new string('A', 64), CreatedAt = now };
        db.GatewayCredentials.Add(credential);
        await db.SaveChangesAsync();
        var actor = await db.Users.Select(x => x.Id).FirstAsync();
        var missionId = Assert.Single(await db.Database.SqlQuery<int>($"""
            INSERT INTO missions (farm_id, gateway_id, name, status, created_by_user_id, created_at)
            VALUES ({farm.Id}, {detached}, 'Historical flight', 'COMPLETED', {actor}, {now})
            RETURNING id AS "Value"
            """).ToArrayAsync());
        db.ChangeTracker.Clear();
        await ApplyB1Async(db, useScript);
        var rows = await db.Gateways.ToDictionaryAsync(x => x.Id);
        AssertGateway(rows[flying], "UAV_GATEWAY", "ESP32");
        AssertGateway(rows[sensor], "SENSOR_GATEWAY", null);
        AssertGateway(rows[unknown], "UNCLASSIFIED", "RASPBERRY_PI", "RASPBERRY_PI");
        AssertGateway(rows[conflict], "UNCLASSIFIED", null, "REVIEW: SENSOR_GATEWAY");
        AssertGateway(rows[detached], "UAV_GATEWAY", "RASPBERRY_PI");
        AssertGateway(rows[other], "UNCLASSIFIED", null, "Board revision X");
        AssertGateway(rows[esp8266], "UNCLASSIFIED", "ESP8266", "ESP8266");
        AssertGateway(rows[computer], "UNCLASSIFIED", "MOBILE_COMPUTER", "Mobile Computer");
        Assert.Equal("LEGACY-ESP32-001", rows[flying].SerialNumber);
        Assert.Equal(uav.Id, rows[flying].UavId);
        Assert.Equal(detached, (await db.Missions.SingleAsync(x => x.Id == missionId)).GatewayId);
        Assert.True(await db.GatewayCredentials.AnyAsync(x => x.Id == credential.Id && x.GatewayId == detached && x.KeyHash == credential.KeyHash));
        Assert.Equal(uav.Id, rows[conflict].UavId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task B1_upgrade_after_normalization_only_recovers_hardware_with_remaining_evidence(bool useScript)
    {
        await using var upgrading = new ApiFactory { InitialMigration = BeforePreservation };
        await upgrading.InitializeAsync();
        await using var scope = upgrading.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var knownRole = await AddHistoricalGatewayAsync(db, "already-normalized", "UAV_GATEWAY");
        var knownHardware = await AddHistoricalGatewayAsync(db, "not-normalized", "ESP8266");
        var historicalScript = db.GetService<IMigrator>().GenerateScript(Preservation, Normalization, MigrationsSqlGenerationOptions.NoTransactions);
        await db.Database.ExecuteSqlRawAsync(historicalScript);
        await ApplyB1Async(db, useScript);
        var rows = await db.Gateways.ToDictionaryAsync(x => x.Id);
        AssertGateway(rows[knownRole], "UAV_GATEWAY", null);
        AssertGateway(rows[knownHardware], "UNCLASSIFIED", "ESP8266", "ESP8266");
    }

    [Fact]
    public async Task B1_idempotent_migration_ranges_apply_and_replay_from_a_new_database()
    {
        await using var fresh = new ApiFactory { InitialMigration = Migration.InitialDatabase, SeedAccounts = false };
        await fresh.InitializeAsync();
        await using var scope = fresh.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Empty(await db.Database.GetAppliedMigrationsAsync());
        await ApplyB1Async(db, useScript: true);
        Assert.Empty(await db.Gateways.ToListAsync());
    }

    private static async Task ApplyB1Async(AppDbContext db, bool useScript)
    {
        if (!useScript)
            await db.Database.MigrateAsync();
        else
        {
            var migrator = db.GetService<IMigrator>();
            if (!(await db.Database.GetAppliedMigrationsAsync()).Contains(BeforePreservation))
                await migrator.MigrateAsync(BeforePreservation);
            // Historical role migrations fail when wrapped in a PostgreSQL idempotent block.
            await ReplayMigrationRangeAsync(db, migrator, BeforePreservation, Normalization);
            await migrator.MigrateAsync(BeforeSeparation);
            await ReplayMigrationRangeAsync(db, migrator, BeforeSeparation, Separation);
            // Replay the historical B1 range, then apply any newer additive migrations.
            await migrator.MigrateAsync();
        }

        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
    }

    private static async Task ReplayMigrationRangeAsync(AppDbContext db, IMigrator migrator, string from, string to)
    {
        await db.Database.OpenConnectionAsync();
        try
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = migrator.GenerateScript(from, to, MigrationsSqlGenerationOptions.Idempotent);
            await command.ExecuteNonQueryAsync();
            await command.ExecuteNonQueryAsync();
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task<int> AddHistoricalGatewayAsync(AppDbContext db, string code, string gatewayType, int? uavId = null)
    {
        var ids = db.Database.SqlQuery<int>($"""
            INSERT INTO gateways (code, name, gateway_type, status, uav_id, created_at)
            VALUES ({code}, {code}, {gatewayType}, 'OFFLINE', {uavId}, {DateTimeOffset.UtcNow})
            RETURNING id AS "Value"
            """);
        return await ids.AsAsyncEnumerable().FirstAsync();
    }

    private static void AssertGateway(Gateway gateway, string role, string? hardware, string? legacyType = null)
    {
        Assert.Equal(role, gateway.GatewayType);
        Assert.Equal(hardware, gateway.HardwareType);
        Assert.Equal(legacyType, gateway.LegacyGatewayType);
    }

    [Fact]
    public async Task Owner_catalog_requires_current_rental_assignment_and_membership()
    {
        using var admin = await Login("admin@example.com");
        using var owner = await Login("owner@example.com");
        var code = Guid.NewGuid().ToString("N");
        var uav = await Id(await admin.PostAsJsonAsync("/api/uavs", new { code, name = "Rental UAV", status = "ONLINE" }));
        var gateway = await Id(await admin.PostAsJsonAsync("/api/gateways", new { code, name = "Rental gateway", gatewayType = "UAV_GATEWAY", status = "ONLINE" }));
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/uavs/{uav}")).StatusCode);
        Assert.Empty((await owner.GetFromJsonAsync<JsonElement>($"/api/uavs?search={code}")).GetProperty("data").EnumerateArray());
        var farm = await Id(await admin.PostAsJsonAsync("/api/farms", new { name = "Rental catalog farm" }));
        await factory.AssignFarmAsync(farm, "owner@example.com");
        await factory.SeedRentalAsync(farm, uav, gateway);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"/api/gateways/{gateway}",
            new { code, name = "Rental gateway", gatewayType = "SENSOR_GATEWAY", status = "ONLINE" })).StatusCode);
        foreach (var client in new[] { owner, admin })
        {
            var devices = (await client.GetFromJsonAsync<JsonElement>($"/api/reports/devices?farmId={farm}")).GetProperty("data");
            Assert.Equal(2, devices.GetArrayLength());
            var dashboard = (await client.GetFromJsonAsync<JsonElement>($"/api/dashboard/overview?farmId={farm}")).GetProperty("data");
            Assert.Equal(1, dashboard.GetProperty("gateways").GetProperty("total").GetInt32());
        }
        foreach (var (route, id) in new[] { ("uavs", uav), ("gateways", gateway) })
        {
            var row = (await owner.GetFromJsonAsync<JsonElement>($"/api/{route}/{id}")).GetProperty("data");
            Assert.Equal(farm, row.GetProperty("rental").GetProperty("farmId").GetInt32());
            Assert.Equal("ACTIVE", row.GetProperty("rental").GetProperty("status").GetString());
            Assert.Single((await owner.GetFromJsonAsync<JsonElement>($"/api/{route}?search={code}")).GetProperty("data").EnumerateArray());
        }
        var ownerId = (await owner.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("data").GetProperty("id").GetInt32();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.RentalContracts.Where(x => x.FarmId == farm).ExecuteUpdateAsync(x => x.SetProperty(r => r.EndAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        var expired = (await owner.GetFromJsonAsync<JsonElement>($"/api/uavs/{uav}")).GetProperty("data");
        Assert.Equal("EXPIRED", expired.GetProperty("rental").GetProperty("status").GetString());
        (await admin.DeleteAsync($"/api/farms/{farm}/members/{ownerId}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/gateways/{gateway}")).StatusCode);
        Assert.Empty((await owner.GetFromJsonAsync<JsonElement>($"/api/gateways?search={code}")).GetProperty("data").EnumerateArray());
        await factory.AssignFarmAsync(farm, "owner@example.com");
        db.Missions.Add(new FarmMonitoring.Domain.Entities.Mission
        {
            Name = "Historical rental mission", FarmId = farm, UavId = uav, GatewayId = gateway,
            CreatedByUserId = ownerId, CreatedAt = DateTimeOffset.UtcNow,
            Status = FarmMonitoring.Domain.Entities.MissionStatus.COMPLETED
        });
        await db.SaveChangesAsync();
        await db.RentalDeviceAssignments.Where(x => x.Contract.FarmId == farm).ExecuteUpdateAsync(x => x.SetProperty(d => d.ReturnedAt, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/uavs/{uav}")).StatusCode);
        Assert.Empty((await owner.GetFromJsonAsync<JsonElement>($"/api/uavs?search={code}")).GetProperty("data").EnumerateArray());
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/uavs/{uav}")).StatusCode);
        Assert.Empty((await owner.GetFromJsonAsync<JsonElement>($"/api/reports/devices?farmId={farm}")).GetProperty("data").EnumerateArray());
        var returned = (await owner.GetFromJsonAsync<JsonElement>($"/api/dashboard/overview?farmId={farm}")).GetProperty("data");
        Assert.Equal(0, returned.GetProperty("gateways").GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Asset_metadata_and_assignment_retirement_history_preserve_identity_and_actor()
    {
        using var admin = await Login("admin@example.com");
        var code = Guid.NewGuid().ToString("N");
        var commissionedAt = DateTimeOffset.Parse("2026-01-01T00:00:00+07:00");
        var warrantyUntil = commissionedAt.AddYears(1);
        var uav = await Id(await admin.PostAsJsonAsync("/api/uavs", new { code, name = "Asset UAV", status = "OFFLINE", serialNumber = " SN-001 ", manufacturer = " Maker ", commissionedAt, warrantyUntil, warrantyNotes = " Parts only " }));
        var row = (await admin.GetFromJsonAsync<JsonElement>($"/api/uavs/{uav}")).GetProperty("data");
        Assert.Equal("SN-001", row.GetProperty("serialNumber").GetString());
        Assert.Equal("Maker", row.GetProperty("manufacturer").GetString());
        Assert.Equal(commissionedAt, row.GetProperty("commissionedAt").GetDateTimeOffset());
        Assert.Equal("Parts only", row.GetProperty("warrantyNotes").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/uavs/{uav}", new { code, name = "Asset", status = "OFFLINE", commissionedAt, warrantyUntil = commissionedAt.AddDays(-1) })).StatusCode);
        var gateway = await Id(await admin.PostAsJsonAsync("/api/gateways", new { code, name = "Asset gateway", gatewayType = "UAV_GATEWAY", status = "OFFLINE" }));
        (await admin.PostAsJsonAsync($"/api/gateways/{gateway}/assign-uav", new { uavId = uav })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/gateways/{gateway}/assign-uav", new { uavId = (int?)null })).EnsureSuccessStatusCode();
        (await admin.PatchAsJsonAsync($"/api/gateways/{gateway}/status", new { status = "OFFLINE", isActive = false })).EnsureSuccessStatusCode();
        var history = (await admin.GetFromJsonAsync<JsonElement>($"/api/gateways/{gateway}/history")).GetProperty("data").EnumerateArray().ToArray();
        Assert.Equal(new[] { "RETIRED", "UNASSIGNED", "ASSIGNED", "REGISTERED" }, history.Select(x => x.GetProperty("action").GetString()).ToArray());
        Assert.All(history, x => Assert.True(x.GetProperty("actorId").GetInt32() > 0));
        Assert.False((await admin.GetFromJsonAsync<JsonElement>($"/api/gateways/{gateway}")).GetProperty("data").GetProperty("isActive").GetBoolean());
        using var owner = await Login("owner@example.com");
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/gateways/{gateway}/history")).StatusCode);
        var legacy = (await admin.GetFromJsonAsync<JsonElement>($"/api/gateways/{gateway}")).GetProperty("data");
        Assert.Equal(JsonValueKind.Null, legacy.GetProperty("serialNumber").ValueKind);
    }

    [Fact]
    public async Task Equipment_validation_and_role_matrix_are_enforced()
    {
        using var op = await Login("admin@example.com");
        Assert.Equal(HttpStatusCode.BadRequest, (await op.PostAsJsonAsync("/api/uavs", new { code = "X", name = "X", status = "ONLINE", batteryPercent = 101 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await op.PostAsJsonAsync("/api/gateways", new { code = "X", name = "X", status = "ONLINE", gatewayType = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await op.PostAsJsonAsync("/api/gateways/2147483647/assign-uav", new { uavId = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await op.GetAsync("/api/uavs/2147483647")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await op.GetAsync("/api/gateways?pageSize=101")).StatusCode);
        using var engineer = await Login("engineer@example.com");
        foreach (var route in new[] { "/api/uavs", "/api/gateways" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync(route)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsJsonAsync(route, new { })).StatusCode);
        }
        using var anonymous = factory.CreateApiClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/gateways")).StatusCode);
    }
}
