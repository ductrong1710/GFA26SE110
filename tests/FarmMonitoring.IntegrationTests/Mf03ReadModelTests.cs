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
public sealed class Mf03ReadModelTests(ApiFactory factory)
{
    private async Task<HttpClient> Login(int id)
    {
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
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
    private static string[] Actions(JsonElement job) => job.GetProperty("assignmentActions").EnumerateArray().Select(x => x.GetString()!).ToArray();
    [Fact]
    public async Task Read_models_preserve_schedule_snapshots_and_scope_paginated_history()
    {
        var f = await Mf03Fixture.CreateAsync(factory);
        using var admin = await Login(f.AdminId); using var owner = await Login(f.OwnerAId); using var outsider = await Login(f.OwnerBId);
        using var a = await Login(f.TechnicianAId); using var b = await Login(f.TechnicianBId);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = new ServiceJob { RentalDeviceAssignmentId = f.AssignmentId, Type = ServiceJobType.REPAIR, Status = ServiceJobStatus.UNASSIGNED, CreatedAt = DateTimeOffset.UtcNow };
        db.ServiceJobs.Add(row); await db.SaveChangesAsync(); var path = $"/api/service-jobs/{row.Id}";
        var empty = await Data(await admin.GetAsync(path));
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("scheduledEndAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("currentAssignment").ValueKind);
        Assert.Equal(new[] { "ASSIGN" }, Actions(empty));
        Assert.Empty(Actions(await Data(await owner.GetAsync(path))));
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync(path + "/history")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await a.GetAsync(path + "/history")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync(path + "/history?pageSize=0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/service-jobs/2147483647/history")).StatusCode);
        var at = f.Arrival.AddDays(4); var end = at.AddHours(3); var departure = at.AddDays(-1); var returning = at.AddDays(1);
        var request = new ServiceJobAssignmentRequest("REPAIR", f.TechnicianAId, at, "First visit", 1, end, DepartureAt: departure, ReturnAt: returning);
        var first = await Data(await admin.PostAsJsonAsync(path + "/assignment", request));
        var current = first.GetProperty("currentAssignment");
        Assert.Equal(departure, current.GetProperty("departureAt").GetDateTimeOffset());
        Assert.Equal(new[] { "ACCEPT", "REJECT" }, Actions(await Data(await a.GetAsync(path))));
        var list = await Data(await admin.GetAsync("/api/service-jobs?pageSize=100"));
        var summary = list.EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == row.Id);
        Assert.Equal(end, summary.GetProperty("scheduledEndAt").GetDateTimeOffset());
        Assert.Equal(returning, summary.GetProperty("returnAt").GetDateTimeOffset());
        var calendarUrl = $"/api/operations/calendar?from={Uri.EscapeDataString(departure.AddHours(-1).ToString("O"))}&to={Uri.EscapeDataString(returning.AddHours(1).ToString("O"))}";
        var calendar = await Data(await a.GetAsync(calendarUrl));
        var calendarJob = calendar.GetProperty("services").EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == row.Id);
        Assert.Equal(end, calendarJob.GetProperty("endAt").GetDateTimeOffset());
        Assert.Equal(returning, calendarJob.GetProperty("returnAt").GetDateTimeOffset());
        Assert.Equal("ASSIGNED", calendarJob.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await b.GetAsync(calendarUrl + $"&technicianId={f.TechnicianAId}")).StatusCode);
        var before = await Data(await owner.GetAsync(path + "/history?pageSize=1"));
        var snapshot = before.EnumerateArray().Single();
        Assert.Equal(end, snapshot.GetProperty("scheduledEndAt").GetDateTimeOffset());
        Assert.Equal(departure, snapshot.GetProperty("departureAt").GetDateTimeOffset());
        await Data(await admin.PostAsJsonAsync(path + "/assignment", request with { TechnicianId = f.TechnicianBId, ExpectedRevision = 2,
            ScheduledAt = at.AddDays(4), ScheduledEndAt = end.AddDays(4), DepartureAt = departure.AddDays(4), ReturnAt = returning.AddDays(4) }));
        Assert.Equal(HttpStatusCode.Forbidden, (await a.GetAsync(path + "/history")).StatusCode);
        var page1 = await Data(await b.GetAsync(path + "/history?pageSize=1"));
        var page2 = await Data(await b.GetAsync(path + "/history?pageSize=1&page=2"));
        Assert.NotEqual(page1[0].GetProperty("id").GetInt32(), page2[0].GetProperty("id").GetInt32());
        Assert.Equal(snapshot.GetRawText(), page2[0].GetRawText());
        var nowJob = await Data(await b.GetAsync(path)); var invitation = nowJob.GetProperty("currentAssignment").GetProperty("id").GetInt32();
        await Data(await b.PostAsJsonAsync(path + $"/assignments/{invitation}/accept", new ServiceAssignmentDecisionRequest(3, "Accept")));
        Assert.Equal(new[] { "START" }, Actions(await Data(await b.GetAsync(path))));
        await Data(await b.PostAsJsonAsync(path + "/start", new ServiceJobStartRequest(4)));
        Assert.Empty(Actions(await Data(await b.GetAsync(path))));
        await db.UserFarms.Where(x => x.UserId == f.OwnerAId && x.FarmId == f.FarmAId).ExecuteDeleteAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(path + "/history")).StatusCode);
    }

    [Fact]
    public async Task Admin_blacklist_plan_summary_and_assignment_gates_are_explicit()
    {
        var f = await Mf03Fixture.CreateAsync(factory); using var admin = await Login(f.AdminId); using var owner = await Login(f.OwnerAId);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = new ServiceJob { RentalDeviceAssignmentId = f.AssignmentId, Type = ServiceJobType.REPAIR, Status = ServiceJobStatus.UNASSIGNED, CreatedAt = DateTimeOffset.UtcNow };
        db.ServiceJobs.Add(row); await db.SaveChangesAsync();
        db.ServiceJobAssignments.Add(new() { JobId = row.Id, Sequence = 1, TechnicianId = f.TechnicianAId, AssignedById = f.AdminId,
            AssignedAt = f.Arrival.AddDays(-2), DecidedAt = f.Arrival.AddDays(-1), Decision = ServiceAssignmentDecision.REJECTED,
            Note = "Declined", ScheduledAt = f.Arrival, ScheduledEndAt = f.Arrival.AddHours(2) });
        var plan = new ServicePlan { JobId = row.Id, OldAssignmentId = f.AssignmentId, TechnicianId = f.TechnicianBId,
            Version = 1, Status = ServicePlanStatus.PROPOSED, CreatedAt = DateTimeOffset.UtcNow, Note = "Inspect" };
        db.ServicePlans.Add(plan); await db.SaveChangesAsync(); var path = $"/api/service-jobs/{row.Id}";
        var data = await Data(await admin.GetAsync(path));
        Assert.Equal(f.TechnicianAId, data.GetProperty("rejectedTechnicianIds")[0].GetInt32());
        Assert.Equal(plan.Id, data.GetProperty("latestPlan").GetProperty("id").GetInt32());
        Assert.Equal("PROPOSED", data.GetProperty("latestPlan").GetProperty("status").GetString());
        var ownerData = await Data(await owner.GetAsync(path));
        Assert.Equal(JsonValueKind.Null, ownerData.GetProperty("rejectedTechnicianIds").ValueKind);
        Assert.Empty(Actions(ownerData));
        // Pending reschedule gate already enforced by writes must also hide assignment hints.
        db.JobRescheduleRequests.Add(new() { ServiceJobId = row.Id, TechnicianId = f.TechnicianBId,
            Reason = "Missing equipment", EarliestAt = f.Arrival, OldScheduledAt = f.Arrival, OldScheduledEndAt = f.Arrival.AddHours(2), CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        Assert.Empty(Actions(await Data(await admin.GetAsync(path))));
    }
}
