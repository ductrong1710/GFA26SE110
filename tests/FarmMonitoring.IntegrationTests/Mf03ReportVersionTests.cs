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
public sealed class Mf03ReportVersionTests(ApiFactory factory)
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
    private static async Task Return(HttpClient admin, int job, int report) =>
        await Data(await admin.PostAsJsonAsync($"/api/service-jobs/{job}/return", new ServiceReportDecisionRequest(await Revision(admin, job), report, "Correct report evidence")));

    [Fact]
    public async Task Documentation_rework_preserves_execution_and_creates_fresh_report_without_confirmation()
    {
        var (f, job, plan) = await Quote(); using var tech = await Login(f.TechnicianBId); using var admin = await Login(f.AdminId); using var owner = await Login(f.OwnerAId);
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(Reports(job), Report(3, plan))).StatusCode);
        await Data(await Execute(tech, plan, 3));
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PostAsJsonAsync(Reports(job), Report(4, plan) with { SignedHandover = null })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PostAsJsonAsync(Reports(job), Report(4, plan) with { TestResults = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(Reports(job), Report(4, int.MaxValue))).StatusCode);
        var first = await Data(await tech.PostAsJsonAsync(Reports(job), Report(4, plan))); var firstId = first.GetProperty("id").GetInt32();
        Assert.Equal(plan, first.GetProperty("planId").GetInt32());
        await Data(await owner.PostAsJsonAsync($"/api/service-jobs/{job}/confirm-operation", new ServiceReportDecisionRequest(5, firstId, "Confirmed")));
        await Return(admin, job, firstId);
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(Reports(job), Report(7, plan) with { WorkKind = "ADDITIONAL_WORK" })).StatusCode);
        var key = Guid.NewGuid().ToString("N");
        async Task<HttpResponseMessage> Submit()
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, Reports(job)); message.Headers.Add("Idempotency-Key", key);
            message.Content = JsonContent.Create(Report(7, plan) with { Notes = "Corrected paperwork" }); return await tech.SendAsync(message);
        }
        var replies = await Task.WhenAll(Submit(), Submit());
        var second = await Data(replies[0]); Assert.Equal(second.GetProperty("id").GetInt32(), (await Data(replies[1])).GetProperty("id").GetInt32());
        Assert.Equal(2, second.GetProperty("revision").GetInt32()); Assert.Equal(plan, second.GetProperty("planId").GetInt32());
        Assert.Equal(JsonValueKind.Null, second.GetProperty("confirmedAt").ValueKind);
        var old = await Data(await owner.GetAsync(Reports(job) + $"/{firstId}"));
        Assert.NotEqual(JsonValueKind.Null, old.GetProperty("confirmedAt").ValueKind);
        Assert.Equal("Results attached", old.GetProperty("notes").GetString());
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Set<ServiceJobHistory>().CountAsync(x => x.JobId == job && x.Action == ServiceJobAction.PLAN_EXECUTED));
        Assert.Equal(2, await db.ServiceReports.CountAsync(x => x.JobId == job));
    }

    [Fact]
    public async Task Additional_work_requires_new_execution_and_old_report_plan_cannot_be_reused()
    {
        var (f, job, plan) = await Quote(); using var tech = await Login(f.TechnicianBId); using var admin = await Login(f.AdminId);
        await Data(await Execute(tech, plan, 3));
        var first = await Data(await tech.PostAsJsonAsync(Reports(job), Report(4, plan)));
        await Return(admin, job, first.GetProperty("id").GetInt32());
        var next = (await Data(await tech.PostAsJsonAsync(Plans(job), new ProposeServicePlan(6, "Extra diagnosis and repair", []))))[0].GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(Reports(job), Report(7, plan))).StatusCode);
        await Data(await admin.PostAsJsonAsync(Review(next), new ReviewServicePlan(7, true, "Additional work approved")));
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(Reports(job), Report(8, next))).StatusCode);
        await Data(await Execute(tech, next, 8));
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(Reports(job), Report(9, plan))).StatusCode);
        var latest = await Data(await tech.PostAsJsonAsync(Reports(job), Report(9, next) with { WorkKind = "ADDITIONAL_WORK", OperationPassed = false }));
        Assert.Equal(next, latest.GetProperty("planId").GetInt32()); Assert.False(latest.GetProperty("operationPassed").GetBoolean());
        Assert.Equal(JsonValueKind.Null, latest.GetProperty("replacement").ValueKind);
        using var owner = await Login(f.OwnerAId);
        await Data(await owner.PostAsJsonAsync($"/api/service-jobs/{job}/confirm-operation", new ServiceReportDecisionRequest(10, latest.GetProperty("id").GetInt32(), "Observed")));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync($"/api/service-jobs/{job}/approve", new ServiceReportDecisionRequest(11, latest.GetProperty("id").GetInt32(), "Cannot close failed checks"))).StatusCode);
    }

    [Fact]
    public async Task Rejected_new_plan_does_not_fall_back_to_old_execution()
    {
        var (f, job, plan) = await Quote(); using var tech = await Login(f.TechnicianBId); using var admin = await Login(f.AdminId);
        await Data(await Execute(tech, plan, 3));
        var next = (await Data(await tech.PostAsJsonAsync(Plans(job), new ProposeServicePlan(4, "Further work proposal", []))))[0].GetProperty("id").GetInt32();
        await Data(await admin.PostAsJsonAsync(Review(next), new ReviewServicePlan(5, false, "Revise approach")));
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(Reports(job), Report(6, plan))).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.ServiceReports.AnyAsync(x => x.JobId == job));
    }
}

