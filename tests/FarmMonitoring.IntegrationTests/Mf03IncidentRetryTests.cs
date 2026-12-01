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
public sealed class Mf03IncidentRetryTests(ApiFactory factory)
{
    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }
    private async Task<HttpClient> Login(string email)
    {
        var client = factory.CreateApiClient();
        var data = await Data(await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", data.GetProperty("accessToken").GetString());
        return client;
    }
    private static async Task<HttpResponseMessage> Post(HttpClient client, object payload, string key, string path = "/api/device-incidents")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(payload) };
        request.Headers.Add("Idempotency-Key", key);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task Parallel_unknown_device_retry_creates_once_and_replay_includes_job_progress()
    {
        var f = await Mf03Fixture.CreateAsync(factory); using var owner = await Login("owner@example.com"); using var admin = await Login("admin@example.com");
        var key = Guid.NewGuid().ToString("N"); var payload = new { farmId = f.FarmAId, description = "No readings, device unknown" };
        var responses = await Task.WhenAll(Post(owner, payload, key), Post(owner, payload, key, "/API/DEVICE-INCIDENTS/"));
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var incident = await Data(responses[0]); var id = incident.GetProperty("id").GetInt32();
        Assert.Equal(id, (await Data(responses[1])).GetProperty("id").GetInt32());
        Assert.All(responses, r => Assert.EndsWith($"/api/device-incidents/{id}", r.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase));
        Assert.Equal(JsonValueKind.Null, incident.GetProperty("rentalDeviceAssignmentId").ValueKind);
        var createJob = new { type = "REPAIR", note = "Identify device before dispatch", rentalDeviceAssignmentId = (int?)null };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(admin, createJob, Guid.NewGuid().ToString("N"), $"/api/device-incidents/{id}/jobs")).StatusCode);
        var jobKey = Guid.NewGuid().ToString("N"); var jobPayload = createJob with { rentalDeviceAssignmentId = (int?)f.AssignmentId };
        var jobResponse = await Post(admin, jobPayload, jobKey, $"/api/device-incidents/{id}/jobs");
        var job = await Data(jobResponse); var jobId = job.GetProperty("id").GetInt32();
        Assert.Equal("UNASSIGNED", job.GetProperty("status").GetString());
        var jobReplay = await Post(admin, jobPayload, jobKey, $"/api/device-incidents/{id}/jobs");
        Assert.Equal(jobId, (await Data(jobReplay)).GetProperty("id").GetInt32());
        Assert.Equal(jobResponse.Headers.Location, jobReplay.Headers.Location);
        var replay = await Data(await Post(owner, payload, key));
        Assert.Equal(jobId, replay.GetProperty("serviceJobId").GetInt32()); Assert.Equal("UNASSIGNED", replay.GetProperty("serviceJobStatus").GetString());
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.DeviceIncidents.CountAsync(x => x.FarmId == f.FarmAId));
        Assert.Equal(1, await db.ServiceJobs.CountAsync(x => x.IncidentId == id));
        Assert.Equal(1, await db.Set<Mf03CommandReceipt>().CountAsync(x => x.RequestKey == key));
        var admins = await db.Users.CountAsync(x => x.IsActive && x.UserRoles.Any(r => r.Role.Name == "FarmAdministrator"));
        Assert.Equal(admins * 2, await db.Notifications.CountAsync(x => x.Subject == "Device data issue reported" && x.Message.Contains($"Incident #{id} for farm")));
    }

    [Fact]
    public async Task Changed_payload_conflicts_and_failed_validation_does_not_reserve_key()
    {
        var f = await Mf03Fixture.CreateAsync(factory); using var owner = await Login("owner@example.com"); var key = Guid.NewGuid().ToString("N");
        var payload = new { rentalDeviceAssignmentId = f.AssignmentId, description = "Motor fault" };
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, payload with { description = " " }, key)).StatusCode);
        var first = await Data(await Post(owner, payload, key));
        Assert.Equal(HttpStatusCode.Conflict, (await Post(owner, payload with { description = "Different fault" }, key)).StatusCode);
        var again = await Data(await Post(owner, payload, key)); Assert.Equal(first.GetProperty("id").GetInt32(), again.GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Replay_rechecks_membership_and_current_role()
    {
        var f = await Mf03Fixture.CreateAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var email = await db.Users.Where(x => x.Id == f.OwnerBId).Select(x => x.Email).SingleAsync();
        using var owner = await Login(email); var key = Guid.NewGuid().ToString("N");
        var payload = new { farmId = f.FarmBId, description = "Unknown device fault" };
        await Data(await Post(owner, payload, key));
        await db.UserFarms.Where(x => x.UserId == f.OwnerBId && x.FarmId == f.FarmBId).ExecuteDeleteAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(owner, payload, key)).StatusCode);
        await factory.AssignFarmAsync(f.FarmBId, email);
        await db.UserRoles.Where(x => x.UserId == f.OwnerBId).ExecuteDeleteAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(owner, payload, key)).StatusCode);
        Assert.Equal(1, await db.DeviceIncidents.CountAsync(x => x.FarmId == f.FarmBId));
    }

    [Fact]
    public async Task Cross_farm_invalid_evidence_and_returned_equipment_are_rejected()
    {
        var f = await Mf03Fixture.CreateAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        using var owner = await Login("owner@example.com");
        using var other = await Login(await db.Users.Where(x => x.Id == f.OwnerBId).Select(x => x.Email).SingleAsync());
        var payload = new { rentalDeviceAssignmentId = f.AssignmentId, description = "Device failure" };
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(other, payload, Guid.NewGuid().ToString("N"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(other, new { farmId = f.FarmAId, description = "Unknown device" }, Guid.NewGuid().ToString("N"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(owner, new { payload.rentalDeviceAssignmentId, payload.description, farmId = f.FarmBId }, Guid.NewGuid().ToString("N"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, new { payload.rentalDeviceAssignmentId, payload.description, images = new[] { new { contentType = "image/png", dataBase64 = "invalid" } } }, Guid.NewGuid().ToString("N"))).StatusCode);
        await db.RentalDeviceAssignments.Where(x => x.Id == f.AssignmentId).ExecuteUpdateAsync(x => x.SetProperty(a => a.ReturnedAt, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(owner, payload, Guid.NewGuid().ToString("N"))).StatusCode);
        await db.Farms.Where(x => x.Id == f.FarmAId).ExecuteUpdateAsync(x => x.SetProperty(a => a.IsActive, false));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(owner, new { farmId = f.FarmAId, description = "Unknown device" }, Guid.NewGuid().ToString("N"))).StatusCode);
        Assert.False(await db.DeviceIncidents.AnyAsync(x => x.FarmId == f.FarmAId));
    }

    [Fact]
    public async Task Notification_failure_rolls_back_incident_and_receipt_then_retry_succeeds()
    {
        var f = await Mf03Fixture.CreateAsync(factory); using var owner = await Login("owner@example.com");
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var key = Guid.NewGuid().ToString("N"); var payload = new { farmId = f.FarmAId, description = "Transactional incident" };
        await db.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION test_mf03_incident_notification_failure() RETURNS trigger LANGUAGE plpgsql AS
            $$ BEGIN IF NEW.subject = 'Device data issue reported' THEN RAISE EXCEPTION 'injected-mf03-test-failure'; END IF; RETURN NEW; END; $$;
            CREATE TRIGGER test_mf03_incident_notification_failure BEFORE INSERT ON notifications
            FOR EACH ROW EXECUTE FUNCTION test_mf03_incident_notification_failure();
            """);
        try
        {
            var response = await Post(owner, payload, key); Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.DoesNotContain("injected-mf03-test-failure", await response.Content.ReadAsStringAsync());
            Assert.False(await db.DeviceIncidents.AnyAsync(x => x.FarmId == f.FarmAId));
            Assert.False(await db.Set<Mf03CommandReceipt>().AnyAsync(x => x.RequestKey == key));
        }
        finally { await db.Database.ExecuteSqlRawAsync("DROP TRIGGER test_mf03_incident_notification_failure ON notifications; DROP FUNCTION test_mf03_incident_notification_failure();"); }
        await Data(await Post(owner, payload, key)); Assert.Equal(1, await db.DeviceIncidents.CountAsync(x => x.FarmId == f.FarmAId));
    }

    [Fact]
    public async Task Browser_preflight_allows_idempotency_header_without_redirect()
    {
        using var client = factory.CreateApiClient(); using var request = new HttpRequestMessage(HttpMethod.Options, "/api/device-incidents");
        request.Headers.Add("Origin", "http://localhost:5173"); request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "authorization,content-type,idempotency-key");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode); Assert.Null(response.Headers.Location);
        Assert.Contains("http://localhost:5173", response.Headers.GetValues("Access-Control-Allow-Origin"));
        Assert.Contains("idempotency-key", string.Join(',', response.Headers.GetValues("Access-Control-Allow-Headers")).ToLowerInvariant());
    }

    [Fact]
    public async Task Multiple_idempotency_headers_are_invalid()
    {
        var f = await Mf03Fixture.CreateAsync(factory); using var owner = await Login("owner@example.com");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/device-incidents") {
            Content = JsonContent.Create(new { farmId = f.FarmAId, description = "Invalid request keys" }) };
        request.Headers.Add("Idempotency-Key", new[] { Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N") });
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.SendAsync(request)).StatusCode);
    }
}
