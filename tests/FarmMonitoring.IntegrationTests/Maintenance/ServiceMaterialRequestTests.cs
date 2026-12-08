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

public sealed class ServiceMaterialRequestTests : IAsyncLifetime
{
    private readonly ApiFactory factory = new() { SeedAccountDomain = "example.test" };
    private const string TechnicianEmail = "material-tech@example.test";
    private const string NextTechnicianEmail = "next-material-tech@example.test";
    private int technicianId, nextTechnicianId, jobId, otherJobId, productId, secondProductId;
    private string Path => $"/api/service-jobs/{jobId}/material-requests";
    private CreateServiceMaterialRequest Request => new("mobile-1", "Thay cảm biến.",
        [new(productId, 2), new(secondProductId, 1)]);

    public async Task InitializeAsync()
    {
        await factory.InitializeAsync();
        using var admin = await LoginAsync(factory.SeedAdminEmail);
        technicianId = await CreateTechnicianAsync(admin, TechnicianEmail);
        nextTechnicianId = await CreateTechnicianAsync(admin, NextTechnicianEmail);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var owner = await db.Users.SingleAsync(x => x.Email == factory.SeedOwnerEmail);
        var now = DateTimeOffset.UtcNow;
        var farm = new Farm { Name = "Vườn kiểm thử", CreatedAt = now };
        var first = new InventoryDeviceType { Sku = "MF03-S", Title = "Cảm biến" };
        var second = new InventoryDeviceType { Sku = "MF03-G", Title = "Bộ kết nối" };
        db.AddRange(farm, first, second);
        await db.SaveChangesAsync();
        ServiceJob Job() => new()
        {
            Incident = new DeviceIncident { FarmId = farm.Id, ReporterId = owner.Id, ReportedAt = now, Description = "Mất tín hiệu." },
            TechnicianId = technicianId, Status = ServiceJobStatus.IN_PROGRESS,
            ScheduledAt = now, ScheduledEndAt = now.AddHours(2), CreatedAt = now
        };
        var job = Job();
        var other = Job();
        db.AddRange(job, other);
        await db.SaveChangesAsync();
        (jobId, otherJobId, productId, secondProductId) = (job.Id, other.Id, first.Id, second.Id);
    }

    public Task DisposeAsync() => factory.DisposeAsync().AsTask();

    [Fact]
    public async Task Concurrent_submissions_preserve_one_version_and_history_follows_current_assignment()
    {
        using var technician = await LoginAsync(TechnicianEmail);
        using var next = await LoginAsync(NextTechnicianEmail);
        using var admin = await LoginAsync(factory.SeedAdminEmail);
        using var owner = await LoginAsync(factory.SeedOwnerEmail);
        var retry = Request with { RequestId = " mobile-1 ", Reason = " Thay cảm biến. ", Lines = Request.Lines.Reverse().ToArray() };
        var replies = await Task.WhenAll(technician.PostAsJsonAsync(Path, Request), technician.PostAsJsonAsync(Path, retry));
        using var created = Assert.Single(replies, x => x.StatusCode == HttpStatusCode.Created);
        using var replayed = Assert.Single(replies, x => x.StatusCode == HttpStatusCode.OK);
        var detail = await DataAsync(created);
        var id = detail.GetProperty("id").GetInt32();
        var url = Path + "/" + id;
        Assert.EndsWith(url, created.Headers.Location!.ToString());
        Assert.Equal(detail.GetRawText(), (await DataAsync(replayed)).GetRawText());
        Assert.Equal("QuantityPending", detail.GetProperty("status").GetString());
        Assert.Equal(1, detail.GetProperty("revision").GetInt32());
        var original = Assert.Single(detail.GetProperty("versions").EnumerateArray());
        Assert.Equal(1, original.GetProperty("version").GetInt32());
        Assert.Equal(technicianId, original.GetProperty("submittedById").GetInt32());
        Assert.NotEqual(default, original.GetProperty("submittedAt").GetDateTimeOffset());
        Assert.Equal("Thay cảm biến.", original.GetProperty("reason").GetString());
        var line = Assert.Single(original.GetProperty("lines").EnumerateArray(), x => x.GetProperty("productId").GetInt32() == productId);
        Assert.Equal("MF03-S", line.GetProperty("sku").GetString());
        Assert.Equal(2, line.GetProperty("quantity").GetInt32());
        Assert.Equal(id, Assert.Single((await DataAsync(await admin.GetAsync(Path + "?pageSize=1"))).EnumerateArray()).GetProperty("id").GetInt32());
        Assert.Equal(detail.GetRawText(), (await DataAsync(await technician.GetAsync(url))).GetRawText());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/service-jobs/{otherJobId}/material-requests/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await next.GetAsync(Path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await next.PostAsJsonAsync(Path, Request)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(Path, Request)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await technician.PostAsJsonAsync(Path, Request with { Lines = [new(productId, 1)] })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await technician.PostAsJsonAsync(Path, Request with { Reason = "Bổ sung." })).StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Set<ServiceMaterialRequest>().CountAsync());
        Assert.Equal(1, await db.Set<ServiceMaterialVersion>().CountAsync());
        Assert.Equal(2, await db.Set<ServiceMaterialLine>().CountAsync());
        Assert.False(await db.Set<StockMovement>().AnyAsync());
        var job = await db.ServiceJobs.SingleAsync(x => x.Id == jobId);
        job.TechnicianId = nextTechnicianId;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.PostAsJsonAsync(Path, Request)).StatusCode);
        Assert.Equal(detail.GetRawText(), (await DataAsync(await next.GetAsync(url))).GetRawText());
    }

    [Fact]
    public async Task Invalid_inputs_inactive_products_and_job_state_do_not_create_partial_requests()
    {
        using var technician = await LoginAsync(TechnicianEmail);
        async Task Expect(HttpStatusCode status, object body) =>
            Assert.Equal(status, (await technician.PostAsJsonAsync(Path, body)).StatusCode);
        await Expect(HttpStatusCode.BadRequest, Request with { RequestId = " " });
        await Expect(HttpStatusCode.BadRequest, Request with { Reason = " " });
        await Expect(HttpStatusCode.BadRequest, Request with { Lines = [] });
        await Expect(HttpStatusCode.BadRequest, new { Request.RequestId, Request.Reason, lines = new object?[] { null } });
        await Expect(HttpStatusCode.BadRequest, Request with { Lines = [new(productId, 0)] });
        await Expect(HttpStatusCode.BadRequest, Request with { Lines = [new(productId, 1), new(productId, 2)] });
        await Expect(HttpStatusCode.UnprocessableEntity, Request with { Lines = [new(int.MaxValue, 1)] });

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var product = await db.Set<InventoryDeviceType>().SingleAsync(x => x.Id == secondProductId);
        var job = await db.ServiceJobs.SingleAsync(x => x.Id == jobId);
        product.Active = false;
        await db.SaveChangesAsync();
        await Expect(HttpStatusCode.UnprocessableEntity, Request);
        product.Active = true;
        job.Status = ServiceJobStatus.ASSIGNED;
        await db.SaveChangesAsync();
        await Expect(HttpStatusCode.Conflict, Request);
        Assert.False(await db.Set<ServiceMaterialRequest>().AnyAsync());
        Assert.False(await db.Set<ServiceMaterialVersion>().AnyAsync());
        Assert.False(await db.Set<ServiceMaterialLine>().AnyAsync());
        job.Status = ServiceJobStatus.REWORK;
        await db.SaveChangesAsync();
        await Expect(HttpStatusCode.Created, Request);
        job.Status = ServiceJobStatus.CLOSED;
        product.Active = false;
        await db.SaveChangesAsync();
        await Expect(HttpStatusCode.OK, Request);
        await Expect(HttpStatusCode.Conflict, Request with { RequestId = "mobile-2" });
        Assert.Equal(1, await db.Set<ServiceMaterialRequest>().CountAsync());
    }

    private async Task<int> CreateTechnicianAsync(HttpClient admin, string email)
    {
        using var result = await factory.CreateFixtureUserAsync(admin,
            new { email, fullName = "Kỹ thuật viên", password = "Test-password-123!", roles = new[] { "Technician" } });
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
