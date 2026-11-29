using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public class EquipmentTests(ApiFactory factory)
{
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
        var mobile = new { code = prefix + "-mobile", name = "Mobile", gatewayType = "UAV_GATEWAY", uavId = uav, status = "OFFLINE" };
        var fixedGateway = new { code = prefix + "-sensor", name = "Fixed", gatewayType = "SENSOR_GATEWAY", uavId = (int?)null, status = "OFFLINE" };
        var mobileId = await Id(await admin.PostAsJsonAsync("/api/gateways", mobile));
        var sensorId = await Id(await admin.PostAsJsonAsync("/api/gateways", fixedGateway));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/gateways", fixedGateway with { uavId = uav })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/gateways", fixedGateway with { gatewayType = "ESP32" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/gateways?gatewayType=ESP32")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync($"/api/gateways/{sensorId}/assign-uav", new { uavId = uav })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"/api/gateways/{mobileId}",
            fixedGateway with { code = mobile.code })).StatusCode);
        foreach (var (type, id) in new[] { ("UAV_GATEWAY", mobileId), ("SENSOR_GATEWAY", sensorId) })
        {
            var page = await admin.GetFromJsonAsync<JsonElement>($"/api/gateways?search={prefix}&gatewayType={type}&pageSize=1");
            Assert.Equal(1, page.GetProperty("pagination").GetProperty("totalItems").GetInt32());
            var item = Assert.Single(page.GetProperty("data").EnumerateArray());
            Assert.Equal(id, item.GetProperty("id").GetInt32());
            Assert.Equal(type, item.GetProperty("gatewayType").GetString());
        }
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

    [Fact]
    public async Task Migration_keeps_gateway_identity_and_distinguishes_flight_evidence_from_hardware()
    {
        await using var upgrading = new ApiFactory { InitialMigration = "20261119160021_Mf02AssetsAndUavServices" };
        await upgrading.InitializeAsync();
        await using var scope = upgrading.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        var uav = new Uav { Code = "legacy-uav", Name = "Legacy UAV", CreatedAt = now };
        var flying = new Gateway { Code = "mobile", Name = "Mobile", GatewayType = "ESP32", Uav = uav, CreatedAt = now };
        var sensor = new Gateway { Code = "fixed", Name = "Fixed", GatewayType = "Sensor Gateway", CreatedAt = now };
        var unknown = new Gateway { Code = "unknown", Name = "Unconfirmed", GatewayType = "RASPBERRY_PI", CreatedAt = now };
        var conflict = new Gateway { Code = "conflict", Name = "Review", GatewayType = "SENSOR_GATEWAY", Uav = uav, CreatedAt = now };
        var detached = new Gateway { Code = "detached", Name = "Historical mission", GatewayType = "Raspberry Pi", CreatedAt = now };
        var mission = new Mission { Name = "Historical flight", Farm = new Farm { Name = "Test farm", CreatedAt = now },
            Gateway = detached, CreatedByUserId = await db.Users.Select(x => x.Id).FirstAsync(), Status = MissionStatus.COMPLETED, CreatedAt = now };
        db.Missions.Add(mission);
        var credential = new GatewayCredential { Gateway = detached, KeyHash = new string('A', 64), CreatedAt = now };
        db.GatewayCredentials.Add(credential);
        db.Gateways.AddRange(flying, sensor, unknown, conflict);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await db.Database.MigrateAsync();
        var types = await db.Gateways.ToDictionaryAsync(x => x.Id, x => x.GatewayType);
        Assert.Equal("UAV_GATEWAY", types[flying.Id]);
        Assert.Equal("SENSOR_GATEWAY", types[sensor.Id]);
        Assert.Equal("RASPBERRY_PI", types[unknown.Id]);
        Assert.Equal("REVIEW: SENSOR_GATEWAY", types[conflict.Id]);
        Assert.Equal("UAV_GATEWAY", types[detached.Id]);
        Assert.Equal(detached.Id, (await db.Missions.SingleAsync(x => x.Id == mission.Id)).GatewayId);
        Assert.True(await db.GatewayCredentials.AnyAsync(x => x.Id == credential.Id && x.GatewayId == detached.Id && x.KeyHash == credential.KeyHash));
        Assert.Equal(uav.Id, (await db.Gateways.SingleAsync(x => x.Id == conflict.Id)).UavId);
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
