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
public class Report5ServiceBusinessTests(ApiFactory factory)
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
    [InlineData("TC-064")]
    [InlineData("TC-066")]
    [InlineData("TC-086")]
    [InlineData("TC-091")]
    [InlineData("TC-093")]
    [InlineData("TC-198")]
    [InlineData("TC-200")]
    [InlineData("TC-201")]
    [InlineData("TC-211")]
    [InlineData("TC-213")]
    [InlineData("TC-215")]
    [InlineData("TC-216")]
    public async Task Report5_business_case(string tc)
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
        object Report(int revision, bool success = true, bool signed = true) => new { signedHandover = signed ? images : [], expectedRevision = revision, cause = "Connector", work = "Secured connector", components = "No replacement", testResults = "Both checks passed", notes = "Fixture report", connectivityPassed = true, operationPassed = success, images };

        using var outsiderTech = await Login(otherEmail);
        var strangerEmail = $"r5-owner-{Guid.NewGuid():N}@example.com";
        (await factory.CreateFixtureUserAsync(admin, new { email = strangerEmail, fullName = "Fixture other owner", password = "Test-password-123!", roles = new[] { "FarmOwner" } })).EnsureSuccessStatusCode();
        using var outsiderOwner = await Login(strangerEmail);
        var initial = await Current();
        if (tc == "TC-064")
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await outsiderTech.PostAsJsonAsync(path + "/start", new { expectedRevision = await Revision() })).StatusCode);
            Assert.Equal(initial.ToString(), (await Current()).ToString()); return;
        }
        if (tc is "TC-198" or "TC-200")
        {
            var count = await db.DeviceIncidents.CountAsync();
            var request = new { rentalDeviceAssignmentId = allocation.Id, description = "Fixture scope violation", images };
            var result = await outsiderOwner.PostAsJsonAsync("/api/device-incidents", request);
            Assert.Contains(result.StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.UnprocessableEntity, HttpStatusCode.NotFound });
            Assert.Equal(count, await db.DeviceIncidents.CountAsync()); return;
        }
        if (tc == "TC-201")
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await outsiderOwner.GetAsync($"/api/device-incidents/{incidentId}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await outsiderOwner.GetAsync(path)).StatusCode);
            Assert.Equal(initial.ToString(), (await Current()).ToString()); return;
        }
        await Data(await technician.PostAsJsonAsync(path + "/start", new { expectedRevision = await Revision() }));
        if (tc is "TC-093" or "TC-211")
        {
            var planPath = $"/api/operations/service-jobs/{id}/plans";
            var draft = new { expectedRevision = await Revision(), note = "Inspect connector", lines = Array.Empty<object>() };
            if (tc == "TC-211")
            {
                var prior = await Current();
                Assert.Equal(HttpStatusCode.Forbidden, (await outsiderTech.PostAsJsonAsync(planPath, draft)).StatusCode);
                Assert.Equal(prior.ToString(), (await Current()).ToString());
                Assert.False(await db.ServicePlans.AnyAsync(x => x.JobId == id)); return;
            }
            var plan = await Data(await technician.PostAsJsonAsync(planPath, draft));
            var planId = plan[0].GetProperty("id").GetInt32();
            var revision = await Revision();
            var result = await technician.PostAsJsonAsync($"/api/operations/service-plans/{planId}/execute", new { expectedRevision = revision, signedAgreement = images });
            Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
            Assert.Equal(revision, await Revision());
            Assert.NotEqual(ServicePlanStatus.EXECUTED, (await db.ServicePlans.AsNoTracking().SingleAsync(x => x.Id == planId)).Status); return;
        }
        db.ServicePlans.Add(new ServicePlan { JobId = id, OldAssignmentId = allocation.Id, TechnicianId = techId, Status = ServicePlanStatus.EXECUTED, Note = "Executed fixture plan", CreatedAt = DateTimeOffset.UtcNow, EvidenceJson = "{}" });
        await db.SaveChangesAsync();
        if (tc == "TC-086")
        {
            var rev = await Revision();
            var noEvidence = await technician.PostAsJsonAsync(path + "/reports", Report(rev, signed: false));
            Assert.Contains(noEvidence.StatusCode, new[] { HttpStatusCode.BadRequest, HttpStatusCode.UnprocessableEntity });
            Assert.Equal(rev, await Revision());
        }
        var submitted = await Data(await technician.PostAsJsonAsync(path + "/reports", Report(await Revision(), success: tc != "TC-066")));
        var reportId = submitted.GetProperty("id").GetInt32();
        object Decision(int revision) => new { expectedRevision = revision, reportId, note = "Fixture decision" };
        if (tc == "TC-216")
        {
            var rev = await Revision();
            Assert.Equal(HttpStatusCode.Forbidden, (await outsiderOwner.PostAsJsonAsync(path + "/confirm-operation", Decision(rev))).StatusCode);
            Assert.Equal(rev, await Revision()); return;
        }
        if (tc is "TC-066" or "TC-086" or "TC-215")
        {
            var rev = await Revision();
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/approve", Decision(rev))).StatusCode);
            Assert.Equal(rev, await Revision());
            if (tc == "TC-066")
            {
                await Data(await owner.PostAsJsonAsync(path + "/confirm-operation", Decision(rev)));
                rev = await Revision();
                Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync(path + "/approve", Decision(rev))).StatusCode);
                Assert.Equal(rev, await Revision());
            }
            var rework = await Data(await admin.PostAsJsonAsync(path + "/return", Decision(rev)));
            Assert.Equal("REWORK", rework.GetProperty("status").GetString()); return;
        }
        await Data(await owner.PostAsJsonAsync(path + "/confirm-operation", Decision(await Revision())));
        await Data(await admin.PostAsJsonAsync(path + "/approve", Decision(await Revision())));
        var closed = await Current(); var closedRev = await Revision();
        var reopen = new { type = "REPAIR", technicianId = other.GetProperty("id").GetInt32(), scheduledAt = appointment.AddDays(2), expectedRevision = closedRev, note = "Fixture reopened service", reopen = true };
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(path + "/assignment", reopen)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/assignment", reopen with { expectedRevision = closedRev - 1 })).StatusCode);
        if (tc == "TC-091")
        {
            await db.RentalDeviceAssignments.Where(x => x.Id == allocation.Id).ExecuteUpdateAsync(x => x.SetProperty(a => a.ReturnedAt, DateTimeOffset.UtcNow));
            var rejected = await admin.PostAsJsonAsync(path + "/assignment", reopen);
            Assert.Contains(rejected.StatusCode, new[] { HttpStatusCode.Conflict, HttpStatusCode.UnprocessableEntity });
            Assert.Equal("CLOSED", (await Current()).GetProperty("status").GetString()); Assert.Equal(closedRev, await Revision()); return;
        }
        var reopened = await Data(await admin.PostAsJsonAsync(path + "/assignment", reopen));
        Assert.Equal("ASSIGNED", reopened.GetProperty("status").GetString());
        Assert.Equal("REOPENED", reopened.GetProperty("history").EnumerateArray().Last().GetProperty("action").GetString());
    }
}
