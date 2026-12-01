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
public sealed partial class Mf03AcceptanceTests(ApiFactory factory)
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

    private async Task<(Mf03Fixture Fixture, int Job, int Plan)> Quote(decimal amount = 0, bool material = false)
    {
        var f = await Mf03Fixture.CreateAsync(factory); var job = await StartedJob(f);
        using var tech = await Login(f.TechnicianBId); using var admin = await Login(f.AdminId);
        var line = new PlanPriceLine(0, 1, false, "Repair work", material ? "COMPONENT" : "LABOR", "Repair", amount);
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

    private static readonly EvidenceImageData Image = new("image/jpeg", Convert.ToBase64String([255,216,255,217]));
    private static ServiceReportRequest Report(int revision, int plan) => new(revision, "Controller fault", "Inspected controller",
        "No new parts", "Signal tested", "Results attached", true, true, [Image], [Image], plan);
    private static string Reports(int job) => $"/api/service-jobs/{job}/reports";
    private static async Task<int> Revision(HttpClient admin, int job) => (await Data(await admin.GetAsync($"/api/service-jobs/{job}"))).GetProperty("revision").GetInt32();

    private async Task<(Mf03Fixture F, int Job, int Plan, int Report)> Submitted()
    {
        var (f, job, plan) = await Quote(); using var tech = await Login(f.TechnicianBId);
        await Data(await Execute(tech, plan, 3));
        var report = await Data(await tech.PostAsJsonAsync(Reports(job), Report(4, plan)));
        return (f, job, plan, report.GetProperty("id").GetInt32());
    }
    private static Task<HttpResponseMessage> Act(HttpClient client, int job, int report, int revision, string action) =>
        client.PostAsJsonAsync($"/api/service-jobs/{job}/{action}", new ServiceReportDecisionRequest(revision, report, "Acceptance decision"));

    [Fact]
    public async Task Current_owner_confirmation_is_required_and_closure_retry_and_reopen_preserve_history()
    {
        var (f, job, plan, report) = await Submitted(); using var admin = await Login(f.AdminId); using var owner = await Login(f.OwnerAId);
        using var outsider = await Login(f.OwnerBId); using var tech = await Login(f.TechnicianBId);
        Assert.Equal(HttpStatusCode.Conflict, (await Act(admin, job, report, 5, "approve")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(owner, job, report, 5, "approve")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(outsider, job, report, 5, "confirm-operation")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(tech, job, report, 5, "confirm-operation")).StatusCode);
        await Data(await Act(owner, job, report, 5, "confirm-operation"));
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.UserFarms.Where(x => x.FarmId == f.FarmAId && x.UserId == f.OwnerAId).ExecuteDeleteAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await Act(admin, job, report, 6, "approve")).StatusCode);
        await factory.AssignFarmAsync(f.FarmAId, "owner@example.com");
        var key = Guid.NewGuid().ToString("N");
        async Task<HttpResponseMessage> Close()
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, $"/api/service-jobs/{job}/approve");
            message.Headers.Add("Idempotency-Key", key); message.Content = JsonContent.Create(new ServiceReportDecisionRequest(6, report, "Final approval"));
            return await admin.SendAsync(message);
        }
        var replies = await Task.WhenAll(Close(), Close()); foreach (var reply in replies) Assert.Equal("CLOSED", (await Data(reply)).GetProperty("status").GetString());
        Assert.Equal(1, await db.Set<ServiceJobHistory>().CountAsync(x => x.JobId == job && x.Action == ServiceJobAction.CLOSED));
        Assert.Equal(2, await db.Notifications.CountAsync(x => x.UserId == f.TechnicianBId && x.Subject == "Service job closed" && x.Message == $"Review the decision for service job #{job}."));
        var reopened = await Data(await admin.PostAsJsonAsync($"/api/service-jobs/{job}/assignment",
            new ServiceJobAssignmentRequest("REPAIR", f.TechnicianBId, f.Arrival.AddDays(10), "Reopen fault", 7, Reopen: true)));
        Assert.Equal("ASSIGNED", reopened.GetProperty("status").GetString());
        Assert.True((await Data(await owner.GetAsync(Reports(job) + $"/{report}"))).GetProperty("approved").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await Act(admin, job, report, 8, "approve")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync($"/api/service-jobs/{job}/start", new ServiceJobStartRequest(8))).StatusCode);
    }

    [Fact]
    public async Task Owner_rework_requires_new_report_and_confirmation_and_notifies_admin()
    {
        var (f, job, plan, report) = await Submitted(); using var owner = await Login(f.OwnerAId); using var admin = await Login(f.AdminId); using var tech = await Login(f.TechnicianBId);
        var rework = await Data(await Act(owner, job, report, 5, "request-rework"));
        Assert.Equal("REWORK", rework.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Act(owner, job, report, 6, "confirm-operation")).StatusCode);
        var corrected = await Data(await tech.PostAsJsonAsync(Reports(job), Report(6, plan) with { Notes = "Corrected report" }));
        var next = corrected.GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.Conflict, (await Act(owner, job, report, 7, "confirm-operation")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Act(admin, job, next, 7, "approve")).StatusCode);
        await Data(await Act(owner, job, next, 7, "confirm-operation"));
        await Data(await Act(admin, job, next, 8, "approve"));
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(2, await db.Notifications.CountAsync(x => x.UserId == f.AdminId && x.Subject == "Owner requested service rework" && x.Message.Contains($"Report #{report}, job #{job}:")));
        Assert.False((await db.ServiceReports.AsNoTracking().SingleAsync(x => x.Id == report)).Approved);
    }

    [Fact]
    public async Task Unsettled_materials_pending_visit_and_mismatched_execution_block_confirmation()
    {
        var (f, job, plan, report) = await Submitted(); using var owner = await Login(f.OwnerAId);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var supply = new ServiceSupplyRequest { JobId = job, PlanId = plan, TechnicianId = f.TechnicianBId,
            Note = "Unsettled fixture", CreatedAt = DateTimeOffset.UtcNow };
        db.ServiceSupplyRequests.Add(supply); await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await Act(owner, job, report, 5, "confirm-operation")).StatusCode);
        supply.Status = ServiceSupplyStatus.CANCELLED; await db.SaveChangesAsync();
        var visit = new JobRescheduleRequest { ServiceJobId = job, TechnicianId = f.TechnicianBId, Reason = "Pending visit",
            EarliestAt = f.Arrival, OldScheduledAt = f.Arrival, OldScheduledEndAt = f.Arrival.AddHours(2), CreatedAt = DateTimeOffset.UtcNow };
        db.JobRescheduleRequests.Add(visit); await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await Act(owner, job, report, 5, "confirm-operation")).StatusCode);
        visit.Status = JobRescheduleStatus.REJECTED; visit.ReviewedById = f.AdminId; visit.ReviewedAt = DateTimeOffset.UtcNow; visit.ReviewNote = "Not needed";
        await db.SaveChangesAsync();
        var recorded = await db.ServiceReports.SingleAsync(x => x.Id == report);
        recorded.PlanId = null; await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await Act(owner, job, report, 5, "confirm-operation")).StatusCode);
        recorded.PlanId = plan; await db.SaveChangesAsync();
        await Data(await Act(owner, job, report, 5, "confirm-operation"));
    }

    [Fact]
    public async Task Competing_confirmation_rework_and_approval_return_cannot_overwrite_each_other()
    {
        var (f, job, plan, report) = await Submitted(); using var owner = await Login(f.OwnerAId); using var admin = await Login(f.AdminId); using var tech = await Login(f.TechnicianBId);
        var first = await Task.WhenAll(Act(owner, job, report, 5, "confirm-operation"), Act(owner, job, report, 5, "request-rework"));
        Assert.Single(first, x => x.IsSuccessStatusCode); Assert.Single(first, x => x.StatusCode == HttpStatusCode.Conflict);
        var winner = await Data(first.Single(x => x.IsSuccessStatusCode));
        if (winner.GetProperty("status").GetString() == "REWORK")
        {
            report = (await Data(await tech.PostAsJsonAsync(Reports(job), Report(6, plan)))).GetProperty("id").GetInt32();
            await Data(await Act(owner, job, report, 7, "confirm-operation"));
        }
        var revision = await Revision(admin, job);
        var second = await Task.WhenAll(Act(admin, job, report, revision, "approve"), Act(admin, job, report, revision, "return"));
        Assert.Single(second, x => x.IsSuccessStatusCode); Assert.Single(second, x => x.StatusCode == HttpStatusCode.Conflict);
    }
}

