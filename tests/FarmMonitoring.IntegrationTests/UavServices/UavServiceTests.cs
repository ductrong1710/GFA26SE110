using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public partial class UavServiceTests(ApiFactory factory)
{
    private async Task<HttpClient> Login(string email)
    {
        var client = factory.CreateApiClient();
        var data = await Data(await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", data.GetProperty("accessToken").GetString());
        return client;
    }

    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }
    private static int Id(JsonElement row) => row.GetProperty("id").GetInt32();
    private static int Revision(JsonElement row) => row.GetProperty("revision").GetInt32();
    private static int Version(JsonElement row) => row.GetProperty("currentQuote").GetProperty("version").GetInt32();
    private static string Route(JsonElement row, string suffix = "") => $"/api/uav-services/{Id(row)}{suffix}";
    private sealed record Setup(int Farm, int Zone, int Sensor, int Uav, int Gateway, int Operator, int Contract, DateTimeOffset Start, DateTimeOffset End);

    private async Task<Setup> Seed()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var instant = DateTimeOffset.UtcNow;
        // Keep sub-microsecond ticks to exercise PostgreSQL boundary normalization.
        var now = new DateTimeOffset(instant.UtcTicks - instant.UtcTicks % 10 + 7,TimeSpan.Zero);
        var farm = new Farm { Name = "MF02 integration farm", CreatedAt = now };
        var zone = new Zone { Farm = farm, Name = "Service zone", CreatedAt = now };
        var node = new SensorNode { Zone = zone, DeviceCode = Guid.NewGuid().ToString("N"), Name = "Service sensor", Status = "ONLINE", CreatedAt = now };
        var uav = new Uav { Code = Guid.NewGuid().ToString("N"), Name = "Service UAV", Status = "ONLINE", CreatedAt = now };
        var gateway = new Gateway { Uav = uav, Code = Guid.NewGuid().ToString("N"), Name = "Service gateway", GatewayType = GatewayTypes.Uav, Status = "ONLINE", CreatedAt = now };
        db.Add(node); db.Add(gateway); await db.SaveChangesAsync();
        await factory.AssignFarmAsync(farm.Id, "owner@example.com");
        await factory.SeedRentalAsync(farm.Id, uav.Id, gateway.Id);
        await factory.SeedSensorGatewayRegistrationAsync(farm.Id, node.Id, gateway.Id);
        return new(farm.Id, zone.Id, node.Id, uav.Id, gateway.Id,
            await db.Users.Where(x => x.Email == "engineer@example.com").Select(x => x.Id).SingleAsync(),
            await db.RentalContracts.Where(x => x.FarmId == farm.Id).Select(x => x.Id).SingleAsync(),
            now.AddHours(2), now.AddHours(3));
    }
    private static Task<JsonElement> Create(HttpClient owner, Setup setup, string type = "VIDEO") =>
        Post(owner, "/api/uav-services", new { farmId = setup.Farm, zoneId = setup.Zone, type, desiredStartAt = setup.Start, desiredEndAt = setup.End, notes = "Integration demo" });
    private static async Task<JsonElement> Post(HttpClient client, string route, object body) => await Data(await client.PostAsJsonAsync(route, body));

    private static object Quote(JsonElement row, Setup setup, long flight = 100_000, int? coveredContract = null) => new
    {
        expectedRevision = Revision(row), scope = "Capture requested zone", flightMinutes = 30, operatorId = setup.Operator,
        coveredContractId = coveredContract, coverageReason = coveredContract == null ? null : "Periodic flight explicitly included in the active agreement",
        lines = new[] { new { kind = "FLIGHT", description = "Flight time", amountVnd = flight }, new { kind = "TRAVEL", description = "Travel", amountVnd = flight == 0 ? 0L : 50_000L } }
    };
    private static object Schedule(JsonElement row, Setup setup, int? missionId = null) => new
    {
        expectedRevision = Revision(row), quoteVersion = Version(row), uavId = setup.Uav,
        gatewayId = setup.Gateway, missionId, startAt = setup.Start, endAt = setup.End
    };
    private static object Payment(JsonElement row, long? amount = null) => new
    {
        expectedRevision = Revision(row), quoteVersion = Version(row), amountVnd = amount ?? row.GetProperty("currentQuote").GetProperty("totalVnd").GetInt64(),
        paidAt = DateTimeOffset.UtcNow, reference = "BANK-" + Guid.NewGuid().ToString("N")
    };
    private static async Task<JsonElement> Accepted(HttpClient admin, HttpClient owner, Setup setup, string type = "VIDEO", bool covered = false)
    {
        var row = await Create(owner, setup, type);
        row = await Post(admin, Route(row, "/quotes"), Quote(row, setup, covered ? 0 : 100_000, covered ? setup.Contract : null));
        return await Post(owner, Route(row, "/accept-quote"), new { expectedRevision = Revision(row), quoteVersion = Version(row) });
    }
    private static void OneWinner(HttpResponseMessage[] results)
    {
        Assert.Single(results, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, x => x.StatusCode == HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Video_only_service_requires_correct_payment_and_retries_create_one_receipt_and_schedule()
    {
        using var admin = await Login("admin@example.com");
        using var owner = await Login("owner@example.com");
        using var op = await Login("engineer@example.com");
        var setup = await Seed();
        var row = await Accepted(admin, owner, setup);
        Assert.Equal(150_000, row.GetProperty("currentQuote").GetProperty("totalVnd").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(Route(row, "/schedule"), Schedule(row, setup))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(Route(row, "/payments/confirm"), Payment(row, 1))).StatusCode);
        var payment = Payment(row);
        OneWinner(await Task.WhenAll(admin.PostAsJsonAsync(Route(row, "/payments/confirm"), payment), admin.PostAsJsonAsync(Route(row, "/payments/confirm"), payment)));
        row = await Data(await admin.GetAsync(Route(row)));
        Assert.True(row.GetProperty("currentQuote").GetProperty("paid").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(Route(row, "/quotes"), Quote(row, setup))).StatusCode);
        var schedule = Schedule(row, setup);
        OneWinner(await Task.WhenAll(admin.PostAsJsonAsync(Route(row, "/schedule"), schedule), admin.PostAsJsonAsync(Route(row, "/schedule"), schedule)));
        row = await Data(await owner.GetAsync(Route(row)));
        Assert.Contains((await Data(await owner.GetAsync("/api/uav-services"))).EnumerateArray(), x => Id(x) == Id(row));
        Assert.Equal("SCHEDULED", row.GetProperty("flightStatus").GetString());
        Assert.Equal("PENDING", row.GetProperty("uploadStatus").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("missionId").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(Route(row, "/flight"), new { expectedRevision = Revision(row), status = "RUNNING", note = "Owner cannot act as operator" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await op.PostAsJsonAsync(Route(row, "/flight"), new { expectedRevision = Revision(row), status = "RUNNING", note = "Too early" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(Route(row, "/acceptance"), new { expectedRevision = Revision(row), decision = "ACCEPTED" })).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var requestId = Id(row);
        Assert.Equal(1, await db.Set<UavServiceQuote>().CountAsync(x => x.RequestId == requestId && x.Payment != null));
        Assert.Equal(1, await db.Set<UavServiceHistory>().CountAsync(x => x.RequestId == requestId && x.Action == "SCHEDULED"));
        Assert.False(await db.Missions.AnyAsync(x => x.FarmId == setup.Farm));
    }

    [Fact]
    public async Task Changed_quote_requires_acceptance_of_current_version_and_preserves_old_snapshot()
    {
        using var admin = await Login("admin@example.com");
        using var owner = await Login("owner@example.com");
        var setup = await Seed();
        var row = await Accepted(admin, owner, setup);
        var previousRevision = Revision(row);
        row = await Post(admin, Route(row, "/quotes"), Quote(row, setup, 200_000));
        Assert.Equal(2, Version(row));
        Assert.Equal(JsonValueKind.Null, row.GetProperty("currentQuote").GetProperty("acceptedAt").ValueKind);
        foreach (var body in new[] { new { expectedRevision = previousRevision, quoteVersion = 2 }, new { expectedRevision = Revision(row), quoteVersion = 1 } })
            Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(Route(row, "/accept-quote"), body)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(Route(row, "/payments/confirm"), Payment(row))).StatusCode);
        row = await Post(owner, Route(row, "/accept-quote"), new { expectedRevision = Revision(row), quoteVersion = 2 });
        Assert.Equal(2, row.GetProperty("quotes").GetArrayLength());
        Assert.Equal(150_000, row.GetProperty("quotes")[0].GetProperty("totalVnd").GetInt64());
        Assert.Equal(250_000, row.GetProperty("currentQuote").GetProperty("totalVnd").GetInt64());
    }

    [Fact]
    public async Task Service_access_is_requester_and_assigned_operator_scoped_without_general_farm_access()
    {
        using var admin = await Login("admin@example.com");
        using var owner = await Login("owner@example.com");
        using var op = await Login("engineer@example.com");
        var setup = await Seed();
        var row = await Create(owner, setup);
        Assert.Equal(HttpStatusCode.Forbidden, (await op.GetAsync(Route(row))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(Route(row, "/quotes"), Quote(row, setup))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/api/uav-services/operators")).StatusCode);
        var other = "service-owner-" + Guid.NewGuid().ToString("N") + "@example.com";
        await factory.CreateFixtureUserAsync(admin, new { email = other, fullName = "Co-owner", password = "Test-password-123!", roles = new[] { "FarmOwner" } });
        using var outsider = await Login(other);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PostAsJsonAsync("/api/uav-services", new { farmId = setup.Farm, type = "VIDEO", desiredStartAt = setup.Start, desiredEndAt = setup.End })).StatusCode);
        await factory.AssignFarmAsync(setup.Farm, other);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync(Route(row))).StatusCode);
        row = await Post(admin, Route(row, "/quotes"), Quote(row, setup));
        Assert.Equal(HttpStatusCode.OK, (await op.GetAsync(Route(row))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await op.GetAsync($"/api/farms/{setup.Farm}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await op.PostAsJsonAsync(Route(row, "/payments/confirm"), Payment(row))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PostAsJsonAsync(Route(row, "/accept-quote"), new { expectedRevision = Revision(row), quoteVersion = Version(row) })).StatusCode);
        var ownerId = Id(await Data(await owner.GetAsync("/api/auth/me")));
        (await admin.DeleteAsync($"/api/farms/{setup.Farm}/members/{ownerId}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(Route(row))).StatusCode);
    }

    [Fact]
    public async Task Concurrent_services_cannot_reserve_the_same_devices_for_overlapping_windows()
    {
        using var admin = await Login("admin@example.com");
        using var owner = await Login("owner@example.com");
        var setup = await Seed();
        var first = await Accepted(admin, owner, setup);
        var second = await Accepted(admin, owner, setup);
        first = await Post(admin, Route(first, "/payments/confirm"), Payment(first));
        second = await Post(admin, Route(second, "/payments/confirm"), Payment(second));
        OneWinner(await Task.WhenAll(admin.PostAsJsonAsync(Route(first, "/schedule"), Schedule(first, setup)), admin.PostAsJsonAsync(Route(second, "/schedule"), Schedule(second, setup))));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Set<UavServiceRequest>().CountAsync(x => x.FarmId == setup.Farm && x.StartAt != null));
    }

    [Fact]
    public async Task Contract_included_service_schedules_without_creating_a_payment()
    {
        using var admin = await Login("admin@example.com");
        using var owner = await Login("owner@example.com");
        var setup = await Seed();
        var row = await Accepted(admin, owner, setup, covered: true);
        Assert.Equal(0, row.GetProperty("currentQuote").GetProperty("totalVnd").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(Route(row, "/payments/confirm"), Payment(row))).StatusCode);
        row = await Post(admin, Route(row, "/schedule"), Schedule(row, setup));
        Assert.Equal("SCHEDULED", row.GetProperty("status").GetString());
        Assert.False(row.GetProperty("currentQuote").GetProperty("paid").GetBoolean());
    }

    [Theory]
    [InlineData("SENSOR")]
    [InlineData("BOTH")]
    public async Task Sensor_services_link_real_same_zone_missions_and_protect_the_scheduled_plan(string type)
    {
        using var admin = await Login("admin@example.com");
        using var owner = await Login("owner@example.com");
        var setup = await Seed();
        var row = await Accepted(admin, owner, setup, type, covered: true);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(Route(row, "/schedule"), Schedule(row, setup))).StatusCode);
        var mission = await Post(owner, "/api/missions", new { name = "Service sensor mission", farmId = setup.Farm, zoneId = setup.Zone, uavId = setup.Uav, gatewayId = setup.Gateway,
            targetAssignments = new[] { new { sensorNodeId = setup.Sensor, waypointSequenceNo = 1, sequenceNo = 1 } },
            waypoints = new[] { new { sequenceNo = 1, latitude = 10.1m, longitude = 106.2m, altitudeM = 10m } } });
        row = await Post(admin, Route(row, "/schedule"), Schedule(row, setup, Id(mission)));
        Assert.Equal(JsonValueKind.Null,row.GetProperty("dataTransfer").GetProperty("collectedRecords").ValueKind);
        Assert.Equal(0,row.GetProperty("dataTransfer").GetProperty("syncedRecords").GetInt64());
        Assert.Contains((await Data(await admin.GetAsync("/api/uav-services"))).EnumerateArray(), x => Id(x) == Id(row));
        Assert.Equal(Id(mission), row.GetProperty("missionId").GetInt32());
        Assert.Equal("SCHEDULED", (await Data(await owner.GetAsync($"/api/missions/{Id(mission)}"))).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync($"/api/missions/{Id(mission)}/schedule", new { scheduledStartAt = setup.Start.AddMinutes(5), scheduledEndAt = setup.End.AddMinutes(5) })).StatusCode);
    }
}
