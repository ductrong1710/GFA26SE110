using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Report 5")]
public class Report5ServiceTransitionTests(ApiFactory factory)
{
    private async Task<HttpClient> Login(string email)
    {
        var client = factory.CreateApiClient();
        var token = await Data(await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.GetProperty("accessToken").GetString());
        return client;
    }

    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }

    [Theory]
    [InlineData("TC-269", "IN_PROGRESS", "reports", "REPORT_SUBMITTED", true)]
    [InlineData("TC-270", "REWORK", "reports", "REPORT_SUBMITTED", true)]
    [InlineData("TC-271", "REPORT_SUBMITTED", "confirm-operation", "OWNER_CONFIRMED", true)]
    [InlineData("TC-272", "REPORT_SUBMITTED", "return", "REWORK", true)]
    [InlineData("TC-273", "OWNER_CONFIRMED", "return", "REWORK", true)]
    [InlineData("TC-274", "OWNER_CONFIRMED", "approve", "CLOSED", true)]
    [InlineData("TC-275", "CLOSED", "assignment", "ASSIGNED", true)]
    [InlineData("TC-276", "IN_PROGRESS", "assignment", "ASSIGNED", true)]
    [InlineData("TC-277", "REWORK", "assignment", "ASSIGNED", true)]
    [InlineData("TC-278", "ASSIGNED", "approve", "ASSIGNED", false)]
    [InlineData("TC-279", "REPORT_SUBMITTED", "approve", "REPORT_SUBMITTED", false)]
    [InlineData("TC-280", "CLOSED", "start", "CLOSED", false)]
    public async Task Report5_transition(string tc, string from, string action, string expected, bool allowed)
    {
        using var owner = await Login("owner@example.com");
        using var admin = await Login("admin@example.com");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var farm = new Farm { Name = "Report 5 repair " + tc, CreatedAt = DateTimeOffset.UtcNow };
        var uav = new Uav { Code = Guid.NewGuid().ToString("N"), Name = "Fixture UAV", Status = "OFFLINE", CreatedAt = DateTimeOffset.UtcNow };
        var gateway = new Gateway { Code = Guid.NewGuid().ToString("N"), Name = "Fixture gateway", GatewayType = "ESP32", CreatedAt = DateTimeOffset.UtcNow };
        db.Farms.Add(farm); db.Uavs.Add(uav); db.Gateways.Add(gateway); await db.SaveChangesAsync();
        await factory.AssignFarmAsync(farm.Id, "owner@example.com");
        await factory.SeedRentalAsync(farm.Id, uav.Id, gateway.Id);
        var allocation = await db.RentalDeviceAssignments.SingleAsync(x => x.UavId == uav.Id);
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=";
        var images = new[] { new { contentType = "image/png", dataBase64 = png } };
        var incident = await Data(await owner.PostAsJsonAsync("/api/device-incidents", new { rentalDeviceAssignmentId = allocation.Id, description = "Fixture motor issue", images }));
        var incidentId = incident.GetProperty("id").GetInt32();
        var email = $"report5-{Guid.NewGuid():N}@example.com";
        var otherEmail = $"report5-{Guid.NewGuid():N}@example.com";
        var tech = await Data(await factory.CreateFixtureUserAsync(admin, new { email, fullName = "Fixture technician", password = "Test-password-123!", roles = new[] { "Technician" } }));
        var other = await Data(await factory.CreateFixtureUserAsync(admin, new { email = otherEmail, fullName = "Fixture replacement technician", password = "Test-password-123!", roles = new[] { "Technician" } }));
        var techId = tech.GetProperty("id").GetInt32();
        using var technician = await Login(email);
        var appointment = DateTimeOffset.UtcNow.AddDays(2);
        var job = await Data(await admin.PostAsJsonAsync($"/api/device-incidents/{incidentId}/jobs", new { type = "REPAIR", technicianId = techId, scheduledAt = appointment, note = "Inspect connector" }));
        var id = job.GetProperty("id").GetInt32();
        var path = $"/api/service-jobs/{id}";
        async Task<JsonElement> Current() => await Data(await admin.GetAsync(path));
        async Task<int> Revision() => (await Current()).GetProperty("revision").GetInt32();
        object Report(int revision) => new { signedHandover = images, expectedRevision = revision, cause = "Connector", work = "Secured connector", components = "No replacement", testResults = "Both checks passed", notes = "Fixture report", connectivityPassed = true, operationPassed = true, images };
        int reportId = 1;
        if (from != "ASSIGNED")
        {
            await Data(await technician.PostAsJsonAsync(path + "/start", new { expectedRevision = await Revision() }));
            db.ServicePlans.Add(new ServicePlan { JobId = id, OldAssignmentId = allocation.Id, TechnicianId = techId, Status = ServicePlanStatus.EXECUTED, Note = "Executed fixture plan", CreatedAt = DateTimeOffset.UtcNow, EvidenceJson = "{}" });
            await db.SaveChangesAsync();
        }
        if (from is "REPORT_SUBMITTED" or "REWORK" or "OWNER_CONFIRMED" or "CLOSED")
        {
            var submitted = await Data(await technician.PostAsJsonAsync(path + "/reports", Report(await Revision())));
            reportId = submitted.GetProperty("id").GetInt32();
        }
        object Decision(int revision) => new { expectedRevision = revision, reportId, note = "Report 5 fixture decision" };
        if (from == "REWORK")
            await Data(await admin.PostAsJsonAsync(path + "/return", Decision(await Revision())));
        if (from is "OWNER_CONFIRMED" or "CLOSED")
            await Data(await owner.PostAsJsonAsync(path + "/confirm-operation", Decision(await Revision())));
        if (from == "CLOSED")
            await Data(await admin.PostAsJsonAsync(path + "/approve", Decision(await Revision())));
        var before = await Current();
        Assert.Equal(from, before.GetProperty("status").GetString());
        var revision = before.GetProperty("revision").GetInt32();
        var history = before.GetProperty("history").GetArrayLength();
        HttpResponseMessage response;
        if (action == "reports") response = await technician.PostAsJsonAsync(path + "/reports", Report(revision));
        else if (action == "start") response = await technician.PostAsJsonAsync(path + "/start", new { expectedRevision = revision });
        else if (action == "assignment") response = await admin.PostAsJsonAsync(path + "/assignment", new { type = "REPAIR", technicianId = other.GetProperty("id").GetInt32(), scheduledAt = appointment.AddDays(1), expectedRevision = revision, note = "Report 5 reassignment", reopen = from == "CLOSED" });
        else response = await (action == "confirm-operation" ? owner : admin).PostAsJsonAsync(path + "/" + action, Decision(revision));
        if (allowed) response.EnsureSuccessStatusCode();
        else Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Conflict, HttpStatusCode.UnprocessableEntity, HttpStatusCode.Forbidden });
        var after = await Current();
        Assert.Equal(expected, after.GetProperty("status").GetString());
        Assert.Equal(revision + (allowed ? 1 : 0), after.GetProperty("revision").GetInt32());
        if (allowed) Assert.True(after.GetProperty("history").GetArrayLength() > history);
        else Assert.Equal(history, after.GetProperty("history").GetArrayLength());
    }
}
