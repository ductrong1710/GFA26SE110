using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;

namespace FarmMonitoring.IntegrationTests;

public sealed partial class DeviceMissionTests : IAsyncLifetime
{
    private readonly ApiFactory factory = new();
    private int gatewayId, otherGatewayId, sensorGatewayId, farmId, sensorId, uavId;
    private HttpClient human = null!, administrator = null!, device = null!;
    public async Task InitializeAsync()
    {
        await factory.InitializeAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var farm = new Farm { Name = "Device mission farm", CreatedAt = DateTimeOffset.UtcNow };
        var node = new SensorNode { DeviceCode = "SENSOR-001", Name = "Sensor", Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow,
            Zone = new Zone { Name = "Zone", Farm = farm, CreatedAt = DateTimeOffset.UtcNow } };
        var uav = new Uav { Code = "mission-uav", Name = "UAV", Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow };
        var gateway = new Gateway { Code = "integration-gateway", Name = "Gateway", GatewayType = GatewayTypes.Uav, Uav = uav, Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow };
        var other = new Gateway { Code = "sync-gateway-2", Name = "Other", GatewayType = GatewayTypes.Uav, Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow };
        db.SensorChannels.Add(new SensorChannel { SensorNode = node, ChannelCode = "temperature", CreatedAt = DateTimeOffset.UtcNow,
            SensorType = new SensorType { Code = "temperature", Name = "Temperature" } });
        db.Gateways.AddRange(gateway, other);
        await db.SaveChangesAsync();
        gatewayId = gateway.Id; otherGatewayId = other.Id; farmId = farm.Id; sensorId = node.Id; uavId = uav.Id;
        await factory.SeedDeviceCredentialAsync(gatewayId);
        await factory.SeedDeviceCredentialAsync(otherGatewayId);
        human = factory.CreateApiClient();
        var login = await Data(await human.PostAsJsonAsync("/api/auth/login", new { email = "owner@example.com", password = "Test-password-123!" }));
        human.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        await factory.AssignFarmAsync(farmId, "owner@example.com");
        await factory.SeedRentalAsync(farmId, uavId, gatewayId);
        sensorGatewayId = await factory.SeedSensorGatewayRegistrationAsync(farmId, sensorId, gatewayId);
        administrator = factory.CreateApiClient();
        var adminLogin = await Data(await administrator.PostAsJsonAsync("/api/auth/login", new { email = "admin@example.com", password = "Test-password-123!" }));
        administrator.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminLogin.GetProperty("accessToken").GetString());
        device = factory.CreateApiClient();
        device.DefaultRequestHeaders.Add("X-Gateway-Code", "integration-gateway");
        device.DefaultRequestHeaders.Add("X-Api-Key", factory.DeviceKey);
    }
    public async Task DisposeAsync() { human?.Dispose(); device?.Dispose(); await factory.DisposeAsync(); }
    private string Root => $"/api/device/gateways/{gatewayId}/missions";

    [Fact]
    public async Task Esp_overview_is_admin_only_and_presence_never_crosses_or_reactivates_a_registration()
    {
        var root = $"/api/gateways/{gatewayId}/sensor-gateways";
        var list = root + "/esp8266";
        var post = $"/api/device/gateways/{gatewayId}/sensor-presence";
        int zoneId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            zoneId = await db.SensorNodes.Where(x => x.Id == sensorId).Select(x => x.ZoneId).SingleAsync();
            var board = await db.Gateways.SingleAsync(x => x.Id == sensorGatewayId);
            board.HardwareType = GatewayHardwareTypes.Esp8266;
            await db.SaveChangesAsync();
        }
        var initial = Assert.Single((await Data(await administrator.GetAsync(list))).EnumerateArray());
        Assert.Equal("UNKNOWN", initial.GetProperty("status").GetString());
        Assert.Equal("Sensor Gateway", initial.GetProperty("sensorGatewayName").GetString());
        var sample = new { sensorGatewayId, deviceCode = "SENSOR-001", farmId, zoneId,
            seenAt = DateTimeOffset.UtcNow, firmwareVersion = "1.3.0", chipId = "ABC123" };
        Assert.Equal(HttpStatusCode.Forbidden, (await human.GetAsync(list)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await device.GetAsync(list)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await device.PostAsJsonAsync($"/api/device/gateways/{otherGatewayId}/sensor-presence", new[] { sample })).StatusCode);
        Assert.Equal(0, (await Data(await device.PostAsJsonAsync(post, new[] { sample with { zoneId = zoneId + 1 } }))).GetInt32());
        Assert.Equal(0, (await Data(await device.PostAsJsonAsync(post, new[] { sample with { farmId = farmId + 1 } }))).GetInt32());
        Assert.Equal(1, (await Data(await device.PostAsJsonAsync(post, new[] { sample }))).GetInt32());
        Assert.Equal(0, (await Data(await device.PostAsJsonAsync(post, new[] { sample }))).GetInt32());
        Assert.Equal(0, (await Data(await device.PostAsJsonAsync(post, new[] {
            sample with { chipId = "ABC124", seenAt = DateTimeOffset.UtcNow } }))).GetInt32());
        var item = Assert.Single((await Data(await administrator.GetAsync(list))).EnumerateArray());
        Assert.Equal("ABC123", item.GetProperty("chipId").GetString());
        Assert.Equal("ONLINE", item.GetProperty("status").GetString());
        Assert.Equal("1.3.0", item.GetProperty("firmwareVersion").GetString());
        Assert.Equal("Zone", item.GetProperty("zoneName").GetString());
        Assert.Empty((await Data(await administrator.GetAsync($"/api/gateways/{otherGatewayId}/sensor-gateways/esp8266"))).EnumerateArray());
        await Data(await administrator.DeleteAsync($"{root}/{sensorGatewayId}"));
        Assert.Equal(0, (await Data(await device.PostAsJsonAsync(post, new[] { sample with { seenAt = DateTimeOffset.UtcNow } }))).GetInt32());
        Assert.Empty((await Data(await administrator.GetAsync(list))).EnumerateArray());
        var old = Assert.Single((await Data(await administrator.GetAsync(list + "?history=true"))).EnumerateArray());
        Assert.Equal("REVOKED", old.GetProperty("status").GetString());
        Assert.Equal(item.GetProperty("id").GetInt32(), old.GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Collection_target_api_requires_gateway_credential_and_current_farm_rental()
    {
        var response = await device.GetAsync($"/api/device/gateways/{gatewayId}/collection-targets");
        var data = await Data(response);
        var target = Assert.Single(data.EnumerateArray());
        Assert.Equal(sensorGatewayId, target.GetProperty("sensorGatewayId").GetInt32());
        Assert.Equal(sensorId, target.GetProperty("sensorNodeId").GetInt32());

        var registrationPath = $"/api/gateways/{gatewayId}/sensor-gateways";
        int unconfiguredGatewayId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var unconfigured = new Gateway { Code = "unconfigured-sensor-gateway", Name = "No installation Zone", GatewayType = GatewayTypes.Sensor,
                Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow };
            db.Gateways.Add(unconfigured);
            await db.SaveChangesAsync();
            unconfiguredGatewayId = unconfigured.Id;
        }
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await administrator.PostAsJsonAsync(registrationPath, new { sensorGatewayId = unconfiguredGatewayId, sensorNodeId = sensorId })).StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await db.GatewaySensorRegistrations.AnyAsync(x => x.SensorGatewayId == unconfiguredGatewayId));
        }
        var duplicate = await administrator.PostAsJsonAsync(registrationPath, new { sensorGatewayId, sensorNodeId = sensorId });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var mission = await Data(await human.PostAsJsonAsync("/api/missions", Plan()));
        var missionId = mission.GetProperty("id").GetInt32();
        var start = DateTimeOffset.UtcNow.AddMinutes(5);
        await Data(await human.PostAsJsonAsync($"/api/missions/{missionId}/schedule",
            new { scheduledStartAt = start, scheduledEndAt = start.AddMinutes(10) }));
        await Data(await administrator.DeleteAsync($"{registrationPath}/{sensorGatewayId}"));
        Assert.Empty((await Data(await device.GetAsync($"/api/device/gateways/{gatewayId}/collection-targets"))).EnumerateArray());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await device.GetAsync(Root + "/next")).StatusCode);
        await Data(await administrator.PostAsJsonAsync(registrationPath, new { sensorGatewayId, sensorNodeId = sensorId }));
        Assert.Equal(missionId, (await Data(await device.GetAsync(Root + "/next"))).GetProperty("id").GetInt32());
        var history = await Data(await administrator.GetAsync(registrationPath + "?includeHistory=true"));
        Assert.Equal(2, history.GetArrayLength());
        Assert.Single(history.EnumerateArray(), x => x.GetProperty("revokedAt").ValueKind == JsonValueKind.Null);

        using var anonymous = factory.CreateApiClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.GetAsync($"/api/device/gateways/{gatewayId}/collection-targets")).StatusCode);

        var mismatch = await device.GetAsync($"/api/device/gateways/{otherGatewayId}/collection-targets");
        Assert.Equal(HttpStatusCode.Forbidden, mismatch.StatusCode);
    }

    private async Task<(int Id, int Revision)> LaunchMission()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Uavs.Where(x => x.Id == uavId).ExecuteUpdateAsync(x => x.SetProperty(u => u.Model, "DJI Tello"));
        var plan = JsonSerializer.SerializeToNode(Plan())!.AsObject();
        plan["waypoints"]![0]!["altitudeM"] = 1m;
        var id = (await Data(await human.PostAsJsonAsync("/api/missions", plan))).GetProperty("id").GetInt32();
        var start = DateTimeOffset.UtcNow.AddMinutes(2);
        await Data(await human.PostAsJsonAsync($"/api/missions/{id}/schedule", new { scheduledStartAt = start, scheduledEndAt = start.AddMinutes(5) }));
        var pulled = await Data(await device.GetAsync(Root + "/next"));
        await Data(await device.PostAsJsonAsync($"{Root}/{id}/downloaded", new { }));
        return (id, pulled.GetProperty("planRevision").GetInt32());
    }

    [Fact]
    public async Task Remote_launch_requires_confirmation_current_boot_due_time_and_is_consumed_once()
    {
        var (id, revision) = await LaunchMission();
        var session = new string('a', 32);
        var ready = new { session, planRevision = revision };
        var approve = new { session, planRevision = revision, confirmAircraftReady = true, confirmAreaClear = true };
        Assert.Equal(HttpStatusCode.Conflict, (await device.PostAsJsonAsync($"{Root}/{id}/launch/consume", ready)).StatusCode);
        Assert.Equal("AWAITING_CONFIRMATION", (await Data(await device.PostAsJsonAsync($"{Root}/{id}/launch/ready", ready))).GetProperty("state").GetString());
        await Data(await human.PostAsJsonAsync($"/api/missions/{id}/launch/approve", approve));
        Assert.Equal(HttpStatusCode.Conflict, (await device.PostAsJsonAsync($"{Root}/{id}/launch/consume", ready)).StatusCode);
        // A reboot invalidates even a recently granted approval.
        var reboot = new { session = new string('b', 32), planRevision = revision };
        Assert.Equal("AWAITING_CONFIRMATION", (await Data(await device.PostAsJsonAsync($"{Root}/{id}/launch/ready", reboot))).GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await human.PostAsJsonAsync($"/api/missions/{id}/launch/approve", approve)).StatusCode);
        await Data(await device.PostAsJsonAsync($"{Root}/{id}/launch/ready", ready));
        await Data(await human.PostAsJsonAsync($"/api/missions/{id}/launch/approve", approve));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Missions.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(m => m.ScheduledStartAt, DateTimeOffset.UtcNow.AddSeconds(-2)));
        }
        var responses = await Task.WhenAll(device.PostAsJsonAsync($"{Root}/{id}/launch/consume", ready), device.PostAsJsonAsync($"{Root}/{id}/launch/consume", ready));
        var states = new List<string?>();
        foreach (var response in responses) states.Add((await Data(response)).GetProperty("state").GetString());
        Assert.Single(states, x => x == "START_ACCEPTED");
        Assert.Single(states, x => x == "CONSUMED");
        Assert.Equal("CONSUMED", (await Data(await device.PostAsJsonAsync($"{Root}/{id}/launch/ready", reboot))).GetProperty("state").GetString());
    }

    [Fact]
    public async Task Launch_rejects_stale_plan_and_expiry_cancels_without_starting()
    {
        var (id, revision) = await LaunchMission();
        var session = new string('a', 32);
        Assert.Equal(HttpStatusCode.Conflict, (await device.PostAsJsonAsync($"{Root}/{id}/launch/ready", new { session, planRevision = revision - 1 })).StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Missions.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(m => m.ScheduledStartAt, DateTimeOffset.UtcNow.AddMinutes(-2)));
        }
        Assert.Equal("MISSED", (await Data(await device.PostAsJsonAsync($"{Root}/{id}/launch/ready", new { session, planRevision = revision }))).GetProperty("state").GetString());
        var mission = await Data(await human.GetAsync($"/api/missions/{id}"));
        Assert.Equal("CANCELLED", mission.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, mission.GetProperty("startedAt").ValueKind);
        using var anonymous = factory.CreateApiClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/missions/{id}/launch")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await human.PostAsJsonAsync($"{Root}/{id}/launch/ready", new { session, planRevision = revision })).StatusCode);
    }

    [Fact]
    public async Task Registration_revoked_after_download_and_launch_ready_denies_launch_consume()
    {
        var (id, revision) = await LaunchMission();
        var session = new string('c', 32);
        var request = new { session, planRevision = revision };
        var approve = new { session, planRevision = revision, confirmAircraftReady = true, confirmAreaClear = true };
        Assert.Equal("AWAITING_CONFIRMATION", (await Data(await device.PostAsJsonAsync($"{Root}/{id}/launch/ready", request)))
            .GetProperty("state").GetString());
        await Data(await human.PostAsJsonAsync($"/api/missions/{id}/launch/approve", approve));

        // The mission is already downloaded and Launch Ready was approved. Revoking the target
        // between these calls must be checked again at the atomic consume/start transition.
        await Data(await administrator.DeleteAsync($"/api/gateways/{gatewayId}/sensor-gateways/{sensorGatewayId}"));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Missions.Where(x => x.Id == id).ExecuteUpdateAsync(x => x
                .SetProperty(m => m.ScheduledStartAt, DateTimeOffset.UtcNow.AddSeconds(-2)));
        }

        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await device.PostAsJsonAsync($"{Root}/{id}/launch/consume", request)).StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var mission = await db.Missions.SingleAsync(x => x.Id == id);
            Assert.Equal(MissionStatus.SCHEDULED, mission.Status);
            Assert.Null(mission.LaunchConsumedAt);
            Assert.Null(mission.StartedAt);
            Assert.DoesNotContain(await db.MissionLogs.Where(x => x.MissionId == id).ToArrayAsync(), x => x.LogType == "STARTED");
            Assert.True(await db.GatewaySensorRegistrations.AnyAsync(x => x.SensorGatewayId == sensorGatewayId && x.RevokedAt != null));
        }
    }

    [Fact]
    public async Task Farm_rental_expiry_after_download_denies_launch_consume_and_start()
    {
        var (id, revision) = await LaunchMission();
        var session = new string('e', 32);
        var request = new { session, planRevision = revision };
        var approve = new { session, planRevision = revision, confirmAircraftReady = true, confirmAreaClear = true };
        Assert.Equal("AWAITING_CONFIRMATION", (await Data(await device.PostAsJsonAsync($"{Root}/{id}/launch/ready", request)))
            .GetProperty("state").GetString());
        await Data(await human.PostAsJsonAsync($"/api/missions/{id}/launch/approve", approve));

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var expiredAt = DateTimeOffset.UtcNow.AddSeconds(-2);
            await db.RentalContracts.Where(x => x.FarmId == farmId)
                .ExecuteUpdateAsync(x => x.SetProperty(r => r.EndAt, expiredAt));
            await db.Missions.Where(x => x.Id == id)
                .ExecuteUpdateAsync(x => x.SetProperty(m => m.ScheduledStartAt, expiredAt));
        }

        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await device.PostAsJsonAsync($"{Root}/{id}/launch/consume", request)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await human.PostAsJsonAsync($"/api/missions/{id}/start", new { })).StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var mission = await db.Missions.SingleAsync(x => x.Id == id);
            Assert.Equal(MissionStatus.SCHEDULED, mission.Status);
            Assert.Null(mission.LaunchConsumedAt);
            Assert.Null(mission.StartedAt);
            Assert.DoesNotContain(await db.MissionLogs.Where(x => x.MissionId == id).ToArrayAsync(), x => x.LogType == "STARTED");
        }
    }
    private object Plan(int waypointSequence = 2) => new {
        name = "Autonomous mission", farmId, gatewayId, uavId, sensorNodeIds = new[] { sensorId },
        targetAssignments = new[] { new { sensorNodeId = sensorId, waypointSequenceNo = waypointSequence, sequenceNo = 1 } },
        waypoints = new[] { new { sequenceNo = 2, localX = 0.5m, localY = 0m, altitudeM = 0.35m, actionType = "COLLECT", plannedHoldSeconds = 10 } }
    };
    [Fact]
    public async Task Launch_approval_enforces_human_roles_farm_scope_and_both_confirmations()
    {
        var (id, revision) = await LaunchMission();
        var session = new string('a', 32);
        await Data(await device.PostAsJsonAsync($"{Root}/{id}/launch/ready", new { session, planRevision = revision }));
        var request = new { session, planRevision = revision, confirmAircraftReady = true, confirmAreaClear = true };
        foreach (var email in new[] { "owner@example.com", "engineer@example.com" })
        {
            if (email.StartsWith("owner"))
            {
                await using var scope = factory.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await db.UserFarms.Where(x => x.FarmId == farmId && x.User.Email == email).ExecuteDeleteAsync();
            }
            using var client = factory.CreateApiClient();
            var login = await Data(await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" }));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/missions/{id}/launch")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"/api/missions/{id}/launch/approve", request)).StatusCode);
            await factory.AssignFarmAsync(farmId, email);
            Assert.Equal(email.StartsWith("owner") ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
                (await client.GetAsync($"/api/missions/{id}/launch")).StatusCode);
            var response = await client.PostAsJsonAsync($"/api/missions/{id}/launch/approve", request);
            if (email.StartsWith("owner")) response.EnsureSuccessStatusCode();
            else Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await administrator.PostAsJsonAsync($"/api/missions/{id}/launch/approve", request)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await human.PostAsJsonAsync($"/api/missions/{id}/launch/approve",
            new { session, planRevision = revision, confirmAircraftReady = true, confirmAreaClear = false })).StatusCode);
    }
    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {json}");
        Assert.True(json.GetProperty("success").GetBoolean());
        return json.GetProperty("data");
    }
    [Theory]
    [InlineData(GatewayTypes.Sensor)]
    [InlineData("UNCLASSIFIED")]
    public async Task Non_uav_gateway_cannot_create_schedule_download_or_execute_a_flight(string role)
    {
        var draft = (await Data(await human.PostAsJsonAsync("/api/missions", Plan()))).GetProperty("id").GetInt32();
        var scheduled = await Scheduled();
        // Model an inconsistent pre-migration plan without weakening the equipment API guard.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Gateways.Where(x => x.Id == gatewayId).ExecuteUpdateAsync(set => set
            .SetProperty(g => g.UavId, g => role == GatewayTypes.Sensor ? null : g.UavId).SetProperty(g => g.GatewayType, role));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await human.PostAsJsonAsync("/api/missions", Plan())).StatusCode);
        var start = DateTimeOffset.UtcNow.AddHours(3);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await human.PostAsJsonAsync($"/api/missions/{draft}/schedule",
            new { scheduledStartAt = start, scheduledEndAt = start.AddHours(1) })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await device.GetAsync(Root + "/next")).StatusCode);
        foreach (var action in new[] { "downloaded", "launch/ready", "launch/consume", "start" })
        {
            var result = await device.PostAsJsonAsync($"{Root}/{scheduled}/{action}", new { session = new string('a', 32), planRevision = 1 });
            Assert.Equal(HttpStatusCode.Forbidden, result.StatusCode);
        }
        Assert.Equal(MissionStatus.SCHEDULED, await db.Missions.Where(x => x.Id == scheduled).Select(x => x.Status).SingleAsync());
    }

    private async Task<int> Scheduled()
    {
        var created = await Data(await human.PostAsJsonAsync("/api/missions", Plan()));
        var id = created.GetProperty("id").GetInt32();
        var start = DateTimeOffset.UtcNow.AddHours(1);
        await Data(await human.PostAsJsonAsync($"/api/missions/{id}/schedule", new { scheduledStartAt = start, scheduledEndAt = start.AddHours(1) }));
        return id;
    }

    [Fact]
    public async Task Flight_test_reservation_and_mission_schedule_exclude_each_other()
    {
        var missionId=(await Data(await human.PostAsJsonAsync("/api/missions",Plan()))).GetProperty("id").GetInt32();
        var testId=(await Data(await administrator.PostAsJsonAsync($"/api/gateways/{gatewayId}/flight-tests",new {requestKey="mission-exclusion"}))).GetProperty("id").GetInt32();
        var start=DateTimeOffset.UtcNow.AddHours(1);
        var schedule=new {scheduledStartAt=start,scheduledEndAt=start.AddHours(1)};
        Assert.Equal(HttpStatusCode.Conflict,(await human.PostAsJsonAsync($"/api/missions/{missionId}/schedule",schedule)).StatusCode);
        await using(var scope=factory.Services.CreateAsyncScope()) {
            var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.FlightTests.Where(x=>x.Id==testId).ExecuteUpdateAsync(x=>x.SetProperty(t=>t.ExpiresAt,DateTimeOffset.UtcNow.AddSeconds(-1)));
        }
        await Data(await human.PostAsJsonAsync($"/api/missions/{missionId}/schedule",schedule));
        Assert.Equal(HttpStatusCode.Conflict,(await administrator.PostAsJsonAsync($"/api/gateways/{gatewayId}/flight-tests",new {requestKey="mission-busy"})).StatusCode);
    }

    [Fact]
    public async Task Tello_schedule_and_start_validate_profile_and_download_retry_survives_start()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var uav = (await db.Uavs.FindAsync(uavId))!;
        uav.Model = "DJI Tello EDU";
        await db.SaveChangesAsync();
        var plan = JsonSerializer.SerializeToNode(Plan())!.AsObject();
        var id = (await Data(await human.PostAsJsonAsync("/api/missions", plan))).GetProperty("id").GetInt32();
        var start = DateTimeOffset.UtcNow.AddHours(1);
        var schedule = new { scheduledStartAt = start, scheduledEndAt = start.AddHours(1) };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await human.PostAsJsonAsync($"/api/missions/{id}/schedule", schedule)).StatusCode);
        plan["waypoints"]![0]!["altitudeM"] = 1m;
        plan["waypoints"]![0]!["actionType"] = "COLLECT_SENSOR";
        await Data(await human.PutAsJsonAsync($"/api/missions/{id}", plan));
        await Data(await human.PostAsJsonAsync($"/api/missions/{id}/schedule", schedule));
        Assert.Equal(HttpStatusCode.Conflict, (await human.PostAsJsonAsync($"/api/missions/{id}/start", new { })).StatusCode);
        var pulled = await Data(await device.GetAsync(Root + "/next"));
        Assert.Equal("COLLECT", pulled.GetProperty("waypoints")[0].GetProperty("actionType").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await device.PostAsJsonAsync($"{Root}/{id}/start", new { })).StatusCode);
        await Data(await device.PostAsJsonAsync($"{Root}/{id}/downloaded", new { }));
        // Revalidate persisted plans at start, including plans created before these rules.
        var waypoint = await db.MissionWaypoints.SingleAsync(w => w.MissionId == id);
        waypoint.LocalX = .1m;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await device.PostAsJsonAsync($"{Root}/{id}/start", new { })).StatusCode);
        waypoint.LocalX = .5m;
        await db.SaveChangesAsync();
        var first = await Data(await device.PostAsJsonAsync($"{Root}/{id}/start", new { }));
        var retry = await Data(await device.PostAsJsonAsync($"{Root}/{id}/downloaded", new { }));
        Assert.Equal("RUNNING", retry.GetProperty("status").GetString());
        Assert.Equal(first.GetProperty("startedAt").GetString(), retry.GetProperty("startedAt").GetString());
        await Data(await device.PostAsJsonAsync($"{Root}/{id}/start", new { }));
        Assert.Equal(1, await db.MissionLogs.CountAsync(l => l.MissionId == id && l.LogType == "DOWNLOADED"));
        Assert.Equal(1, await db.MissionLogs.CountAsync(l => l.MissionId == id && l.LogType == "STARTED"));
        await Data(await device.PostAsJsonAsync($"{Root}/{id}/cancel", new { reason = "Done" }));
        Assert.Equal(HttpStatusCode.Conflict, (await device.PostAsJsonAsync($"{Root}/{id}/downloaded", new { })).StatusCode);
    }

    [Fact]
    public async Task Running_mission_without_download_log_cannot_create_late_download_ack()
    {
        var id = await Scheduled();
        await Data(await device.PostAsJsonAsync($"{Root}/{id}/start", new { }));
        Assert.Equal(HttpStatusCode.Conflict, (await device.PostAsJsonAsync($"{Root}/{id}/downloaded", new { })).StatusCode);
    }

    [Fact]
    public async Task Mapping_is_explicit_persisted_and_unknown_waypoint_is_rejected()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await human.PostAsJsonAsync("/api/missions", Plan(99))).StatusCode);
        var result = await Data(await human.PostAsJsonAsync("/api/missions", Plan()));
        var id = result.GetProperty("id").GetInt32();
        Assert.Equal(result.GetProperty("waypoints")[0].GetProperty("id").GetInt32(), result.GetProperty("targets")[0].GetProperty("waypointId").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await human.PutAsJsonAsync($"/api/missions/{id}", Plan(99))).StatusCode);
        var persisted = await Data(await human.GetAsync($"/api/missions/{id}"));
        Assert.Equal(result.GetProperty("targets")[0].GetProperty("waypointId").GetInt32(), persisted.GetProperty("targets")[0].GetProperty("waypointId").GetInt32());
    }

    [Fact]
    public async Task Device_pull_requires_device_credentials_and_returns_only_assigned_plan()
    {
        using var anonymous = factory.CreateApiClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Root + "/next")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await human.GetAsync(Root + "/next")).StatusCode);
        anonymous.DefaultRequestHeaders.Add("X-Gateway-Code", "integration-gateway");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Root + "/next")).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Data(await device.GetAsync(Root + "/next"))).ValueKind);
        var id = await Scheduled();
        Assert.Equal(HttpStatusCode.Forbidden, (await device.GetAsync($"/api/device/gateways/{otherGatewayId}/missions/next")).StatusCode);
        var plan = await Data(await device.GetAsync(Root + "/next"));
        Assert.Equal(id, plan.GetProperty("id").GetInt32());
        Assert.Equal("SENSOR-001", plan.GetProperty("targets")[0].GetProperty("deviceCode").GetString());
        Assert.Equal(2, plan.GetProperty("targets")[0].GetProperty("waypointSequenceNo").GetInt32());
        Assert.Equal(plan.GetProperty("waypoints")[0].GetProperty("id").GetInt32(), plan.GetProperty("targets")[0].GetProperty("waypointId").GetInt32());
        Assert.False(plan.TryGetProperty("apiKey", out _));
        using var other = factory.CreateApiClient();
        other.DefaultRequestHeaders.Add("X-Gateway-Code", "sync-gateway-2"); other.DefaultRequestHeaders.Add("X-Api-Key", factory.DeviceKey);
        Assert.Equal(JsonValueKind.Null, (await Data(await other.GetAsync($"/api/device/gateways/{otherGatewayId}/missions/next"))).ValueKind);
        foreach (var action in new[] { "downloaded", "start", "complete", "fail", "cancel" })
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync($"/api/device/gateways/{otherGatewayId}/missions/{id}/{action}", new { failureReason = "TIMEOUT", reason = "Abort" })).StatusCode);
    }

    [Fact]
    public async Task Download_start_sync_complete_are_idempotent_and_preserve_actor_and_outcomes()
    {
        var id = await Scheduled();
        foreach (var action in new[] { "downloaded", "start" })
        {
            var responses = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => device.PostAsJsonAsync($"{Root}/{id}/{action}", new { })));
            foreach (var response in responses) await Data(response);
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var mission = await db.Missions.FindAsync(id);
            Assert.Equal(action == "downloaded" ? MissionStatus.SCHEDULED : MissionStatus.RUNNING, mission!.Status);
            var log = Assert.Single(await db.MissionLogs.Where(x => x.MissionId == id && x.LogType == (action == "downloaded" ? "DOWNLOADED" : "STARTED")).ToListAsync());
            Assert.Equal(gatewayId, log.GatewayId); Assert.Null(log.UserId);
            if (action == "start") Assert.NotNull(mission.StartedAt);
        }
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await device.PostAsJsonAsync($"{Root}/{id}/complete", new { })).StatusCode);
        var measured = DateTimeOffset.UtcNow.AddMinutes(-1);
        var sync = new { batchKey = "mission-batch", missionId = id,
            records = new[] { new { sensorNodeCode = "SENSOR-001", channelCode = "temperature", sourceRecordKey = "reading-1", value = 25, measuredAt = measured, collectedAt = measured.AddSeconds(1) } },
            collectionResults = new[] { new { sensorNodeId = sensorId, status = "SUCCESS", attemptNo = 1, recordsReceived = 1 } } };
        for (var i = 0; i < 2; i++)
        {
            var synced = await Data(await device.PostAsJsonAsync($"/api/device/gateways/{gatewayId}/sync", sync));
            Assert.True(1 == synced.GetProperty("accepted").GetInt32(), synced.ToString());
        }
        foreach (var response in await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => device.PostAsJsonAsync($"{Root}/{id}/complete", new { })))) await Data(response);
        await using var finalScope = factory.Services.CreateAsyncScope();
        var finalDb = finalScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var final = await finalDb.Missions.Include(x => x.Targets).SingleAsync(x => x.Id == id);
        Assert.Equal(MissionStatus.COMPLETED, final.Status); Assert.NotNull(final.CompletedAt);
        Assert.Equal(MissionTargetStatus.COLLECTED, Assert.Single(final.Targets).Status);
        Assert.Single(await finalDb.SensorReadings.Where(x => x.MissionId == id).ToListAsync());
        Assert.Single(await finalDb.CollectionAttempts.Where(x => x.MissionId == id).ToListAsync());
        Assert.Single(await finalDb.MissionLogs.Where(x => x.MissionId == id && x.LogType == "COMPLETED").ToListAsync());
    }

    [Fact]
    public async Task Failure_requires_reason_and_retry_does_not_duplicate_alert_or_rewrite_result()
    {
        var id = await Scheduled();
        Assert.Equal(HttpStatusCode.Conflict, (await device.PostAsJsonAsync($"{Root}/{id}/fail", new { failureReason = "TIMEOUT" })).StatusCode);
        await Data(await device.PostAsJsonAsync($"{Root}/{id}/start", new { }));
        Assert.Equal(HttpStatusCode.BadRequest, (await device.PostAsJsonAsync($"{Root}/{id}/fail", new { note = "Not a reason" })).StatusCode);
        var first = await Data(await device.PostAsJsonAsync($"{Root}/{id}/fail", new { failureReason = " SENSOR_TIMEOUT ", note = "Sensor not discovered" }));
        var retry = await Data(await device.PostAsJsonAsync($"{Root}/{id}/fail", new { failureReason = "SENSOR_TIMEOUT", note = "retry" }));
        Assert.Equal("FAILED", retry.GetProperty("status").GetString());
        Assert.Equal("SENSOR_TIMEOUT", retry.GetProperty("failureReason").GetString());
        Assert.Equal(first.GetProperty("completedAt").GetString(), retry.GetProperty("completedAt").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await device.PostAsJsonAsync($"{Root}/{id}/fail", new { failureReason = "DIFFERENT" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await device.PostAsJsonAsync($"{Root}/{id}/complete", new { })).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var log = Assert.Single(await db.MissionLogs.Where(x => x.MissionId == id && x.LogType == "FAILED").ToListAsync());
        Assert.Null(log.UserId); Assert.Equal(gatewayId, log.GatewayId);
        var alert = Assert.Single(await db.Alerts.Where(x => x.MissionId == id && x.AlertType == AlertType.MISSION_ERROR).ToListAsync());
        Assert.Equal(AlertSeverity.CRITICAL, alert.Severity);
    }

    [Fact]
    public async Task Concurrent_web_cancel_and_device_start_cannot_resurrect_cancelled_mission()
    {
        var id = await Scheduled();
        var responses = await Task.WhenAll(human.PostAsJsonAsync($"/api/missions/{id}/cancel", new { reason = "Web cancelled" }),
            device.PostAsJsonAsync($"{Root}/{id}/start", new { }));
        Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
        Assert.Contains(responses[1].StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict });
        Assert.Equal(HttpStatusCode.Conflict, (await device.PostAsJsonAsync($"{Root}/{id}/start", new { })).StatusCode);
        await Data(await device.PostAsJsonAsync($"{Root}/{id}/cancel", new { reason = "Safe abort finished" }));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(MissionStatus.CANCELLED, (await db.Missions.FindAsync(id))!.Status);
        Assert.Single(await db.MissionLogs.Where(x => x.MissionId == id && x.LogType == "CANCELLED").ToListAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Device_cancel_preserves_existing_scheduled_and_running_semantics(bool running)
    {
        var id = await Scheduled();
        if (running) await Data(await device.PostAsJsonAsync($"{Root}/{id}/start", new { }));
        for (var i = 0; i < 2; i++)
            Assert.Equal("CANCELLED", (await Data(await device.PostAsJsonAsync($"{Root}/{id}/cancel", new { reason = "Operator aborted" }))).GetProperty("status").GetString());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var log = Assert.Single(await db.MissionLogs.Where(x => x.MissionId == id && x.LogType == "CANCELLED").ToListAsync());
        Assert.Null(log.UserId); Assert.Equal(gatewayId, log.GatewayId); Assert.Equal("Operator aborted", log.Message);
    }

    [Fact]
    public async Task Legacy_draft_cannot_schedule_until_mapping_is_supplied()
    {
        var draft = await Data(await human.PostAsJsonAsync("/api/missions", new {
            name = "Legacy draft", farmId, gatewayId, uavId, sensorNodeIds = new[] { sensorId },
            waypoints = new[] { new { sequenceNo = 2, localX = 0m, localY = 0m } } }));
        var id = draft.GetProperty("id").GetInt32();
        var start = DateTimeOffset.UtcNow.AddHours(1);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await human.PostAsJsonAsync($"/api/missions/{id}/schedule", new { scheduledStartAt = start, scheduledEndAt = start.AddHours(1) })).StatusCode);
        await Data(await human.PutAsJsonAsync($"/api/missions/{id}", Plan()));
        await Data(await human.PostAsJsonAsync($"/api/missions/{id}/schedule", new { scheduledStartAt = start, scheduledEndAt = start.AddHours(1) }));
    }

    [Fact]
    public async Task Start_rechecks_active_resources_and_running_overlap_under_lock()
    {
        var id = await Scheduled();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var uav = (await db.Uavs.FindAsync(uavId))!;
        uav.IsActive = false; await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await device.PostAsJsonAsync($"{Root}/{id}/start", new { })).StatusCode);
        uav.IsActive = true;
        var sensor = (await db.SensorNodes.FindAsync(sensorId))!;
        sensor.IsActive = false; await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await device.PostAsJsonAsync($"{Root}/{id}/start", new { })).StatusCode);
        sensor.IsActive = true;
        var conflicting = new Mission { Name = "Already running", FarmId = farmId, UavId = uavId, GatewayId = gatewayId,
            Status = MissionStatus.RUNNING, CreatedAt = DateTimeOffset.UtcNow, CreatedByUserId = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync() };
        db.Missions.Add(conflicting); await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await device.PostAsJsonAsync($"{Root}/{id}/start", new { })).StatusCode);
        Assert.Equal(MissionStatus.SCHEDULED, (await db.Missions.AsNoTracking().SingleAsync(x => x.Id == id)).Status);
    }

    [Fact]
    public async Task Next_filters_status_and_gateway_then_orders_schedule_and_id()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var actor = await db.Users.Where(x => x.Email == "owner@example.com").Select(x => x.Id).SingleAsync();
        var earliest = DateTimeOffset.UtcNow.AddDays(1);
        var rows = new List<Mission>();
        foreach (var (gateway, state, time) in new[] {
            (gatewayId, MissionStatus.SCHEDULED, earliest.AddHours(2)),
            (otherGatewayId, MissionStatus.SCHEDULED, earliest.AddHours(-2)),
            (gatewayId, MissionStatus.PENDING, earliest.AddHours(-1)),
            (gatewayId, MissionStatus.SCHEDULED, earliest),
            (gatewayId, MissionStatus.SCHEDULED, earliest) })
        {
            var row = new Mission { Name = "Selection", FarmId = farmId, GatewayId = gateway, UavId = uavId, Status = state,
                ScheduledStartAt = time, ScheduledEndAt = time.AddMinutes(10), CreatedByUserId = actor, CreatedAt = DateTimeOffset.UtcNow };
            db.Missions.Add(row); await db.SaveChangesAsync(); rows.Add(row);
        }
        Assert.Equal(rows[3].Id, (await Data(await device.GetAsync(Root + "/next"))).GetProperty("id").GetInt32());
        rows[3].Status = MissionStatus.CANCELLED; await db.SaveChangesAsync();
        Assert.Equal(rows[4].Id, (await Data(await device.GetAsync(Root + "/next"))).GetProperty("id").GetInt32());

        // The same scheduled plan must stop being downloadable once the gateway is returned.
        await db.RentalDeviceAssignments.Where(x => x.GatewayId == gatewayId).ExecuteUpdateAsync(set =>
            set.SetProperty(x => x.ReturnedAt, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await device.GetAsync(Root + "/next")).StatusCode);
    }

    [Fact]
    public async Task Every_device_action_rejects_missing_credentials_wrong_route_and_missing_mission()
    {
        using var anonymous = factory.CreateApiClient();
        foreach (var action in new[] { "downloaded", "start", "complete", "fail", "cancel" })
        {
            var body = new { failureReason = "TIMEOUT", reason = "Operator aborted" };
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync($"{Root}/2147483647/{action}", body)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await device.PostAsJsonAsync($"/api/device/gateways/{otherGatewayId}/missions/2147483647/{action}", body)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await device.PostAsJsonAsync($"{Root}/2147483647/{action}", body)).StatusCode);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pull_uses_one_snapshot_when_web_replaces_the_plan_between_selects(bool keepScheduled)
    {
        var id = await Scheduled();
        var old = await Data(await human.GetAsync($"/api/missions/{id}"));
        var waypointId = old.GetProperty("waypoints")[0].GetProperty("id").GetInt32();
        var interceptor = new InterleavedPlanUpdate(async () => {
            var plan = JsonSerializer.SerializeToNode(Plan())!.AsObject();
            if (keepScheduled)
            {
                plan["scheduledStartAt"] = old.GetProperty("scheduledStartAt").GetString();
                plan["scheduledEndAt"] = old.GetProperty("scheduledEndAt").GetString();
            }
            await Data(await human.PutAsJsonAsync($"/api/missions/{id}", plan));
        });
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(factory.ConnectionString).AddInterceptors(interceptor).Options;
        await using var db = new AppDbContext(options);
        var mission = await new MissionRepository(db, new RentalEntitlementService(new RentalEntitlementRepository(db)),
                new GatewaySensorRegistrationRepository(db))
            .GetNextScheduledForGatewayAsync(gatewayId, CancellationToken.None);
        Assert.True(interceptor.Updated);
        Assert.NotNull(mission);
        Assert.Equal(MissionStatus.SCHEDULED, mission.Status);
        Assert.Equal(waypointId, Assert.Single(mission.Waypoints).Id);
        Assert.Equal(waypointId, Assert.Single(mission.Targets).WaypointId);
        Assert.Equal("SENSOR-001", mission.Targets[0].SensorNode.DeviceCode);
    }
    private sealed class InterleavedPlanUpdate(Func<Task> update) : DbCommandInterceptor
    {
        public bool Updated { get; private set; }
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (!Updated && command.CommandText.Contains("FROM missions AS", StringComparison.Ordinal))
            {
                Updated = true;
                await update();
            }
            return result;
        }
    }
}
