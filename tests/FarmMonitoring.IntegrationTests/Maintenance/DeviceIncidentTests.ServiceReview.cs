using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public partial class DeviceIncidentTests
{
    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    public async Task Electronic_repair_closes_only_after_owner_confirms_the_corrected_report(bool connectivityPassed, bool operationPassed, bool legacy)
    {
        await using var isolated = new ApiFactory { SeedAccountDomain = "example.test" };
        await isolated.InitializeAsync();
        using var admin = await Login(isolated, isolated.SeedAdminEmail);
        using var owner = await Login(isolated, isolated.SeedOwnerEmail);
        var farm = await new RentalEntitlementTests(isolated).SeedMf01FarmGraphAsync();
        await using var scope = isolated.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Set<ElectronicRental>().Where(r => r.Id == farm.ElectronicRentalId)
            .ExecuteUpdateAsync(q => q.SetProperty(r => r.ActivatedAt, DateTimeOffset.UtcNow));
        var setup = await db.Set<InstallationDeviceSetup>().AsNoTracking().SingleAsync(s => s.SensorNodeId == farm.ZoneBNodeId);

        async Task<(int Id, string Email)> CreateActor(string role)
        {
            var email = $"service-{Guid.NewGuid():N}@example.test";
            var actor = await Data(await isolated.CreateFixtureUserAsync(admin, new
                { email, fullName = "Tài khoản kiểm thử", password = "Test-password-123!", roles = new[] { role } }));
            return (actor.GetProperty("id").GetInt32(), email);
        }
        var assigned = await CreateActor("Technician");
        using var technician = await Login(isolated, assigned.Email);
        using var otherTechnician = await Login(isolated, (await CreateActor("Technician")).Email);
        var peer = await CreateActor("FarmOwner");
        await isolated.AssignFarmAsync(farm.FarmId, peer.Email);
        using var otherOwner = await Login(isolated, peer.Email);

        const string incidents = "/api/device-incidents";
        var incident = await Data(await owner.PostAsJsonAsync(incidents, new
            { rentalContractId = farm.ContractId, stockSerialId = setup.StockSerialId, description = "Cảm biến ngừng gửi dữ liệu." }));
        var incidentId = incident.GetProperty("id").GetInt32();
        var assignedJob = await Data(await admin.PostAsJsonAsync($"{incidents}/{incidentId}/jobs", new
            { type = "REPAIR", technicianId = assigned.Id, departureAt = DateTimeOffset.UtcNow.AddDays(1).AddMinutes(-30), scheduledAt = DateTimeOffset.UtcNow.AddDays(1), scheduledEndAt = DateTimeOffset.UtcNow.AddDays(1).AddHours(2), note = "Kiểm tra tại vườn." }));
        var jobId = assignedJob.GetProperty("id").GetInt32();
        Assert.True(assignedJob.GetProperty("electronicAcceptance").GetBoolean());
        if (legacy)
            await db.ServiceJobs.Where(j => j.Id == jobId).ExecuteUpdateAsync(s => s.SetProperty(j => j.ElectronicAcceptance, false));
        var path = $"/api/service-jobs/{jobId}";
        var plans = $"/api/operations/service-jobs/{jobId}/plans";
        await Data(await technician.PostAsJsonAsync(path + "/assignment-response", new { expectedRevision = 1, accept = true }));
        await Data(await technician.PostAsJsonAsync(path + "/start", new { expectedRevision = 2 }));
        var proposal = new { expectedRevision = 3, sensorNodeId = (int?)null, note = "Sửa tại chỗ.", lines = Array.Empty<object>() };
        Assert.Equal(HttpStatusCode.Forbidden, (await otherTechnician.PostAsJsonAsync(plans, proposal)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await technician.PostAsJsonAsync(plans, proposal with { sensorNodeId = farm.ZoneBNodeId })).StatusCode);
        Assert.False(await db.ServicePlans.AnyAsync(p => p.JobId == jobId));
        var proposed = await Data(await technician.PostAsJsonAsync(plans, proposal));
        var planId = proposed[0].GetProperty("id").GetInt32();
        var planPath = $"/api/operations/service-plans/{planId}";
        await Data(await admin.PostAsJsonAsync(planPath + "/review", new { expectedRevision = 4, approve = true, note = "Đồng ý sửa." }));
        if (!legacy)
        {
            var quotes = $"/api/operations/service-jobs/{jobId}/quotes";
            var response = new { expectedRevision = 5, approve = true };
            Assert.Equal(HttpStatusCode.Forbidden, (await otherOwner.GetAsync(quotes)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await otherOwner.PostAsJsonAsync(planPath + "/quote-response", response)).StatusCode);
            await db.UserFarms.Where(f => f.UserId == farm.OwnerId && f.FarmId == farm.FarmId).ExecuteDeleteAsync();
            Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(quotes)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(planPath + "/quote-response", response)).StatusCode);
            await isolated.AssignFarmAsync(farm.FarmId, isolated.SeedOwnerEmail);
            Assert.Empty((await Data(await owner.GetAsync(quotes))).EnumerateArray());
        }
        var paper = new[] { new EvidenceImageData("image/jpeg", Convert.ToBase64String([255, 216, 255, 217])) };
        if (legacy) Assert.Equal(HttpStatusCode.BadRequest, (await technician.PostAsJsonAsync(planPath + "/execute",
            new { expectedRevision = 5, signedAgreement = Array.Empty<EvidenceImageData>() })).StatusCode);
        await Data(await technician.PostAsJsonAsync(planPath + "/execute", new { expectedRevision = 5, signedAgreement = legacy ? paper : null }));
        var submission = new { expectedRevision = 6, cause = "Lỏng dây.", work = "Gắn lại dây.", components = "Không có",
            testResults = "Cần khắc phục.", notes = "Kiểm tra tại vườn.", connectivityPassed, operationPassed, signedHandover = legacy ? paper : null };
        Assert.Equal(legacy ? HttpStatusCode.BadRequest : HttpStatusCode.UnprocessableEntity, (await technician.PostAsJsonAsync(path + "/reports",
            submission with { signedHandover = [] })).StatusCode);
        var first = await Data(await technician.PostAsJsonAsync(path + "/reports", legacy ? submission : submission with { connectivityPassed = true, operationPassed = true }));
        var firstId = first.GetProperty("id").GetInt32();
        var decision = new { expectedRevision = 7, reportId = firstId, note = "Đã kiểm tra tại vườn." };
        Assert.Equal(ServiceJobStatus.REPORT_SUBMITTED, await db.ServiceJobs.Where(j => j.Id == jobId).Select(j => j.Status).SingleAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await otherOwner.PostAsJsonAsync(path + "/confirm-operation", decision)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/approve", decision)).StatusCode);
        var disputed = legacy ? "/confirm-operation" : "/dispute-operation";
        Assert.Equal(HttpStatusCode.Forbidden, (await otherOwner.PostAsJsonAsync(path + disputed, decision)).StatusCode);
        await Data(await owner.PostAsJsonAsync(path + disputed, decision));
        var review = decision with { expectedRevision = 8 };
        Assert.Equal(legacy ? HttpStatusCode.UnprocessableEntity : HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/approve", review)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(path + (legacy ? "/return" : "/resolve-dispute"), review with { note = " " })).StatusCode);
        const string reason = "Kiểm tra lại mục chưa đạt.";
        var returned = await Data(await admin.PostAsJsonAsync(path + (legacy ? "/return" : "/resolve-dispute"), review with { note = reason }));
        Assert.Equal("REWORK", returned.GetProperty("status").GetString());
        Assert.Equal(DeviceIncidentStatus.OPEN, await db.DeviceIncidents.Where(i => i.Id == incidentId).Select(i => i.Status).SingleAsync());
        var corrected = await Data(await technician.PostAsJsonAsync(path + "/reports", submission with
            { expectedRevision = 9, connectivityPassed = true, operationPassed = true, testResults = "Hai mục đều đạt." }));
        Assert.Equal(2, corrected.GetProperty("revision").GetInt32());
        Assert.Equal(JsonValueKind.Null, corrected.GetProperty("confirmedAt").ValueKind);
        var latest = decision with { expectedRevision = 10, reportId = corrected.GetProperty("id").GetInt32() };
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(path + "/confirm-operation", latest with { reportId = firstId })).StatusCode);
        await Data(await owner.PostAsJsonAsync(path + "/confirm-operation", latest));
        var approval = latest with { expectedRevision = 11 };
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/approve", approval with { reportId = firstId })).StatusCode);
        var closed = await Data(await admin.PostAsJsonAsync(path + "/approve", approval));
        Assert.Equal("CLOSED", closed.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/approve", approval with { expectedRevision = 12 })).StatusCode);

        var reports = await db.ServiceReports.AsNoTracking().Where(r => r.JobId == jobId).OrderBy(r => r.Revision).ToArrayAsync();
        Assert.Collection(reports, original =>
        {
            Assert.Equal(firstId, original.Id);
            Assert.False(original.Approved);
            Assert.Equal(reason, original.ReviewNote);
            Assert.Equal(!legacy || connectivityPassed, original.ConnectivityPassed);
            if (!legacy) Assert.Equal(farm.OwnerId, original.DisputedByUserId);
            Assert.Equal(!legacy || operationPassed, original.OperationPassed);
        }, accepted =>
        {
            Assert.Equal(approval.reportId, accepted.Id);
            Assert.True(accepted.Approved);
            Assert.Equal(farm.OwnerId, accepted.ConfirmedByUserId);
        });
        var saved = await db.ServiceJobs.AsNoTracking().Include(j => j.Incident).Include(j => j.History).SingleAsync(j => j.Id == jobId);
        Assert.Equal(ServiceJobStatus.CLOSED, saved.Status);
        Assert.False(await db.Set<ServiceMaterialRequest>().AnyAsync(r => r.JobId == jobId));
        Assert.Equal(DeviceIncidentStatus.RESOLVED, saved.Incident!.Status);
        Assert.Equal(setup.Id, saved.Incident.InstallationSetupId);
        Assert.Single(saved.History, h => h.Action == ServiceJobAction.RETURNED);
        Assert.Single(saved.History, h => h.Action == ServiceJobAction.CLOSED);
        Assert.False(await db.ServiceDeviceReplacements.AnyAsync(r => r.JobId == jobId));
        Assert.Equal(ServicePlanStatus.APPLIED, await db.ServicePlans.Where(p => p.Id == planId).Select(p => p.Status).SingleAsync());
    }
}
