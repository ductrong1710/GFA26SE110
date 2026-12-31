using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public partial class DeviceIncidentTests
{
    [Fact]
    public async Task Eligible_assignments_are_filtered_before_paging_in_assignment_id_order()
    {
        var farm = await SeedActivatedIncidentFarmAsync();
        using var owner = await Login(factory.SeedOwnerEmail);
        using var admin = await Login(factory.SeedAdminEmail);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var path = await ReportUnknownDeviceAsync(owner, farm.FarmId) + "/eligible-assignments";
        var now = DateTimeOffset.UtcNow;
        var expired = await SeedPaperGatewayAsync(db, farm.FarmId);
        expired.Contract.Status = RentalStatus.EXPIRED;
        expired.Contract.EndAt = now.AddHours(-1);
        var returned = await SeedPaperGatewayAsync(db, farm.FarmId);
        returned.ReturnedAt = now;
        var released = await SeedPaperGatewayAsync(db, farm.FarmId);
        (await db.InstallationDeviceAllocations.SingleAsync(x => x.Id == released.InstallationAllocationId)).ReleasedAt = now;
        var ended = await SeedPaperGatewayAsync(db, farm.FarmId);
        ended.Contract.Status = RentalStatus.ENDED;
        await SeedPaperGatewayAsync(db, farm.OtherFarmId);
        await factory.SeedRentalAsync(farm.FarmId, farm.UavId, farm.GatewayId);
        var linked = await SeedPaperGatewayAsync(db, farm.FarmId);
        linked.ContractId = farm.ContractId;
        var active = await SeedPaperGatewayAsync(db, farm.FarmId);
        await db.SaveChangesAsync();

        async Task<JsonElement> Page(int number)
        {
            using var response = await admin.GetAsync($"{path}?page={number}&pageSize=1");
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }

        var expected = new[] { expired, active };
        for (var index = 0; index < expected.Length; index++)
        {
            var page = await Page(index + 1);
            var meta = page.GetProperty("pagination");
            Assert.Equal(index + 1, meta.GetProperty("page").GetInt32());
            Assert.Equal(1, meta.GetProperty("pageSize").GetInt32());
            Assert.Equal(2, meta.GetProperty("totalItems").GetInt32());
            Assert.Equal(2, meta.GetProperty("totalPages").GetInt32());
            var item = Assert.Single(page.GetProperty("data").EnumerateArray());
            Assert.Equal(expected[index].Id, item.GetProperty("id").GetInt32());
            Assert.Equal(expected[index].Code, item.GetProperty("code").GetString());
            Assert.Equal(expected[index].Name, item.GetProperty("name").GetString());
        }
        Assert.Empty((await Page(3)).GetProperty("data").EnumerateArray());
    }

    [Fact]
    public async Task Identified_and_resolved_incidents_do_not_offer_alternative_devices()
    {
        var farm = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        using var owner = await Login(factory.SeedOwnerEmail);
        using var admin = await Login(factory.SeedAdminEmail);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var active = await SeedPaperGatewayAsync(db, farm.FarmId);
        var rental = await db.Set<ElectronicRental>().SingleAsync(x => x.Id == farm.ElectronicRentalId);
        rental.ActivatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var stockSerialId = await db.Set<InstallationDeviceSetup>().Where(x => x.SensorNodeId == farm.ZoneBNodeId)
            .Select(x => x.StockSerialId).SingleAsync();

        var known = await Data(await owner.PostAsJsonAsync(IntakePath, new
        {
            rentalDeviceAssignmentId = active.Id, description = "Mất kết nối"
        }));
        var installed = await Data(await owner.PostAsJsonAsync(IntakePath, new
        {
            rentalContractId = farm.ContractId, stockSerialId, description = "Cảm biến mất kết nối"
        }));
        var unresolvedPath = await ReportUnknownDeviceAsync(owner, farm.FarmId);
        var unresolved = await Data(await admin.GetAsync(unresolvedPath));
        var id = unresolved.GetProperty("id").GetInt32();
        Assert.Single((await Data(await admin.GetAsync(unresolvedPath + "/eligible-assignments"))).EnumerateArray());
        await db.DeviceIncidents.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(i => i.Status, DeviceIncidentStatus.RESOLVED));
        foreach (var incident in new[] { known, installed, unresolved })
        {
            var options = await Data(await admin.GetAsync($"{IntakePath}/{incident.GetProperty("id")}/eligible-assignments"));
            Assert.Empty(options.EnumerateArray());
        }
    }

    [Fact]
    public async Task Eligible_assignments_require_an_administrator_a_valid_page_and_an_existing_incident()
    {
        var farm = await SeedActivatedIncidentFarmAsync();
        using var admin = await Login(factory.SeedAdminEmail);
        using var owner = await Login(factory.SeedOwnerEmail);
        var (email, _) = await CreateAssignmentTechnicianAsync(admin);
        using var technician = await Login(email);
        using var anonymous = factory.CreateApiClient();
        var path = await ReportUnknownDeviceAsync(owner, farm.FarmId) + "/eligible-assignments";

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{IntakePath}/{int.MaxValue}/eligible-assignments")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync(path + "?page=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync(path + "?pageSize=101")).StatusCode);
        using var response = await admin.GetAsync(path);
        response.EnsureSuccessStatusCode();
        var empty = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(empty.GetProperty("data").EnumerateArray());
        Assert.Equal(0, empty.GetProperty("pagination").GetProperty("totalItems").GetInt32());
    }

    [Fact]
    public async Task Job_creation_rechecks_the_selected_assignment_and_preserves_the_report()
    {
        var farm = await SeedActivatedIncidentFarmAsync();
        using var admin = await Login(factory.SeedAdminEmail);
        using var owner = await Login(factory.SeedOwnerEmail);
        var (_, technicianId) = await CreateAssignmentTechnicianAsync(admin);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stale = await SeedPaperGatewayAsync(db, farm.FarmId);
        var available = await SeedPaperGatewayAsync(db, farm.FarmId);
        var path = await ReportUnknownDeviceAsync(owner, farm.FarmId);
        var listPath = path + "/eligible-assignments";
        var before = await Data(await owner.GetAsync(path));
        var incidentId = before.GetProperty("id").GetInt32();
        var options = await Data(await admin.GetAsync(listPath));
        var selected = options[0].GetProperty("id").GetInt32();
        Assert.Equal(stale.Id, selected);
        var request = new { type = "REPAIR", technicianId, departureAt = DateTimeOffset.UtcNow.AddDays(2).AddMinutes(-30), scheduledAt = DateTimeOffset.UtcNow.AddDays(2), scheduledEndAt = DateTimeOffset.UtcNow.AddDays(2).AddHours(2),
            rentalDeviceAssignmentId = selected, note = "Kiểm tra thiết bị tại vườn" };
        stale.ReturnedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        using var denied = await admin.PostAsJsonAsync(path + "/jobs", request);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, denied.StatusCode);
        var error = await denied.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Chọn thiết bị hiện thuộc nông trại đã báo sự cố.", error.GetProperty("message").GetString());
        Assert.False(await db.ServiceJobs.AnyAsync(x => x.IncidentId == incidentId));
        var refreshed = Assert.Single((await Data(await admin.GetAsync(listPath))).EnumerateArray());
        Assert.Equal(available.Id, refreshed.GetProperty("id").GetInt32());
        var valid = request with { rentalDeviceAssignmentId = available.Id };
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(path + "/jobs", valid)).StatusCode);
        using var created = await admin.PostAsJsonAsync(path + "/jobs", valid);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var job = await db.ServiceJobs.SingleAsync(x => x.IncidentId == incidentId);
        Assert.Equal(available.Id, job.RentalDeviceAssignmentId);
        var after = await Data(await owner.GetAsync(path));
        Assert.Equal(job.Id, after.GetProperty("serviceJobId").GetInt32());
        foreach (var field in new[] { "farmId", "description", "rentalDeviceAssignmentId", "deviceCode", "status" })
            Assert.Equal(before.GetProperty(field).GetRawText(), after.GetProperty(field).GetRawText());
        Assert.Empty((await Data(await admin.GetAsync(listPath))).EnumerateArray());
    }

    private async Task<RentalEntitlementTests.Mf01Fixture> SeedActivatedIncidentFarmAsync()
    {
        var farm = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rental = await db.Set<ElectronicRental>().SingleAsync(x => x.Id == farm.ElectronicRentalId);
        rental.ActivatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        return farm;
    }

    private static async Task<string> ReportUnknownDeviceAsync(HttpClient owner, int farmId)
    {
        var report = await Data(await owner.PostAsJsonAsync(IntakePath, new { farmId, description = "Thiết bị mất kết nối" }));
        return $"{IntakePath}/{report.GetProperty("id")}";
    }

    private async Task<(string Email, int Id)> CreateAssignmentTechnicianAsync(HttpClient admin)
    {
        var email = $"assignment-{Guid.NewGuid():N}@example.test";
        var user = await Data(await factory.CreateFixtureUserAsync(admin, new
        {
            email, password = "Test-password-123!", fullName = "Assignment technician", roles = new[] { "Technician" }
        }));
        return (email, user.GetProperty("id").GetInt32());
    }

    private async Task<RentalDeviceAssignment> SeedPaperGatewayAsync(AppDbContext db, int farmId)
    {
        var gateway = new Gateway { Code = Guid.NewGuid().ToString("N"), Name = "Cổng kết nối", GatewayType = "ESP32",
            CreatedAt = DateTimeOffset.UtcNow };
        db.Gateways.Add(gateway);
        await db.SaveChangesAsync();
        await factory.SeedRentalAsync(farmId, null, gateway.Id);
        return await db.RentalDeviceAssignments.Include(x => x.Contract).SingleAsync(x => x.GatewayId == gateway.Id);
    }
}
