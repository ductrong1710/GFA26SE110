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
public sealed class Mf03ExecutionGateTests(ApiFactory factory)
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

    [Fact]
    public async Task Execution_requires_current_acceptance_review_latest_version_and_no_pending_visit()
    {
        var (f, job, plan) = await Quote(); using var tech = await Login(f.TechnicianBId); using var other = await Login(f.TechnicianAId);
        Assert.Equal(HttpStatusCode.Forbidden, (await Execute(other, plan, 3)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Execute(tech, plan, int.MaxValue)).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var invitation = await db.ServiceJobAssignments.SingleAsync(x => x.JobId == job);
        invitation.Decision = ServiceAssignmentDecision.PENDING; await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await Execute(tech, plan, 3)).StatusCode);
        invitation.Decision = ServiceAssignmentDecision.ACCEPTED; await db.SaveChangesAsync();
        var row = await db.ServicePlans.SingleAsync(x => x.Id == plan);
        var reviewed = row.ReviewedAt; row.ReviewedAt = null; await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await Execute(tech, plan, 3)).StatusCode);
        row.ReviewedAt = reviewed; await db.SaveChangesAsync();
        var visit = new JobRescheduleRequest { ServiceJobId = job, TechnicianId = f.TechnicianBId, Reason = "Need return visit",
            EarliestAt = f.Arrival, OldScheduledAt = f.Arrival, OldScheduledEndAt = f.Arrival.AddHours(2), CreatedAt = DateTimeOffset.UtcNow };
        db.JobRescheduleRequests.Add(visit); await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await Execute(tech, plan, 3)).StatusCode);
        visit.Status = JobRescheduleStatus.REJECTED; visit.ReviewedById = f.AdminId; visit.ReviewedAt = DateTimeOffset.UtcNow; visit.ReviewNote = "Continue visit";
        await db.SaveChangesAsync();
        // Corrupt/stale read-model fixture: a newer rejected version must not make the older one executable.
        db.ServicePlans.Add(new() { JobId = job, Version = 2, Status = ServicePlanStatus.REJECTED, OldAssignmentId = f.AssignmentId,
            TechnicianId = f.TechnicianBId, CreatedAt = DateTimeOffset.UtcNow, Note = "New version" });
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await Execute(tech, plan, 3)).StatusCode);
        Assert.Equal(ServicePlanStatus.APPROVED, (await db.ServicePlans.AsNoTracking().SingleAsync(x => x.Id == plan)).Status);
        Assert.False(await db.Set<ServiceJobHistory>().AnyAsync(x => x.JobId == job && x.Action == ServiceJobAction.PLAN_EXECUTED));
    }

    [Fact]
    public async Task Exact_received_materials_are_required_and_keyed_execution_consumes_once()
    {
        var (f, job, plan) = await Quote(material: true); using var tech = await Login(f.TechnicianBId); using var admin = await Login(f.AdminId);
        Assert.Equal(HttpStatusCode.Conflict, (await Execute(tech, plan, 3)).StatusCode);
        var path = $"/api/service-jobs/{job}/supply-requests";
        var supply = (await Data(await tech.PostAsJsonAsync(path, new SupplyRequest(3, plan, "Need materials"))))[0].GetProperty("id").GetInt32();
        await Data(await admin.PostAsJsonAsync(path + $"/{supply}/review", new SupplyDecision(4, true, "Approved")));
        Assert.Equal(HttpStatusCode.Conflict, (await Execute(tech, plan, 5)).StatusCode);
        await Data(await tech.PostAsJsonAsync(path + $"/{supply}/receive", new SupplyDecision(5, true, "Received")));
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var line = await db.Set<ServiceSupplyLine>().SingleAsync(x => x.RequestId == supply);
        line.Received = 0; await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await Execute(tech, plan, 6)).StatusCode);
        line.Received = 1; await db.SaveChangesAsync();
        var key = Guid.NewGuid().ToString("N");
        async Task<HttpResponseMessage> Run()
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, $"/api/operations/service-plans/{plan}/execute");
            message.Headers.Add("Idempotency-Key", key);
            message.Content = JsonContent.Create(new ExecuteServicePlan(6, [new("image/jpeg", Convert.ToBase64String([255,216,255,217]))]));
            return await tech.SendAsync(message);
        }
        var replies = await Task.WhenAll(Run(), Run()); foreach (var reply in replies) await Data(reply);
        Assert.Equal(ServiceSupplyStatus.CONSUMED, (await db.ServiceSupplyRequests.AsNoTracking().SingleAsync(x => x.Id == supply)).Status);
        Assert.Equal(1, (await db.Set<ServiceSupplyLine>().AsNoTracking().SingleAsync(x => x.Id == line.Id)).Used);
        Assert.Equal(1, await db.Set<ServiceJobHistory>().CountAsync(x => x.JobId == job && x.Action == ServiceJobAction.PLAN_EXECUTED));
        Assert.Equal(HttpStatusCode.Conflict, (await Execute(tech, plan, 7)).StatusCode);
    }

    [Fact]
    public async Task Execute_racing_plan_amendment_or_reassignment_has_one_winner()
    {
        foreach (var reassign in new[] { false, true })
        {
            var (f, job, plan) = await Quote(); using var tech = await Login(f.TechnicianBId); using var admin = await Login(f.AdminId);
            var other = reassign
                ? admin.PostAsJsonAsync($"/api/service-jobs/{job}/assignment", new ServiceJobAssignmentRequest("REPAIR", f.TechnicianAId, f.Arrival.AddDays(8), "New technician", 3))
                : tech.PostAsJsonAsync(Plans(job), new ProposeServicePlan(3, "Revised work", [], SupersedesId: plan));
            var replies = await Task.WhenAll(Execute(tech, plan, 3), other);
            Assert.Single(replies, x => x.IsSuccessStatusCode);
            Assert.Single(replies, x => x.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden);
            await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.InRange(await db.Set<ServiceJobHistory>().CountAsync(x => x.JobId == job && x.Action == ServiceJobAction.PLAN_EXECUTED), 0, 1);
        }
    }
}

