using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public sealed class ServiceSchedulingTests : IAsyncLifetime
{
    private readonly ApiFactory factory = new() { SeedAccountDomain = "example.test" };
    public Task InitializeAsync() => factory.InitializeAsync();
    public Task DisposeAsync() => factory.DisposeAsync().AsTask();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Concurrent_admins_create_one_job_for_the_same_incident_or_technician_day(bool sameIncident)
    {
        var fixture = await IncidentBrowserFixture.CreateAsync(factory);
        using var admin = await LoginAsync(factory.SeedAdminEmail);
        using var otherAdmin = await LoginAsync(fixture.SecondAdminEmail);
        using var owner = await LoginAsync(fixture.OwnerEmail);
        const string technicianEmail = "assigned-technician@example.test";
        const string otherEmail = "other-technician@example.test";
        var technicianId = await CreateTechnicianAsync(admin, technicianEmail);
        await CreateTechnicianAsync(admin, otherEmail);
        using var otherTechnician = await LoginAsync(otherEmail);

        async Task<int> ReportAsync(string description)
        {
            using var response = await owner.PostAsJsonAsync("/api/device-incidents", new { rentalDeviceAssignmentId = fixture.AssignmentId, description });
            return (await DataAsync(response)).GetProperty("id").GetInt32();
        }
        var first = await ReportAsync("Không nhận được dữ liệu.");
        var second = sameIncident ? first : await ReportAsync("Thiết bị mất nguồn.");
        var vietnam = TimeSpan.FromHours(7);
        var morning = new DateTimeOffset(DateTimeOffset.UtcNow.ToOffset(vietnam).Date.AddDays(3).AddHours(1), vietnam);
        var assignment = new { type = "REPAIR", technicianId, departureAt = morning.AddMinutes(-30), scheduledAt = morning, scheduledEndAt = morning.AddHours(2), note = "Kiểm tra thiết bị tại vườn." };
        var results = await Task.WhenAll(
            admin.PostAsJsonAsync($"/api/device-incidents/{first}/jobs", assignment),
            otherAdmin.PostAsJsonAsync($"/api/device-incidents/{second}/jobs", assignment with { departureAt = morning.AddHours(14).AddMinutes(-30), scheduledAt = morning.AddHours(14), scheduledEndAt = morning.AddHours(14).AddHours(2) }));
        using var created = Assert.Single(results, r => r.StatusCode == HttpStatusCode.Created);
        using var rejected = Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        var reason = (await rejected.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString();
        Assert.Equal(sameIncident ? "Sự cố này đã có công việc dịch vụ." : "Kỹ thuật viên đã có một công tác hiện trường trong ngày theo giờ Việt Nam.", reason);
        var jobId = (await DataAsync(created)).GetProperty("id").GetInt32();
        var path = $"/api/service-jobs/{jobId}";
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = await db.ServiceJobs.AsNoTracking().Include(x => x.History).SingleAsync(x => x.IncidentId == first || x.IncidentId == second);
        Assert.Equal(jobId, job.Id);
        Assert.Single(job.History);
        var mailbox = await factory.DeliverPendingEmailAsync();
        Assert.Equal(technicianEmail, Assert.Single(mailbox.Messages, m => m.Subject == "Lời mời công việc dịch vụ").Recipient);
        Assert.Equal(fixture.OwnerEmail, Assert.Single(mailbox.Messages, m => m.Subject == "Đã xếp lịch dịch vụ thiết bị").Recipient);

        using var forbidden = await otherTechnician.PostAsJsonAsync(path + "/start", new { expectedRevision = job.Revision });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        var change = new { assignment.type, technicianId, departureAt = morning.AddDays(1).AddMinutes(-30), scheduledAt = morning.AddDays(1), scheduledEndAt = morning.AddDays(1).AddHours(2), assignment.note, expectedRevision = job.Revision };
        using var accepted = await admin.PostAsJsonAsync(path + "/assignment", change);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        using var stale = await otherAdmin.PostAsJsonAsync(path + "/assignment", change with { departureAt = morning.AddDays(2).AddMinutes(-30), scheduledAt = morning.AddDays(2), scheduledEndAt = morning.AddDays(2).AddHours(2) });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        var installationId = await db.RentalContracts.Where(c => c.Id == fixture.PaperContractId).Select(c => c.InstallationJobId).SingleAsync();
        db.Add(new InstallationTrip { JobId = installationId, TechnicianId = technicianId, Number = 1, PlanJson = "{}", DepartedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        using var away = await admin.PostAsJsonAsync(path + "/assignment", change with { expectedRevision = job.Revision + 1, departureAt = morning.AddDays(2).AddMinutes(-30), scheduledAt = morning.AddDays(2), scheduledEndAt = morning.AddDays(2).AddHours(2) });
        Assert.Equal(HttpStatusCode.Conflict, away.StatusCode);
        Assert.Contains("chưa xác nhận về HQ", (await away.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        var saved = await db.ServiceJobs.AsNoTracking().Include(x => x.History).SingleAsync(x => x.Id == jobId);
        Assert.Equal(change.scheduledAt, saved.ScheduledAt);
        Assert.Equal(job.Revision + 1, saved.Revision);
        Assert.Equal(2, saved.History.Count);
    }

    [Fact]
    public async Task Acceptance_waiting_for_the_calendar_lock_expires_at_the_exact_deadline()
    {
        var fixture = await IncidentBrowserFixture.CreateAsync(factory);
        using var admin = await LoginAsync(factory.SeedAdminEmail);
        using var owner = await LoginAsync(fixture.OwnerEmail);
        const string email = "invited-technician@example.test";
        var technicianId = await CreateTechnicianAsync(admin, email);
        using var technician = await LoginAsync(email);
        using var incident = await owner.PostAsJsonAsync("/api/device-incidents", new
        {
            rentalDeviceAssignmentId = fixture.AssignmentId, description = "Thiết bị mất nguồn."
        });
        var incidentId = (await DataAsync(incident)).GetProperty("id").GetInt32();
        var departure = DateTimeOffset.UtcNow.AddDays(2);
        using var invitation = await admin.PostAsJsonAsync($"/api/device-incidents/{incidentId}/jobs", new
        {
            technicianId, type = "REPAIR", departureAt = departure, scheduledAt = departure.AddHours(1),
            scheduledEndAt = departure.AddHours(2), note = "Kiểm tra nguồn điện."
        });
        var job = await DataAsync(invitation);
        var id = job.GetProperty("id").GetInt32();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var deadline = await db.ServiceJobs.Where(x => x.Id == id).Select(x => x.ResponseDeadlineAt!.Value).SingleAsync();
        var clock = new PaidInstallationWorkflowTests.TestClock { FixedUtcNow = deadline.AddMilliseconds(-1) };
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock)));
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = technician.DefaultRequestHeaders.Authorization;

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var gate = await db.Database.BeginTransactionAsync(timeout.Token);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(74611003, {technicianId})", timeout.Token);
        var pending = client.PostAsJsonAsync($"/api/service-jobs/{id}/assignment-response",
            new { expectedRevision = job.GetProperty("revision").GetInt32(), accept = true }, timeout.Token);
        while (!await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT 1 FROM pg_locks WHERE locktype = 'advisory' AND classid = 74611003
                AND objid::int = {technicianId} AND NOT granted
                AND database = (SELECT oid FROM pg_database WHERE datname = current_database())) AS "Value"
            """).SingleAsync(timeout.Token))
            await Task.Delay(25, timeout.Token);
        clock.FixedUtcNow = deadline;
        await gate.CommitAsync(timeout.Token);

        using var response = await pending;
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Đã hết hạn phản hồi.", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        var saved = await db.ServiceJobs.AsNoTracking().Include(x => x.History).SingleAsync(x => x.Id == id);
        Assert.Equal(ServiceJobStatus.INVITATION_EXPIRED, saved.Status);
        Assert.Equal(deadline, Assert.Single(saved.History, x => x.Action == ServiceJobAction.INVITATION_EXPIRED).CreatedAt);
        Assert.DoesNotContain(saved.History, x => x.Action == ServiceJobAction.ACCEPTED);
    }

    [Fact]
    public async Task Repeating_a_zone_reminder_creates_one_occurrence_and_only_web_notifications()
    {
        var farm = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var term = await db.Set<ElectronicRentalZone>().SingleAsync(x => x.ZoneId == farm.ZoneBId);
        var due = term.StartsAt.ToOffset(TimeSpan.FromHours(7)).AddMonths(3).ToUniversalTime();
        var reminder = due.AddDays(-7);
        var schedule = new MaintenanceSchedule { ElectronicRentalZoneId = term.Id, IntervalMonths = 3, TechnicianId = farm.AdminId,
            NextDueAt = reminder, Policy = "Nhắc bảo dưỡng khu vực", CreatedById = farm.AdminId, UpdatedById = farm.AdminId,
            CreatedAt = term.StartsAt, UpdatedAt = term.StartsAt };
        db.Add(schedule);
        await db.SaveChangesAsync();
        async Task<int> RunAsync()
        {
            await using var worker = factory.Services.CreateAsyncScope();
            return await worker.ServiceProvider.GetRequiredService<IMaintenanceScheduleRepository>().ProcessDueAsync(schedule.Id, reminder, default);
        }
        Assert.Equal(1, await RunAsync());
        Assert.Equal(0, await RunAsync());
        var occurrence = await db.MaintenanceOccurrences.SingleAsync(x => x.ScheduleId == schedule.Id);
        Assert.Equal(due, occurrence.DueAt);
        Assert.Null(occurrence.JobId);
        Assert.False(await db.ServiceJobs.AnyAsync());
        var notices = await db.Notifications.Where(x => x.Subject == "Nhắc lịch bảo dưỡng thiết bị").ToListAsync();
        Assert.Equal(new[] { farm.AdminId, farm.OwnerId }.Order(), notices.Select(n => n.UserId).Order());
        Assert.All(notices, n => Assert.Equal(NotificationChannel.WEB, n.Channel));
        var mailbox = await factory.DeliverPendingEmailAsync();
        Assert.Empty(mailbox.Messages);
    }

    private async Task<int> CreateTechnicianAsync(HttpClient admin, string email)
    {
        using var result = await factory.CreateFixtureUserAsync(admin, new { email, fullName = "Kỹ thuật viên", password = "Test-password-123!", roles = new[] { "Technician" } });
        return (await DataAsync(result)).GetProperty("id").GetInt32();
    }

    private async Task<HttpClient> LoginAsync(string email)
    {
        var client = factory.CreateApiClient();
        using var result = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await DataAsync(result)).GetProperty("accessToken").GetString());
        return client;
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }
}
