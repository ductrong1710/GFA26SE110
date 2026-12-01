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
public sealed class Mf03ReplacementExecutionTests(ApiFactory factory)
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

    private static readonly EvidenceImageData Image = new("image/jpeg", Convert.ToBase64String([255,216,255,217]));
    private async Task<(int Job, int Plan, int Target, int Supply)> Ready(Mf03Fixture f)
    {
        var job = await StartedJob(f);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var target = new Uav { Code = "replacement-" + Guid.NewGuid().ToString("N"), Name = "New UAV", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Uavs.Add(target); await db.SaveChangesAsync();
        using var tech = await Login(f.TechnicianBId); using var admin = await Login(f.AdminId);
        var plan = (await Data(await tech.PostAsJsonAsync(Plans(job), new ProposeServicePlan(1, "Replace faulty UAV", [], UavId: target.Id, HandlingType: "REPLACEMENT"))))[0].GetProperty("id").GetInt32();
        await Data(await admin.PostAsJsonAsync(Review(plan), new ReviewServicePlan(2, true, "Replacement approved")));
        var path = $"/api/service-jobs/{job}/supply-requests";
        var supply = (await Data(await tech.PostAsJsonAsync(path, new SupplyRequest(3, plan, "Need replacement UAV"))))[0].GetProperty("id").GetInt32();
        await Data(await admin.PostAsJsonAsync(path + $"/{supply}/review", new SupplyDecision(4, true, "Released")));
        await Data(await tech.PostAsJsonAsync(path + $"/{supply}/receive", new SupplyDecision(5, true, "Received")));
        return (job, plan, target.Id, supply);
    }
    private static async Task<HttpResponseMessage> Execute(HttpClient client, int plan, string? key = null)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, $"/api/operations/service-plans/{plan}/execute");
        if (key is not null) message.Headers.Add("Idempotency-Key", key);
        message.Content = JsonContent.Create(new ExecuteServicePlan(6, [Image], [Image], [Image]));
        return await client.SendAsync(message);
    }

    [Fact]
    public async Task Execution_updates_current_equipment_once_and_final_approval_does_not_replace_again()
    {
        var f = await Mf03Fixture.CreateAsync(factory); var ready = await Ready(f);
        using var tech = await Login(f.TechnicianBId); using var admin = await Login(f.AdminId); using var owner = await Login(f.OwnerAId);
        var key = Guid.NewGuid().ToString("N");
        var replies = await Task.WhenAll(Execute(tech, ready.Plan, key), Execute(tech, ready.Plan, key));
        foreach (var reply in replies) await Data(reply);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var old = await db.RentalDeviceAssignments.AsNoTracking().SingleAsync(x => x.Id == f.AssignmentId);
        var replacement = await db.ServiceDeviceReplacements.AsNoTracking().SingleAsync(x => x.PlanId == ready.Plan);
        var next = await db.RentalDeviceAssignments.AsNoTracking().SingleAsync(x => x.Id == replacement.NewAssignmentId);
        Assert.NotNull(old.ReturnedAt); Assert.Null(next.ReturnedAt); Assert.Equal(ready.Target, next.UavId);
        Assert.Equal(old.InstallationLocation, next.InstallationLocation);
        Assert.NotNull((await db.InstallationDeviceAllocations.SingleAsync(x => x.Id == old.InstallationAllocationId)).ReleasedAt);
        Assert.False((await db.Uavs.SingleAsync(x => x.Id == old.UavId)).IsActive);
        var path = $"/api/service-jobs/{ready.Job}";
        Assert.Equal(next.Code, (await Data(await owner.GetAsync(path))).GetProperty("currentDeviceCode").GetString());
        Assert.Equal(1, await db.Set<ServiceJobHistory>().CountAsync(x => x.JobId == ready.Job && x.Action == ServiceJobAction.DEVICE_REPLACED));
        var report = await Data(await tech.PostAsJsonAsync(path + "/reports", new ServiceReportRequest(7, "Faulty controller", "Replaced UAV", "New UAV",
            "Connectivity and operation passed", "Evidence attached", true, true, [Image], [Image])));
        var reportId = report.GetProperty("id").GetInt32();
        await Data(await owner.PostAsJsonAsync(path + "/confirm-operation", new ServiceReportDecisionRequest(8, reportId, "Working correctly")));
        await Data(await admin.PostAsJsonAsync(path + "/approve", new ServiceReportDecisionRequest(9, reportId, "Close approved")));
        Assert.Equal(1, await db.ServiceDeviceReplacements.CountAsync(x => x.PlanId == ready.Plan));
        Assert.Equal(ServicePlanStatus.APPLIED, (await db.ServicePlans.AsNoTracking().SingleAsync(x => x.Id == ready.Plan)).Status);
        Assert.Equal(next.Id, (await db.RentalDeviceAssignments.AsNoTracking().SingleAsync(x => x.UavId == ready.Target && x.ReturnedAt == null)).Id);
    }

    [Fact]
    public async Task Notification_failure_rolls_back_physical_changes_and_same_key_can_retry()
    {
        var f = await Mf03Fixture.CreateAsync(factory); var ready = await Ready(f); using var tech = await Login(f.TechnicianBId);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var old = await db.RentalDeviceAssignments.AsNoTracking().SingleAsync(x => x.Id == f.AssignmentId);
        var key = Guid.NewGuid().ToString("N");
        await db.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION mf03_replacement_failure() RETURNS trigger LANGUAGE plpgsql AS
            $$ BEGIN IF NEW.subject = 'Service device replaced' THEN RAISE EXCEPTION 'replacement-test-failure'; END IF; RETURN NEW; END; $$;
            CREATE TRIGGER mf03_replacement_failure BEFORE INSERT ON notifications FOR EACH ROW EXECUTE FUNCTION mf03_replacement_failure();
            """);
        try
        {
            Assert.Equal(HttpStatusCode.InternalServerError, (await Execute(tech, ready.Plan, key)).StatusCode);
            Assert.Null((await db.RentalDeviceAssignments.AsNoTracking().SingleAsync(x => x.Id == old.Id)).ReturnedAt);
            Assert.Null((await db.InstallationDeviceAllocations.AsNoTracking().SingleAsync(x => x.Id == old.InstallationAllocationId)).ReleasedAt);
            Assert.True((await db.Uavs.AsNoTracking().SingleAsync(x => x.Id == old.UavId)).IsActive);
            Assert.False(await db.RentalDeviceAssignments.AnyAsync(x => x.UavId == ready.Target));
            Assert.False(await db.ServiceDeviceReplacements.AnyAsync(x => x.PlanId == ready.Plan));
            Assert.Equal(ServicePlanStatus.APPROVED, (await db.ServicePlans.AsNoTracking().SingleAsync(x => x.Id == ready.Plan)).Status);
            Assert.Equal(ServiceSupplyStatus.RECEIVED, (await db.ServiceSupplyRequests.AsNoTracking().SingleAsync(x => x.Id == ready.Supply)).Status);
            Assert.False(await db.Set<Mf03CommandReceipt>().AnyAsync(x => x.RequestKey == key));
        }
        finally { await db.Database.ExecuteSqlRawAsync("DROP TRIGGER mf03_replacement_failure ON notifications; DROP FUNCTION mf03_replacement_failure();"); }
        await Data(await Execute(tech, ready.Plan, key));
    }

    [Fact]
    public async Task Running_mission_blocks_replacement_and_two_jobs_cannot_replace_same_old_assignment()
    {
        var f = await Mf03Fixture.CreateAsync(factory); var one = await Ready(f); var two = await Ready(f); using var tech = await Login(f.TechnicianBId);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var old = await db.RentalDeviceAssignments.SingleAsync(x => x.Id == f.AssignmentId);
        var mission = new Mission { FarmId = f.FarmAId, UavId = old.UavId, Name = "Running safety fixture", Status = MissionStatus.RUNNING,
            CreatedByUserId = f.OwnerAId, CreatedAt = DateTimeOffset.UtcNow };
        db.Missions.Add(mission); await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await Execute(tech, one.Plan)).StatusCode);
        mission.Status = MissionStatus.COMPLETED; await db.SaveChangesAsync();
        var replies = await Task.WhenAll(Execute(tech, one.Plan), Execute(tech, two.Plan));
        Assert.Single(replies, x => x.IsSuccessStatusCode); Assert.Single(replies, x => x.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(1, await db.ServiceDeviceReplacements.CountAsync(x => x.OldAssignmentId == old.Id));
        Assert.Equal(1, await db.RentalDeviceAssignments.CountAsync(x => (x.UavId == one.Target || x.UavId == two.Target) && x.ReturnedAt == null));
    }
}

