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

    [Fact]
    public async Task Quantity_review_preserves_returned_versions_and_records_only_one_admin_decision_per_version()
    {
        await SeedStockAsync();
        using var admin = await LoginAsync(factory.SeedAdminEmail);
        var secondEmail = $"disabled@{factory.SeedAccountDomain}";
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var secondAdmin = await db.Users.SingleAsync(u => u.Email == secondEmail);
            secondAdmin.IsActive = true;
            await db.SaveChangesAsync();
        }
        using var second = await LoginAsync(secondEmail);
        using var technician = await LoginAsync(TechnicianEmail);
        using var other = await LoginAsync(NextTechnicianEmail);
        var submitted = await DataAsync(await technician.PostAsJsonAsync(Path, Request));
        var path = Path + "/" + submitted.GetProperty("id").GetInt32();
        var review = path + "/quantity-review";
        var correction = new ReviseServiceMaterialRequest(1, "Chỉ cần một cảm biến.", [new(productId, 1)]);
        var returned = new ReviewMaterialQuantity(1, false, "Kiểm tra lại số lượng.");
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.PostAsJsonAsync(review, returned)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(review, returned with { Reason = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(review, new { expectedVersion = 1 })).StatusCode);
        var result = await DataAsync(await admin.PostAsJsonAsync(review, returned));
        Assert.Equal("QuantityReturned", result.GetProperty("status").GetString());
        Assert.Equal(2, result.GetProperty("revision").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync(path + "/versions", correction)).StatusCode);
        var revised = await DataAsync(await technician.PostAsJsonAsync(path + "/versions", correction));
        Assert.Equal("QuantityPending", revised.GetProperty("status").GetString());
        Assert.Equal(3, revised.GetProperty("revision").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await technician.PostAsJsonAsync(path + "/versions", correction)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(review, returned)).StatusCode);
        var approve = new ReviewMaterialQuantity(2, true, null);
        var results = await Task.WhenAll(admin.PostAsJsonAsync(review, approve), second.PostAsJsonAsync(review, approve));
        using var winner = Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        using var rejected = Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        var reviewer = winner == results[0] ? admin : second;
        var accepted = await DataAsync(winner);
        Assert.Equal("QuantityApproved", accepted.GetProperty("status").GetString());
        Assert.Equal(4, accepted.GetProperty("revision").GetInt32());
        Assert.Equal(accepted.GetRawText(), (await DataAsync(await reviewer.PostAsJsonAsync(review, approve))).GetRawText());
        Assert.Equal(accepted.GetRawText(), (await DataAsync(await technician.GetAsync(path))).GetRawText());
        var versions = accepted.GetProperty("versions");
        Assert.Equal(2, versions.GetArrayLength());
        Assert.Equal(2, versions[0].GetProperty("lines").GetArrayLength());
        var firstReview = versions[0].GetProperty("quantityReview");
        Assert.False(firstReview.GetProperty("approved").GetBoolean());
        Assert.Equal(returned.Reason, firstReview.GetProperty("reason").GetString());
        Assert.True(versions[1].GetProperty("quantityReview").GetProperty("approved").GetBoolean());
        var stock = (await DataAsync(await admin.GetAsync("/api/admin/inventory/products"))).EnumerateArray();
        Assert.Equal(1, stock.Single(p => p.GetProperty("id").GetInt32() == productId).GetProperty("heldQuantity").GetInt32());
        Assert.Equal(0, stock.Single(p => p.GetProperty("id").GetInt32() == secondProductId).GetProperty("heldQuantity").GetInt32());
    }

    [Fact]
    public async Task Concurrent_quantity_reviews_on_different_jobs_reserve_the_last_unit_in_the_shared_catalog_once()
    {
        await SeedStockAsync();
        using var admin = await LoginAsync(factory.SeedAdminEmail);
        using var technician = await LoginAsync(TechnicianEmail);
        using var engineer = await LoginAsync(factory.SeedEngineerEmail);
        const string catalogPath = "/api/consultations/rental-catalog";
        async Task<int[]> CatalogAvailability() =>
            (await DataAsync(await engineer.GetAsync(catalogPath))).EnumerateArray().Where(p => p.GetProperty("sku").GetString() == "MF03-S")
                .Select(p => p.GetProperty("availableQuantity").GetInt32()).ToArray();
        Assert.Equal(new[] { 1 }, await CatalogAvailability());
        var request = Request with { Lines = [new(secondProductId, 1), new(productId, 1)] };
        async Task<string> Submit(int job)
        {
            var collection = $"/api/service-jobs/{job}/material-requests";
            var data = await DataAsync(await technician.PostAsJsonAsync(collection, request));
            return collection + "/" + data.GetProperty("id").GetInt32();
        }
        var paths = new[] { await Submit(jobId), await Submit(otherJobId) };
        var approve = new ReviewMaterialQuantity(1, true, null);
        var results = await Task.WhenAll(paths.Select(path => admin.PostAsJsonAsync(path + "/quantity-review", approve)));
        using var winner = Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        using var loser = Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        var error = (await loser.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString();
        Assert.Contains("MF03-S", error);
        Assert.Contains("khả dụng 0", error);
        var pending = await DataAsync(await technician.GetAsync(paths[Array.IndexOf(results, loser)]));
        Assert.Equal("QuantityPending", pending.GetProperty("status").GetString());
        Assert.Equal(1, pending.GetProperty("revision").GetInt32());
        Assert.Equal(JsonValueKind.Null, pending.GetProperty("versions")[0].GetProperty("quantityReview").ValueKind);
        Assert.Empty(await CatalogAvailability());
        var stock = (await DataAsync(await admin.GetAsync("/api/admin/inventory/products"))).EnumerateArray();
        var secondSku = stock.Single(p => p.GetProperty("id").GetInt32() == secondProductId);
        Assert.Equal(1, secondSku.GetProperty("availableQuantity").GetInt32());
        Assert.Equal(1, secondSku.GetProperty("heldQuantity").GetInt32());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Set<ServiceMaterialDecision>().CountAsync());
        Assert.Equal(3, await db.Set<InventoryDevice>().CountAsync(d => d.Status == InventoryDeviceStatus.Available));
        Assert.False(await db.Set<StockMovement>().AnyAsync());
        Assert.False(await db.Set<ServiceMaterialSerial>().AnyAsync());
    }

    private async Task SeedStockAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        var adminId = await db.Users.Where(u => u.Email == factory.SeedAdminEmail).Select(u => u.Id).SingleAsync();
        var import = new StockImport { ActorId = adminId, CreatedAt = now };
        foreach (var typeId in new[] { productId, secondProductId, secondProductId })
            import.Devices.Add(new InventoryDevice { ProductId = typeId, DeviceCode = $"MF03-{import.Devices.Count}",
                ImportDate = DateOnly.FromDateTime(now.UtcDateTime) });
        db.Add(import);
        db.Add(new PublicContent { Kind = PublicContentKind.DEVICE, InventoryDeviceTypeId = productId, Sku = "MF03-S",
            Title = "Cảm biến", Published = true, AllowRental = true, EstimatedMonthlyRentVnd = 10000 });
        await db.SaveChangesAsync();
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
