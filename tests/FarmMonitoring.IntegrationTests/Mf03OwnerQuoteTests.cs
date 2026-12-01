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
public sealed class Mf03OwnerQuoteTests(ApiFactory factory)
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
        db.ServiceJobs.Add(job); await db.SaveChangesAsync();
        db.ServiceJobAssignments.Add(new() { JobId = job.Id, Sequence = 1, TechnicianId = f.TechnicianBId, IsCurrent = true,
            Decision = ServiceAssignmentDecision.ACCEPTED, AssignedById = f.AdminId, AssignedAt = job.CreatedAt, DecidedAt = job.CreatedAt,
            ScheduledAt = job.ScheduledAt!.Value, ScheduledEndAt = job.ScheduledEndAt!.Value, Note = "Accepted fixture" });
        await db.SaveChangesAsync(); return job.Id;
    }
    private static string Plans(int id) => $"/api/operations/service-jobs/{id}/plans";
    private static string Review(int id) => $"/api/operations/service-plans/{id}/review";

    private async Task<(Mf03Fixture Fixture, int Job, int Plan)> Quote(decimal amount = 100)
    {
        var f = await Mf03Fixture.CreateAsync(factory); var job = await StartedJob(f);
        using var tech = await Login(f.TechnicianBId); using var admin = await Login(f.AdminId);
        var line = new PlanPriceLine(0, 1, false, "Repair work", "LABOR", "Repair", amount);
        var proposed = await Data(await tech.PostAsJsonAsync(Plans(job), new ProposeServicePlan(1, "Repair controller", [line])));
        var plan = proposed[0].GetProperty("id").GetInt32();
        await Data(await admin.PostAsJsonAsync(Review(plan), new ReviewServicePlan(2, true, "Contract checked; price confirmed", [line])));
        return (f, job, plan);
    }
    private static string Decision(int plan) => $"/api/operations/service-plans/{plan}/owner-decision";
    private static Task<HttpResponseMessage> Execute(HttpClient tech, int plan, int revision) =>
        tech.PostAsJsonAsync($"/api/operations/service-plans/{plan}/execute", new ExecuteServicePlan(revision,
            [new EvidenceImageData("image/jpeg", Convert.ToBase64String([255, 216, 255, 217]))]));
    private static async Task<HttpResponseMessage> Decide(HttpClient owner, int plan, OwnerPlanDecision decision, string key)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, Decision(plan));
        message.Headers.Add("Idempotency-Key", key); message.Content = JsonContent.Create(decision);
        return await owner.SendAsync(message);
    }

    [Fact]
    public async Task Paid_quote_requires_owner_consent_and_retry_does_not_duplicate_decisions()
    {
        var (f, job, plan) = await Quote();
        using var owner = await Login(f.OwnerAId); using var outsider = await Login(f.OwnerBId);
        using var tech = await Login(f.TechnicianBId); using var admin = await Login(f.AdminId);
        Assert.Equal(HttpStatusCode.Conflict, (await Execute(tech, plan, 3)).StatusCode);
        var request = new OwnerPlanDecision(3, true, "Agree to 100 VND");
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync(Plans(job))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PostAsJsonAsync(Decision(plan), request)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(Decision(plan), request)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.PostAsJsonAsync(Decision(plan), request)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync(Decision(plan), request with { ExpectedRevision = int.MaxValue })).StatusCode);
        var key = Guid.NewGuid().ToString("N");
        var replies = await Task.WhenAll(Decide(owner, plan, request, key), Decide(owner, plan, request, key));
        foreach (var reply in replies) Assert.Equal("APPROVED", (await Data(reply))[0].GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Decide(owner, plan, request with { Approve = false }, key)).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.ServicePlanDecisions.CountAsync(x => x.PlanId == plan && x.Action == "OWNER_APPROVED"));
        Assert.Equal(1, await db.Set<ServiceJobHistory>().CountAsync(x => x.JobId == job && x.Action == ServiceJobAction.OWNER_QUOTE_APPROVED));
        Assert.Equal(2, await db.Notifications.CountAsync(x => x.UserId == f.TechnicianBId && x.Subject == "Owner quote decision" && x.Message == $"Plan #{plan}: APPROVED"));
        // Membership loss denies both replay and using this consent for execution.
        await db.UserFarms.Where(x => x.UserId == f.OwnerAId && x.FarmId == f.FarmAId).ExecuteDeleteAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await Decide(owner, plan, request, key)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Execute(tech, plan, 4)).StatusCode);
        await factory.AssignFarmAsync(f.FarmAId, "owner@example.com");
        await Data(await Execute(tech, plan, 4));
    }

    [Fact]
    public async Task Rejection_blocks_execution_and_zero_cost_requires_no_owner_consent()
    {
        var (f, job, plan) = await Quote(); using var owner = await Login(f.OwnerAId); using var tech = await Login(f.TechnicianBId);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync(Decision(plan), new OwnerPlanDecision(3, false, " "))).StatusCode);
        var rejected = await Data(await owner.PostAsJsonAsync(Decision(plan), new OwnerPlanDecision(3, false, "Too expensive")));
        Assert.Equal("REJECTED", rejected[0].GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, rejected[0].GetProperty("ownerApprovedAt").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await Execute(tech, plan, 4)).StatusCode);
        var free = await Quote(0); using var freeOwner = await Login(free.Fixture.OwnerAId); using var freeTech = await Login(free.Fixture.TechnicianBId);
        Assert.Equal(HttpStatusCode.Conflict, (await freeOwner.PostAsJsonAsync(Decision(free.Plan), new OwnerPlanDecision(3, true, "Unnecessary consent"))).StatusCode);
        var executed = await Data(await Execute(freeTech, free.Plan, 3));
        Assert.Equal("EXECUTED", executed[0].GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, executed[0].GetProperty("ownerApprovedAt").ValueKind);
    }

    [Fact]
    public async Task Competing_decisions_and_new_quote_versions_cannot_reuse_old_consent()
    {
        var (f, job, plan) = await Quote(); using var owner = await Login(f.OwnerAId); using var tech = await Login(f.TechnicianBId); using var admin = await Login(f.AdminId);
        var replies = await Task.WhenAll(owner.PostAsJsonAsync(Decision(plan), new OwnerPlanDecision(3, true, "Agree")),
            owner.PostAsJsonAsync(Decision(plan), new OwnerPlanDecision(3, false, "Decline")));
        Assert.Single(replies, x => x.IsSuccessStatusCode); Assert.Single(replies, x => x.StatusCode == HttpStatusCode.Conflict);
        var winner = (await Data(replies.Single(x => x.IsSuccessStatusCode)))[0];
        var oldStatus = winner.GetProperty("status").GetString();
        var newLine = new PlanPriceLine(0, 1, false, "Additional labor", "LABOR", "Labor", 200);
        var proposed = await Data(await tech.PostAsJsonAsync(Plans(job), new ProposeServicePlan(4, "New work scope", [newLine],
            SupersedesId: oldStatus == "APPROVED" ? plan : null)));
        var next = proposed[0].GetProperty("id").GetInt32();
        await Data(await admin.PostAsJsonAsync(Review(next), new ReviewServicePlan(5, true, "Updated quote", [newLine])));
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(Decision(plan), new OwnerPlanDecision(6, true, "Old version"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Execute(tech, next, 6)).StatusCode);
        await Data(await owner.PostAsJsonAsync(Decision(next), new OwnerPlanDecision(6, true, "Agree to new version")));
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var latest = await db.ServicePlans.AsNoTracking().SingleAsync(x => x.Id == next);
        Assert.Equal(2, latest.Version); Assert.Equal(200, latest.TotalVnd); Assert.Equal(f.OwnerAId, latest.OwnerApprovedById);
        Assert.Equal(1, await db.ServicePlanDecisions.CountAsync(x => x.PlanId == plan && (x.Action == "OWNER_APPROVED" || x.Action == "OWNER_REJECTED")));
    }
}

