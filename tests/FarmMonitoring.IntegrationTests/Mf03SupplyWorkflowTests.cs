using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;
[Collection("PostgreSQL Auth")]
public sealed partial class Mf03SupplyWorkflowTests(ApiFactory factory)
{
    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }
    private async Task<HttpClient> Login(int id)
    {
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var email = await db.Users.Where(x => x.Id == id).Select(x => x.Email).SingleAsync();
        var client = factory.CreateApiClient();
        var login = await Data(await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString()); return client;
    }
    private async Task<int> StartedJob(Mf03Fixture f)
    {
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = new ServiceJob { RentalDeviceAssignmentId = f.AssignmentId, TechnicianId = f.TechnicianBId,
            Status = ServiceJobStatus.IN_PROGRESS, Type = ServiceJobType.REPAIR, ScheduledAt = f.Arrival.AddDays(3),
            ScheduledEndAt = f.Arrival.AddDays(3).AddHours(2), CreatedAt = DateTimeOffset.UtcNow };
        db.ServiceJobs.Add(job); await db.SaveChangesAsync(); return job.Id;
    }
    private static string Plans(int id) => $"/api/operations/service-jobs/{id}/plans";
    private static string Review(int id) => $"/api/operations/service-plans/{id}/review";

    private async Task<(int Job, int Plan)> Approved(Mf03Fixture f, int? target = null)
    {
        var job = await StartedJob(f);
        using var tech = await Login(f.TechnicianBId); using var admin = await Login(f.AdminId);
        var lines = target.HasValue ? Array.Empty<PlanPriceLine>() : new[] { new PlanPriceLine(0, 3, false, "Replace worn fittings", "COMPONENT", "Fitting", 0) };
        var proposed = await Data(await tech.PostAsJsonAsync(Plans(job), new ProposeServicePlan(1, "Replace damaged parts", lines,
            UavId: target, HandlingType: target.HasValue ? "REPLACEMENT" : "REPAIR")));
        var plan = proposed[0].GetProperty("id").GetInt32();
        await Data(await admin.PostAsJsonAsync(Review(plan), new ReviewServicePlan(2, true, "No charge approved", lines)));
        return (job, plan);
    }
    private static string Supplies(int job) => $"/api/service-jobs/{job}/supply-requests";
    private static Task<HttpResponseMessage> Act(HttpClient client, int job, int supply, string action, int revision, bool approve = true) =>
        client.PostAsJsonAsync(Supplies(job) + $"/{supply}/{action}", new SupplyDecision(revision, approve, "Supply decision"));

    [Fact]
    public async Task Request_review_receive_retry_and_return_preserve_quantities_and_history()
    {
        var f = await Mf03Fixture.CreateAsync(factory); var (job, plan) = await Approved(f);
        using var tech = await Login(f.TechnicianBId); using var other = await Login(f.TechnicianAId); using var admin = await Login(f.AdminId); using var owner = await Login(f.OwnerAId);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(Supplies(job), new SupplyRequest(3, plan, "Request"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PostAsJsonAsync(Supplies(job), new SupplyRequest(int.MaxValue, plan, "Request"))).StatusCode);
        // Unknown client quantities cannot override the approved plan.
        var requests = await Task.WhenAll(tech.PostAsJsonAsync(Supplies(job), new { expectedRevision = 3, planId = plan, note = "Need fittings", quantity = 999 }),
            tech.PostAsJsonAsync(Supplies(job), new { expectedRevision = 3, planId = plan, note = "Need fittings", quantity = 999 }));
        Assert.Single(requests, x => x.IsSuccessStatusCode); Assert.Single(requests, x => x.StatusCode == HttpStatusCode.Conflict);
        var row = (await Data(requests.Single(x => x.IsSuccessStatusCode)))[0]; var id = row.GetProperty("id").GetInt32();
        Assert.Equal(3, row.GetProperty("lines")[0].GetProperty("requested").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await Act(tech, job, id, "receive", 4)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(tech, job, id, "review", 4)).StatusCode);
        await Data(await Act(admin, job, id, "review", 4));
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(other, job, id, "receive", 5)).StatusCode);
        var key = Guid.NewGuid().ToString("N");
        async Task<HttpResponseMessage> Receive()
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, Supplies(job) + $"/{id}/receive");
            message.Headers.Add("Idempotency-Key", key); message.Content = JsonContent.Create(new SupplyDecision(5, true, "Received all fittings"));
            return await tech.SendAsync(message);
        }
        await Data(await Receive()); var received = (await Data(await Receive()))[0];
        Assert.Equal(3, received.GetProperty("lines")[0].GetProperty("received").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync($"/api/service-jobs/{job}/assignment",
            new ServiceJobAssignmentRequest("REPAIR", f.TechnicianAId, f.Arrival.AddDays(6), "Reassign", 6))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(tech, job, id, "return", 6)).StatusCode);
        var returned = (await Data(await Act(admin, job, id, "return", 6)))[0];
        Assert.Equal("RETURNED", returned.GetProperty("status").GetString());
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Set<ServiceJobHistory>().CountAsync(x => x.JobId == job && x.Action == ServiceJobAction.SUPPLY_RECEIVED));
        Assert.Equal(3, (await db.ServiceSupplyRequests.Include(x => x.Lines).SingleAsync(x => x.Id == id)).Lines.Single().Received);
    }

    [Fact]
    public async Task Competing_serial_approvals_have_one_winner_and_return_releases_reservation()
    {
        var f = await Mf03Fixture.CreateAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var target = new Uav { Code = "supply-" + Guid.NewGuid().ToString("N"), Name = "Replacement", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Uavs.Add(target); await db.SaveChangesAsync();
        var first = await Approved(f, target.Id); var second = await Approved(f, target.Id);
        using var tech = await Login(f.TechnicianBId); using var admin = await Login(f.AdminId);
        var one = (await Data(await tech.PostAsJsonAsync(Supplies(first.Job), new SupplyRequest(3, first.Plan, "Need serial"))))[0].GetProperty("id").GetInt32();
        var two = (await Data(await tech.PostAsJsonAsync(Supplies(second.Job), new SupplyRequest(3, second.Plan, "Need serial"))))[0].GetProperty("id").GetInt32();
        var replies = await Task.WhenAll(Act(admin, first.Job, one, "review", 4), Act(admin, second.Job, two, "review", 4));
        Assert.Single(replies, x => x.IsSuccessStatusCode); Assert.Single(replies, x => x.StatusCode == HttpStatusCode.Conflict);
        var winner = (await Data(replies.Single(x => x.IsSuccessStatusCode)))[0];
        Assert.Equal(target.Code, winner.GetProperty("plan").GetProperty("deviceCode").GetString());
        var winnerJob = winner.GetProperty("jobId").GetInt32(); var winnerId = winner.GetProperty("id").GetInt32();
        var loserJob = winnerJob == first.Job ? second.Job : first.Job; var loserId = winnerId == one ? two : one;
        // Physical receipt rechecks active device status, even after approval.
        await db.Uavs.Where(x => x.Id == target.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false));
        Assert.Equal(HttpStatusCode.Conflict, (await Act(tech, winnerJob, winnerId, "receive", 5)).StatusCode);
        await db.Uavs.Where(x => x.Id == target.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, true));
        await Data(await Act(tech, winnerJob, winnerId, "receive", 5));
        await Data(await Act(admin, winnerJob, winnerId, "return", 6));
        await Data(await Act(admin, loserJob, loserId, "review", 4));
        Assert.Equal(1, await db.ServiceSupplyRequests.CountAsync(x => (x.Id == one || x.Id == two) && x.Status == ServiceSupplyStatus.APPROVED));
    }

    [Fact]
    public async Task Superseded_plan_cancels_unreceived_request_and_stale_technician_request_cannot_be_approved()
    {
        var f = await Mf03Fixture.CreateAsync(factory); var (job, plan) = await Approved(f);
        using var tech = await Login(f.TechnicianBId); using var admin = await Login(f.AdminId);
        var row = (await Data(await tech.PostAsJsonAsync(Supplies(job), new SupplyRequest(3, plan, "Request materials"))))[0];
        var id = row.GetProperty("id").GetInt32();
        await Data(await tech.PostAsJsonAsync(Plans(job), new ProposeServicePlan(4, "No parts required", [], SupersedesId: plan)));
        Assert.Equal(HttpStatusCode.Conflict, (await Act(admin, job, id, "review", 5)).StatusCode);
        Assert.Equal("CANCELLED", (await Data(await admin.GetAsync(Supplies(job))))[0].GetProperty("status").GetString());
        var another = await Approved(f);
        var old = (await Data(await tech.PostAsJsonAsync(Supplies(another.Job), new SupplyRequest(3, another.Plan, "Before reassign"))))[0].GetProperty("id").GetInt32();
        await Data(await admin.PostAsJsonAsync($"/api/service-jobs/{another.Job}/assignment", new ServiceJobAssignmentRequest("REPAIR", f.TechnicianAId, f.Arrival.AddDays(6), "Reassign", 4)));
        using var next = await Login(f.TechnicianAId);
        var detail = await Data(await next.GetAsync($"/api/service-jobs/{another.Job}"));
        var invitation = detail.GetProperty("currentAssignment").GetProperty("id").GetInt32();
        await Data(await next.PostAsJsonAsync($"/api/service-jobs/{another.Job}/assignments/{invitation}/accept", new ServiceAssignmentDecisionRequest(5, "Accept")));
        await Data(await next.PostAsJsonAsync($"/api/service-jobs/{another.Job}/start", new ServiceJobStartRequest(6)));
        Assert.Equal(HttpStatusCode.Conflict, (await Act(admin, another.Job, old, "review", 7)).StatusCode);
        await Data(await Act(admin, another.Job, old, "return", 7));
    }
}

