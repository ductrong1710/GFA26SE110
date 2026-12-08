using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Report 5")]
public class Report5MissionTransitionTests(ApiFactory factory)
{
    private async Task<HttpClient> Login(string email = "owner@example.com")
    {
        var client = factory.CreateApiClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        return client;
    }

    private async Task<(int farm, int sensor, int uav, int gateway)> Setup()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var farm = new Farm { Name = "Mission farm", CreatedAt = DateTimeOffset.UtcNow };
        var node = new SensorNode { DeviceCode = Guid.NewGuid().ToString("N"), Name = "Mission sensor", Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow,
            Zone = new Zone { Name = "Mission zone", Farm = farm, CreatedAt = DateTimeOffset.UtcNow } };
        var uav = new Uav { Code = Guid.NewGuid().ToString("N"), Name = "Mission UAV", Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow };
        var gateway = new Gateway { Code = Guid.NewGuid().ToString("N"), Name = "Mission gateway", GatewayType = GatewayTypes.Uav, Uav = uav, Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow };
        db.SensorNodes.Add(node); db.Gateways.Add(gateway);
        await db.SaveChangesAsync();
        await factory.AssignFarmAsync(farm.Id, "owner@example.com");
        await factory.SeedRentalAsync(farm.Id, uav.Id, gateway.Id);
        await factory.SeedSensorGatewayRegistrationAsync(farm.Id, node.Id, gateway.Id);
        return (farm.Id, node.Id, uav.Id, gateway.Id);
    }

    private static object Plan((int farm, int sensor, int uav, int gateway) data) => new
    {
        name = "Morning collection", farmId = data.farm, uavId = data.uav, gatewayId = data.gateway,
        sensorNodeIds = new[] { data.sensor }, targetAssignments = new[] { new { sensorNodeId = data.sensor, waypointSequenceNo = 1, sequenceNo = 1 } },
        waypoints = new[] { new { sequenceNo = 1, latitude = 10.1m, longitude = 106.2m, altitudeM = 10m } }
    };

    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }

    [Theory]
    [InlineData("TC-256", "PENDING", "CANCELLED", true)]
    [InlineData("TC-257", "SCHEDULED", "PENDING", true)]
    [InlineData("TC-263", "PENDING", "RUNNING", false)]
    [InlineData("TC-264", "RUNNING", "PENDING", false)]
    [InlineData("TC-266", "FAILED", "RUNNING", false)]
    public async Task Report5_transition(string tc, string from, string to, bool allowed)
    {
        Assert.StartsWith("TC-", tc);
        var setup = await Setup();
        using var op = await Login();
        var created = await Data(await op.PostAsJsonAsync("/api/missions", Plan(setup)));
        var id = created.GetProperty("id").GetInt32();
        var path = $"/api/missions/{id}";
        if (from != "PENDING")
        {
            var start = DateTimeOffset.UtcNow.AddHours(1);
            await Data(await op.PostAsJsonAsync(path + "/schedule", new { scheduledStartAt = start, scheduledEndAt = start.AddHours(1) }));
        }
        if (from is "RUNNING" or "FAILED")
            await Data(await op.PostAsJsonAsync(path + "/start", new { }));
        if (from == "FAILED")
            await Data(await op.PostAsJsonAsync(path + "/fail", new { failureReason = "Fixture simulated communication loss" }));
        var before = await Data(await op.GetAsync(path));
        Assert.Equal(from, before.GetProperty("status").GetString());
        var prior = (await op.GetFromJsonAsync<JsonElement>(path + "/logs?pageSize=100")).GetProperty("data").GetArrayLength();
        var response = to == "CANCELLED"
            ? await op.PostAsJsonAsync(path + "/cancel", new { note = "Report 5 cancellation" })
            : await op.PatchAsJsonAsync(path + "/status", new { status = to, note = "Report 5 state transition" });
        if (allowed) response.EnsureSuccessStatusCode();
        else Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Conflict, HttpStatusCode.UnprocessableEntity, HttpStatusCode.Forbidden });
        var after = await Data(await op.GetAsync(path));
        Assert.Equal(allowed ? to : from, after.GetProperty("status").GetString());
        var later = (await op.GetFromJsonAsync<JsonElement>(path + "/logs?pageSize=100")).GetProperty("data").GetArrayLength();
        if (allowed) Assert.True(later > prior); else Assert.Equal(prior, later);
        if (allowed && to == "PENDING")
            Assert.Equal(JsonValueKind.Null, after.GetProperty("scheduledEndAt").ValueKind);
    }
}
