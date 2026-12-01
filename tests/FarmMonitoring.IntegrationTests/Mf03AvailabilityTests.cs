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
public sealed class Mf03AvailabilityTests(ApiFactory factory)
{
    private async Task<HttpClient> Login(string email)
    {
        var client = factory.CreateApiClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" });
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", json.GetProperty("data").GetProperty("accessToken").GetString());
        return client;
    }
    private static string Url(DateTimeOffset from, DateTimeOffset to, string extra = "") =>
        $"/api/operations/available-technicians?from={Uri.EscapeDataString(from.ToString("O"))}&to={Uri.EscapeDataString(to.ToString("O"))}{extra}";
    private static async Task<int[]> Ids(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("technicians")
            .EnumerateArray().Select(x => x.GetProperty("id").GetInt32()).ToArray();
    }
    [Fact]
    public async Task Travel_and_buffer_boundaries_match_both_job_tables()
    {
        var f = await Mf03Fixture.CreateAsync(factory);
        using var admin = await Login("admin@example.com");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var start = f.Arrival;
        var installation = await db.InstallationJobs.SingleAsync(x => x.Id == f.InstallationJobId);
        installation.DepartureAt = start.AddDays(-1); installation.ReturnAt = start.AddDays(1);
        var service = new ServiceJob { RentalDeviceAssignmentId = f.AssignmentId, TechnicianId = f.TechnicianBId,
            Type = ServiceJobType.REPAIR, Status = ServiceJobStatus.ASSIGNED, ScheduledAt = start,
            ScheduledEndAt = start.AddHours(2), DepartureAt = start.AddDays(-1), ReturnAt = start.AddDays(1), CreatedAt = DateTimeOffset.UtcNow };
        db.ServiceJobs.Add(service); await db.SaveChangesAsync();
        foreach (var offset in new[] { -1, 0, 1 })
        {
            var candidate = start.AddDays(1).AddMinutes(30).AddSeconds(offset);
            var ids = await Ids(admin, Url(candidate, candidate.AddHours(2)));
            Assert.Equal(offset >= 0, ids.Contains(f.TechnicianAId));
            Assert.Equal(offset >= 0, ids.Contains(f.TechnicianBId));
        }
        foreach (var offset in new[] { -1, 0, 1 })
        {
            var end = start.AddDays(-1).AddMinutes(-30).AddSeconds(offset);
            var ids = await Ids(admin, Url(end.AddHours(-2), end));
            Assert.Equal(offset <= 0, ids.Contains(f.TechnicianAId));
            Assert.Equal(offset <= 0, ids.Contains(f.TechnicianBId));
        }
        var enclosing = await Ids(admin, Url(start.AddDays(-2), start.AddDays(2)));
        Assert.DoesNotContain(f.TechnicianAId, enclosing); Assert.DoesNotContain(f.TechnicianBId, enclosing);
        var inside = await Ids(admin, Url(start.AddHours(5), start.AddHours(6)));
        Assert.DoesNotContain(f.TechnicianAId, inside); Assert.DoesNotContain(f.TechnicianBId, inside);
        var future = start.AddDays(2);
        var travel = "&departureAt=" + Uri.EscapeDataString(start.AddHours(3).ToString("O"));
        var withTravel = await Ids(admin, Url(future, future.AddHours(2), travel));
        Assert.DoesNotContain(f.TechnicianAId, withTravel); Assert.DoesNotContain(f.TechnicianBId, withTravel);
        Assert.Contains(f.TechnicianBId, await Ids(admin, Url(start, start.AddHours(2), $"&excludeType=SERVICE&excludeId={service.Id}")));
        installation.Status = InstallationJobStatus.APPROVED; service.Status = ServiceJobStatus.CLOSED;
        await db.SaveChangesAsync();
        var closed = await Ids(admin, Url(start, start.AddHours(2)));
        Assert.Contains(f.TechnicianAId, closed); Assert.Contains(f.TechnicianBId, closed);
    }
    [Fact]
    public async Task Rejection_is_job_scoped_and_a_stale_free_result_cannot_bypass_assignment_check()
    {
        var f = await Mf03Fixture.CreateAsync(factory);
        using var admin = await Login("admin@example.com");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = new ServiceJob { RentalDeviceAssignmentId = f.AssignmentId, Type = ServiceJobType.REPAIR,
            Status = ServiceJobStatus.UNASSIGNED, CreatedAt = DateTimeOffset.UtcNow };
        db.ServiceJobs.Add(job); await db.SaveChangesAsync();
        db.ServiceJobAssignments.Add(new() { JobId = job.Id, Sequence = 1, TechnicianId = f.TechnicianAId,
            Decision = ServiceAssignmentDecision.REJECTED, AssignedById = f.AdminId, AssignedAt = f.Arrival.AddDays(-2),
            DecidedAt = f.Arrival.AddDays(-1), ScheduledAt = f.Arrival, ScheduledEndAt = f.Arrival.AddHours(2), Note = "Unavailable" });
        await db.SaveChangesAsync();
        var at = f.Arrival.AddDays(5);
        var url = Url(at, at.AddHours(2), $"&excludeType=SERVICE&excludeId={job.Id}");
        var ids = await Ids(admin, url);
        Assert.DoesNotContain(f.TechnicianAId, ids); Assert.Contains(f.TechnicianBId, ids);
        Assert.Contains(f.TechnicianAId, await Ids(admin, Url(at, at.AddHours(2))));
        var denied = await admin.PostAsJsonAsync($"/api/service-jobs/{job.Id}/assignment",
            new ServiceJobAssignmentRequest("REPAIR", f.TechnicianAId, at, "Attempt rejected technician", 1));
        Assert.Equal(HttpStatusCode.Conflict, denied.StatusCode);
        // Another job takes the slot after availability was read.
        var installation = await db.InstallationJobs.SingleAsync(x => x.Id == f.InstallationJobId);
        installation.TechnicianId = f.TechnicianBId; installation.ScheduledAt = at; installation.ScheduledEndAt = at.AddHours(2);
        await db.SaveChangesAsync();
        var conflict = await admin.PostAsJsonAsync($"/api/service-jobs/{job.Id}/assignment",
            new ServiceJobAssignmentRequest("REPAIR", f.TechnicianBId, at, "Stale availability", 1));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal(ServiceJobStatus.UNASSIGNED, (await db.ServiceJobs.AsNoTracking().SingleAsync(x => x.Id == job.Id)).Status);
        // A different, multi-day appointment remains valid and is checked when written.
        var later = at.AddDays(3);
        var assigned = await admin.PostAsJsonAsync($"/api/service-jobs/{job.Id}/assignment",
            new ServiceJobAssignmentRequest("REPAIR", f.TechnicianBId, later, "Multi-day work", 1,
                later.AddDays(2), DepartureAt: later.AddDays(-1), ReturnAt: later.AddDays(3)));
        Assert.True(assigned.IsSuccessStatusCode, await assigned.Content.ReadAsStringAsync());
    }
    [Fact]
    public async Task Availability_checks_role_context_travel_order_and_active_technicians()
    {
        var f = await Mf03Fixture.CreateAsync(factory);
        using var admin = await Login("admin@example.com"); using var owner = await Login("owner@example.com");
        var at = f.Arrival.AddDays(10); var url = Url(at, at.AddHours(2));
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(url)).StatusCode);
        foreach (var extra in new[] { "&excludeType=SERVICE", "&excludeId=1", "&excludeType=WRONG&excludeId=1", "&excludeType=SERVICE&excludeId=0",
            "&departureAt=" + Uri.EscapeDataString(at.AddHours(1).ToString("O")), "&returnAt=" + Uri.EscapeDataString(at.ToString("O")) })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync(url + extra)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(url + "&excludeType=SERVICE&excludeId=2147483647")).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Users.Where(x => x.Id == f.TechnicianAId).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false));
        await db.UserRoles.Where(x => x.UserId == f.TechnicianBId).ExecuteDeleteAsync();
        var ids = await Ids(admin, url);
        Assert.DoesNotContain(f.TechnicianAId, ids); Assert.DoesNotContain(f.TechnicianBId, ids);
    }
}
