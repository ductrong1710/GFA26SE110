using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;
[Collection("PostgreSQL Auth")]
public sealed class Mf03AssignmentWorkflowTests(ApiFactory factory)
{
    private async Task<HttpClient> Login(int id)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var email = await db.Users.Where(x => x.Id == id).Select(x => x.Email).SingleAsync();
        var client = factory.CreateApiClient();
        var login = await Data(await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        return client;
    }
    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }
    private async Task<int> Job(Mf03Fixture f)
    {
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = new ServiceJob { RentalDeviceAssignmentId = f.AssignmentId, Type = ServiceJobType.REPAIR,
            Status = ServiceJobStatus.UNASSIGNED, CreatedAt = DateTimeOffset.UtcNow };
        db.ServiceJobs.Add(row); await db.SaveChangesAsync(); return row.Id;
    }
    private static string Path(int id) => $"/api/service-jobs/{id}";
    private static int Attempt(JsonElement job) => job.GetProperty("assignments").EnumerateArray().Single(x => x.GetProperty("isCurrent").GetBoolean()).GetProperty("id").GetInt32();
    private static int Revision(JsonElement job) => job.GetProperty("revision").GetInt32();
    private static Task<HttpResponseMessage> Assign(HttpClient admin, int id, int tech, DateTimeOffset at, int revision, bool reopen = false) =>
        admin.PostAsJsonAsync(Path(id) + "/assignment", new ServiceJobAssignmentRequest("REPAIR", tech, at, "Admin assignment", revision, Reopen: reopen));
    private static Task<HttpResponseMessage> Respond(HttpClient tech, int id, int attempt, int revision, bool accept, string note = "Technician decision") =>
        tech.PostAsJsonAsync(Path(id) + $"/assignments/{attempt}/" + (accept ? "accept" : "reject"), new ServiceAssignmentDecisionRequest(revision, note));

    [Fact]
    public async Task Reject_releases_calendar_preserves_history_and_reopen_does_not_clear_blacklist()
    {
        var f = await Mf03Fixture.CreateAsync(factory); var id = await Job(f);
        using var admin = await Login(f.AdminId); using var techA = await Login(f.TechnicianAId); using var techB = await Login(f.TechnicianBId);
        using var owner = await Login(f.OwnerAId);
        var at = f.Arrival.AddDays(3);
        Assert.Equal(HttpStatusCode.Forbidden, (await Assign(owner, id, f.TechnicianAId, at, 1)).StatusCode);
        var assigned = await Data(await Assign(admin, id, f.TechnicianAId, at, 1)); var attempt = Attempt(assigned); var revision = Revision(assigned);
        Assert.Equal(HttpStatusCode.Conflict, (await techA.PostAsJsonAsync(Path(id) + "/start", new { expectedRevision = revision })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Respond(techB, id, attempt, revision, true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Respond(techA, id, attempt, revision, false, " ")).StatusCode);
        // Same keyed retry returns its acknowledgement after the technician loses job read access.
        var key = Guid.NewGuid().ToString("N");
        async Task<HttpResponseMessage> Reject()
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, Path(id) + $"/assignments/{attempt}/reject");
            message.Headers.Add("Idempotency-Key", key); message.Content = JsonContent.Create(new ServiceAssignmentDecisionRequest(revision, "Unable to travel"));
            return await techA.SendAsync(message);
        }
        await Data(await Reject()); await Data(await Reject());
        var rejected = await Data(await admin.GetAsync(Path(id)));
        Assert.Equal("UNASSIGNED", rejected.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, rejected.GetProperty("technicianId").ValueKind);
        Assert.Equal(JsonValueKind.Null, rejected.GetProperty("scheduledAt").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, (await techA.GetAsync(Path(id))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Assign(admin, id, f.TechnicianAId, at.AddDays(1), Revision(rejected))).StatusCode);
        var b = await Data(await Assign(admin, id, f.TechnicianBId, at, Revision(rejected)));
        Assert.Equal(HttpStatusCode.Conflict, (await Respond(techA, id, attempt, revision, true)).StatusCode);
        await Data(await Respond(techB, id, Attempt(b), Revision(b), true));
        var accepted = await Data(await admin.GetAsync(Path(id)));
        var started = await Data(await techB.PostAsJsonAsync(Path(id) + "/start", new { expectedRevision = Revision(accepted) }));
        Assert.Equal("IN_PROGRESS", started.GetProperty("status").GetString());
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var history = await db.Set<ServiceJobHistory>().Where(x => x.JobId == id && x.Action == ServiceJobAction.DECLINED).ToArrayAsync();
        Assert.Single(history); Assert.Equal(f.TechnicianAId, history[0].TechnicianId); Assert.Equal(at, history[0].ScheduledAt);
        Assert.Equal("Unable to travel", history[0].Note);
        Assert.Equal(2, await db.Notifications.CountAsync(x => x.UserId == f.AdminId && x.Subject == "Service invitation declined" && x.Message == $"Job #{id}: Unable to travel"));
        // Closed fixture isolates the reopen blacklist rule; acceptance/closure is tested separately.
        await db.ServiceJobs.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, ServiceJobStatus.CLOSED));
        Assert.Equal(HttpStatusCode.Conflict, (await Assign(admin, id, f.TechnicianAId, at.AddDays(10), Revision(started), true)).StatusCode);
        await Data(await Assign(admin, id, f.TechnicianBId, at.AddDays(10), Revision(started), true));
        Assert.Equal(ServiceAssignmentDecision.REJECTED, (await db.ServiceJobAssignments.SingleAsync(x => x.Id == attempt)).Decision);
    }

    [Fact]
    public async Task Concurrent_accept_reject_and_reassign_have_single_winners()
    {
        var f = await Mf03Fixture.CreateAsync(factory); using var admin = await Login(f.AdminId); using var tech = await Login(f.TechnicianAId);
        var id = await Job(f); var at = f.Arrival.AddDays(3);
        var assigned = await Data(await Assign(admin, id, f.TechnicianAId, at, 1));
        var answers = await Task.WhenAll(Respond(tech, id, Attempt(assigned), Revision(assigned), true), Respond(tech, id, Attempt(assigned), Revision(assigned), false));
        Assert.Single(answers, x => x.IsSuccessStatusCode); Assert.Single(answers, x => x.StatusCode == HttpStatusCode.Conflict);
        var second = await Job(f);
        var invite = await Data(await Assign(admin, second, f.TechnicianAId, at.AddDays(3), 1));
        var race = await Task.WhenAll(Respond(tech, second, Attempt(invite), Revision(invite), true), Assign(admin, second, f.TechnicianBId, at.AddDays(3), Revision(invite)));
        Assert.Single(race, x => x.IsSuccessStatusCode); Assert.Single(race, x => x.StatusCode == HttpStatusCode.Conflict);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.ServiceJobAssignments.CountAsync(x => x.JobId == second && x.IsCurrent));
        Assert.Equal(1, await db.Set<ServiceJobHistory>().CountAsync(x => x.JobId == id && (x.Action == ServiceJobAction.ACCEPTED || x.Action == ServiceJobAction.DECLINED)));
    }

    [Fact]
    public async Task Competing_jobs_cannot_double_book_and_revoked_role_cannot_accept_or_start()
    {
        var f = await Mf03Fixture.CreateAsync(factory); using var admin = await Login(f.AdminId); using var tech = await Login(f.TechnicianBId);
        var one = await Job(f); var two = await Job(f); var at = f.Arrival.AddDays(4);
        var replies = await Task.WhenAll(Assign(admin, one, f.TechnicianBId, at, 1), Assign(admin, two, f.TechnicianBId, at, 1));
        Assert.Single(replies, x => x.IsSuccessStatusCode); Assert.Single(replies, x => x.StatusCode == HttpStatusCode.Conflict);
        var winner = await Data(replies.Single(x => x.IsSuccessStatusCode)); var id = winner.GetProperty("id").GetInt32();
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var role = await db.UserRoles.SingleAsync(x => x.UserId == f.TechnicianBId);
        db.UserRoles.Remove(role); await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await Respond(tech, id, Attempt(winner), Revision(winner), true)).StatusCode);
        db.UserRoles.Add(new UserRole { UserId = role.UserId, RoleId = role.RoleId }); await db.SaveChangesAsync();
        await Data(await Respond(tech, id, Attempt(winner), Revision(winner), true));
        var accepted = await Data(await admin.GetAsync(Path(id)));
        await db.Users.Where(x => x.Id == f.TechnicianBId).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false));
        var denied = await tech.PostAsJsonAsync(Path(id) + "/start", new { expectedRevision = Revision(accepted) });
        Assert.True(denied.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized);
        Assert.Equal(ServiceJobStatus.ACCEPTED, (await db.ServiceJobs.AsNoTracking().SingleAsync(x => x.Id == id)).Status);
    }
}
