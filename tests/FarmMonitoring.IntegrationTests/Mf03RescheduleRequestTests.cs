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
public sealed partial class Mf03RescheduleRequestTests(ApiFactory factory)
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
    private async Task<(Mf03Fixture F, int Id, int Tech)> Setup(string resource)
    {
        var f = await Mf03Fixture.CreateAsync(factory);
        if (resource == "installation-jobs") return (f, f.InstallationJobId, f.TechnicianAId);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = new ServiceJob { RentalDeviceAssignmentId = f.AssignmentId, TechnicianId = f.TechnicianBId,
            Status = ServiceJobStatus.IN_PROGRESS, Type = ServiceJobType.REPAIR, ScheduledAt = f.Arrival,
            ScheduledEndAt = f.Arrival.AddHours(2), CreatedAt = DateTimeOffset.UtcNow };
        db.ServiceJobs.Add(job); await db.SaveChangesAsync(); return (f, job.Id, f.TechnicianBId);
    }
    private static JobRescheduleRequestDto Body(Mf03Fixture f, int revision = 1) => new(revision,
        "Controller damaged; bring replacement controller", f.Arrival.AddDays(2),
        [new EvidenceImageData("image/jpeg", Convert.ToBase64String([255,216,255,217]))]);
    private static string Url(string resource, int id) => $"/api/{resource}/{id}/reschedule-requests";
    private static async Task<HttpResponseMessage> Send(HttpClient client, string url, JobRescheduleRequestDto body, string key)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, url);
        message.Headers.Add("Idempotency-Key", key); message.Content = JsonContent.Create(body);
        return await client.SendAsync(message);
    }
    [Theory]
    [InlineData("service-jobs")]
    [InlineData("installation-jobs")]
    public async Task Retry_preserves_schedule_snapshot_and_writes_history_once(string resource)
    {
        var (f, id, techId) = await Setup(resource); using var tech = await Login(techId);
        var key = Guid.NewGuid().ToString("N"); var url = Url(resource, id); var body = Body(f);
        var replies = await Task.WhenAll(Send(tech, url, body, key), Send(tech, url, body, key));
        foreach (var reply in replies)
        {
            var rows = await Data(reply); Assert.Equal(1, rows.GetArrayLength());
            Assert.Equal("PENDING", rows[0].GetProperty("status").GetString());
            Assert.Equal(1, rows[0].GetProperty("originalJobRevision").GetInt32());
            Assert.Equal(f.Arrival, rows[0].GetProperty("oldScheduledAt").GetDateTimeOffset());
            Assert.Equal(JsonValueKind.Null, rows[0].GetProperty("scheduledAt").ValueKind);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await Send(tech, url, body with { Reason = "Different fault" }, key)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(url, Body(f, 2))).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (resource == "service-jobs")
        {
            var job = await db.ServiceJobs.SingleAsync(x => x.Id == id); Assert.Equal(2, job.Revision); Assert.Equal(f.Arrival, job.ScheduledAt);
            Assert.Equal(1, await db.Set<ServiceJobHistory>().CountAsync(x => x.JobId == id && x.Action == ServiceJobAction.RESCHEDULE_REQUESTED));
        }
        else
        {
            var job = await db.InstallationJobs.SingleAsync(x => x.Id == id); Assert.Equal(2, job.Revision); Assert.Equal(f.Arrival, job.ScheduledAt);
            Assert.Equal(1, await db.Set<InstallationJobHistory>().CountAsync(x => x.JobId == id && x.Action == InstallationJobAction.RESCHEDULE_REQUESTED));
        }
        Assert.True(await db.Notifications.AnyAsync(x => x.UserId == f.AdminId && x.Subject == "Return visit requested" && x.Message.Contains($"{resource} #{id}:")));
    }
    [Theory]
    [InlineData("service-jobs")]
    [InlineData("installation-jobs")]
    public async Task Scope_validation_and_closed_job_are_enforced(string resource)
    {
        var (f, id, techId) = await Setup(resource); var url = Url(resource, id);
        using var tech = await Login(techId); using var admin = await Login(f.AdminId); using var owner = await Login(f.OwnerAId);
        using var other = await Login(techId == f.TechnicianAId ? f.TechnicianBId : f.TechnicianAId);
        foreach (var client in new[] { admin, owner, other }) Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(url, Body(f))).StatusCode);
        foreach (var body in new[] { Body(f, 0), Body(f, int.MaxValue), Body(f) with { Reason = " " }, Body(f) with { Evidence = [] }, Body(f) with { EarliestAt = DateTimeOffset.UtcNow.AddDays(-1) } })
            Assert.Equal(HttpStatusCode.BadRequest, (await tech.PostAsJsonAsync(url, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(url, Body(f, 2))).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.JobRescheduleRequests.AnyAsync(x => resource == "service-jobs" ? x.ServiceJobId == id : x.InstallationJobId == id));
        if (resource == "service-jobs") await db.ServiceJobs.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, ServiceJobStatus.CLOSED));
        else await db.InstallationJobs.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, InstallationJobStatus.APPROVED));
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(url, Body(f))).StatusCode);
    }
    [Theory]
    [InlineData("service-jobs")]
    [InlineData("installation-jobs")]
    public async Task Different_requests_racing_create_one_pending_visit(string resource)
    {
        var (f, id, techId) = await Setup(resource); using var tech = await Login(techId); var url = Url(resource, id);
        var replies = await Task.WhenAll(tech.PostAsJsonAsync(url, Body(f)), tech.PostAsJsonAsync(url, Body(f)));
        Assert.Single(replies, x => x.IsSuccessStatusCode); Assert.Single(replies, x => x.StatusCode == HttpStatusCode.Conflict);
        var rows = await Data(await tech.GetAsync(url)); Assert.Equal(1, rows.GetArrayLength());
    }
}

