using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public sealed partial class ServiceMaterialRequestTests : IAsyncLifetime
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
    public async Task Product_options_are_active_inventory_types_for_the_assigned_technician()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Set<InventoryDeviceType>().Where(p => p.Id == secondProductId)
            .ExecuteUpdateAsync(update => update.SetProperty(p => p.Active, false));
        using var assigned = await LoginAsync(TechnicianEmail);
        using var other = await LoginAsync(NextTechnicianEmail);
        var path = Path + "/products";
        var options = (await DataAsync(await assigned.GetAsync(path))).EnumerateArray().ToArray();
        Assert.Contains(options, p => p.GetProperty("productId").GetInt32() == productId && p.GetProperty("sku").GetString() == "MF03-S");
        Assert.DoesNotContain(options, p => p.GetProperty("productId").GetInt32() == secondProductId);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(path)).StatusCode);
    }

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

    [Fact]
    public async Task Serial_review_rechecks_all_devices_and_issues_each_selected_serial_once()
    {
        await SeedStockAsync();
        using var admin = await LoginAsync(factory.SeedAdminEmail);
        using var technician = await LoginAsync(TechnicianEmail);
        var path = await ApproveQuantitiesAsync(admin, technician, jobId, [new(productId, 1), new(secondProductId, 1)]);
        var select = new SelectMaterialSerials(1, [new(productId, "MF03-0"), new(secondProductId, "MF03-1")]);
        var serials = path + "/serials";
        var review = path + "/issue-review";
        var approve = new ReviewMaterialQuantity(1, true, null);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(serials, select)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await technician.PostAsJsonAsync(serials, select with
            { Serials = [new(productId, "MF03-0"), new(secondProductId, " MF03-0 ")] })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await technician.PostAsJsonAsync(serials, select with
            { Serials = [new(productId, "MF03-0")] })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await technician.PostAsJsonAsync(serials, select with
            { Serials = [new(productId, "MF03-0"), new(secondProductId, "MF03-absent")] })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await technician.PostAsJsonAsync(serials, select with
            { Serials = [new(productId, "MF03-1"), new(secondProductId, "MF03-0")] })).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Set<ServiceMaterialSerial>().AnyAsync());
        var pending = await DataAsync(await technician.PostAsJsonAsync(serials, select));
        Assert.Equal("IssuePending", pending.GetProperty("status").GetString());
        Assert.Equal(pending.GetRawText(), (await DataAsync(await technician.PostAsJsonAsync(serials, select))).GetRawText());
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.PostAsJsonAsync(review, approve)).StatusCode);
        var device = await db.Set<InventoryDevice>().SingleAsync(d => d.DeviceCode == "MF03-1");
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"/api/admin/inventory/devices/{device.Id}/status",
            new { status = InventoryDeviceStatus.Damaged, expectedStatus = InventoryDeviceStatus.Available, reason = "Kiểm kê thiết bị." })).StatusCode);
        // Simulate stale inventory from an external reconciliation after the technician's selection.
        device.Status = InventoryDeviceStatus.Issued;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(review, approve)).StatusCode);
        Assert.False(await db.Set<StockMovement>().AnyAsync());
        Assert.Equal(InventoryDeviceStatus.Available, await db.Set<InventoryDevice>().Where(d => d.DeviceCode == "MF03-0").Select(d => d.Status).SingleAsync());
        Assert.False(await db.Set<ServiceMaterialDecision>().AnyAsync(d => d.Stage == ServiceMaterialReviewStage.Issue));
        var returned = await DataAsync(await admin.PostAsJsonAsync(review, approve with { Approve = false, Reason = "Đổi serial thứ hai." }));
        Assert.Equal("IssueReturned", returned.GetProperty("status").GetString());
        Assert.Equal(2, await db.Set<ServiceMaterialSerial>().CountAsync(s => s.ReleasedAt != null));
        var stock = (await DataAsync(await admin.GetAsync("/api/admin/inventory/products"))).EnumerateArray();
        Assert.Equal(1, stock.Single(p => p.GetProperty("id").GetInt32() == productId).GetProperty("heldQuantity").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await technician.PostAsJsonAsync(serials, select with { ExpectedVersion = 2 })).StatusCode);
        var replacement = new SelectMaterialSerials(2, [new(productId, "MF03-0"), new(secondProductId, "MF03-2")]);
        await DataAsync(await technician.PostAsJsonAsync(serials, replacement));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(review, approve)).StatusCode);
        var finalReview = approve with { ExpectedVersion = 2 };
        var replies = await Task.WhenAll(admin.PostAsJsonAsync(review, finalReview), admin.PostAsJsonAsync(review, finalReview));
        var issued = await DataAsync(replies[0]);
        Assert.Equal(issued.GetRawText(), (await DataAsync(replies[1])).GetRawText());
        Assert.Equal("Issued", issued.GetProperty("status").GetString());
        var versions = issued.GetProperty("versions");
        Assert.Equal("Đổi serial thứ hai.", versions[0].GetProperty("issueReview").GetProperty("reason").GetString());
        Assert.True(versions[1].GetProperty("issueReview").GetProperty("approved").GetBoolean());
        var movements = await db.Set<StockMovement>().Include(m => m.Device).OrderBy(m => m.Device.DeviceCode).ToArrayAsync();
        Assert.Equal(new[] { "MF03-0", "MF03-2" }, movements.Select(m => m.Device.DeviceCode));
        Assert.All(movements, m =>
        {
            Assert.NotNull(m.ServiceMaterialSerialId);
            Assert.Null(m.InstallationStockReportId);
            Assert.Equal(InventoryDeviceStatus.Available, m.PreviousStatus);
            Assert.Equal(InventoryDeviceStatus.Issued, m.Device.Status);
        });
        var links = versions[1].GetProperty("lines").EnumerateArray().SelectMany(l => l.GetProperty("serials").EnumerateArray())
            .Select(s => s.GetProperty("issueMovementId").GetInt32());
        Assert.Equal(movements.Select(m => m.Id).Order(), links.Order());
        stock = (await DataAsync(await admin.GetAsync("/api/admin/inventory/products"))).EnumerateArray();
        Assert.All(stock.Where(p => p.GetProperty("id").GetInt32() == productId || p.GetProperty("id").GetInt32() == secondProductId),
            p => Assert.Equal(0, p.GetProperty("heldQuantity").GetInt32()));
    }

    [Fact]
    public async Task Serial_selection_racing_across_jobs_claims_one_device_and_rejects_installation_claims()
    {
        await SeedStockAsync();
        using var admin = await LoginAsync(factory.SeedAdminEmail);
        using var first = await LoginAsync(TechnicianEmail);
        using var next = await LoginAsync(NextTechnicianEmail);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var other = await db.ServiceJobs.FindAsync(otherJobId);
        other!.TechnicianId = nextTechnicianId;
        await db.SaveChangesAsync();
        var left = await ApproveQuantitiesAsync(admin, first, jobId, [new(secondProductId, 1)]);
        var right = await ApproveQuantitiesAsync(admin, next, otherJobId, [new(secondProductId, 1)]);
        var selection = new SelectMaterialSerials(1, [new(secondProductId, "MF03-1")]);
        var replies = await Task.WhenAll(first.PostAsJsonAsync(left + "/serials", selection), next.PostAsJsonAsync(right + "/serials", selection));
        Assert.Single(replies, r => r.StatusCode == HttpStatusCode.OK);
        var rejected = Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(1, await db.Set<ServiceMaterialSerial>().CountAsync(s => s.ReleasedAt == null));
        var loser = rejected == replies[0] ? first : next;
        var path = rejected == replies[0] ? left : right;
        var graph = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        var reportId = await db.Set<InstallationStockSerial>().Where(s => s.Id == graph.ZoneASerialId).Select(s => s.ReportId).SingleAsync();
        var deviceId = await db.Set<InventoryDevice>().Where(d => d.DeviceCode == "MF03-2").Select(d => d.Id).SingleAsync();
        db.Add(new InstallationStockSerial { ReportId = reportId, InventoryDeviceId = deviceId });
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await loser.PostAsJsonAsync(path + "/serials", selection with
            { Serials = [new(secondProductId, "MF03-2")] })).StatusCode);
        Assert.Equal("QuantityApproved", (await DataAsync(await loser.GetAsync(path))).GetProperty("status").GetString());
        Assert.False(await db.Set<StockMovement>().AnyAsync(m => m.ServiceMaterialSerialId != null));
    }

    [Fact]
    public async Task Cancellation_releases_pending_serials_and_quantities_once_under_the_current_revision()
    {
        await SeedStockAsync();
        using var admin = await LoginAsync(factory.SeedAdminEmail);
        using var technician = await LoginAsync(TechnicianEmail);
        using var other = await LoginAsync(NextTechnicianEmail);
        var path = await ApproveQuantitiesAsync(admin, technician, jobId, [new(productId, 1)]);
        var pending = await DataAsync(await technician.PostAsJsonAsync(path + "/serials",
            new SelectMaterialSerials(1, [new(productId, "MF03-0")])));
        var cancel = new CancelServiceMaterial(pending.GetProperty("revision").GetInt32(), "Không cần cấp vật tư.");
        var url = path + "/cancel";
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync(url, cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(url, cancel with { Reason = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await technician.PostAsJsonAsync(url, cancel with { ExpectedRevision = 1 })).StatusCode);
        var replies = await Task.WhenAll(technician.PostAsJsonAsync(url, cancel), technician.PostAsJsonAsync(url, cancel));
        var cancelled = await DataAsync(replies[0]);
        Assert.Equal(cancelled.GetRawText(), (await DataAsync(replies[1])).GetRawText());
        Assert.Equal("Cancelled", cancelled.GetProperty("status").GetString());
        Assert.Equal(technicianId, cancelled.GetProperty("disposition").GetProperty("actorId").GetInt32());
        Assert.Equal(cancel.Reason, cancelled.GetProperty("disposition").GetProperty("reason").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(url, cancel)).StatusCode);
        var stock = (await DataAsync(await admin.GetAsync("/api/admin/inventory/products"))).EnumerateArray();
        Assert.Equal(0, stock.Single(p => p.GetProperty("id").GetInt32() == productId).GetProperty("heldQuantity").GetInt32());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.NotNull((await db.Set<ServiceMaterialSerial>().SingleAsync()).ReleasedAt);
        Assert.False(await db.Set<StockMovement>().AnyAsync());
    }

    [Fact]
    public async Task Reassignment_returns_the_selection_and_closure_releases_only_unissued_materials()
    {
        await SeedStockAsync();
        using var admin = await LoginAsync(factory.SeedAdminEmail);
        using var technician = await LoginAsync(TechnicianEmail);
        using var next = await LoginAsync(NextTechnicianEmail);
        var farm = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var setup = await db.Set<InstallationDeviceSetup>().SingleAsync(s => s.SensorNodeId == farm.ZoneBNodeId);
        var job = await db.ServiceJobs.Include(j => j.Incident).SingleAsync(j => j.Id == jobId);
        job.Incident!.FarmId = farm.FarmId;
        job.Incident.ReporterId = farm.OwnerId;
        job.Incident.ElectronicRentalId = farm.ElectronicRentalId;
        job.Incident.InstallationSetupId = setup.Id;
        job.Incident.InstalledZoneId = farm.ZoneBId;
        (await db.Set<ElectronicRental>().FindAsync(farm.ElectronicRentalId))!.ActivatedAt = DateTimeOffset.UtcNow;
        var allocation = new InstallationDeviceAllocation { JobId = farm.JobId, ProposalLineId = farm.ZoneALineId,
            UavId = farm.UavId, Code = "MF01-UAV", Name = "UAV", AllocatedByUserId = farm.AdminId, AllocatedAt = DateTimeOffset.UtcNow };
        db.InstallationDeviceAllocations.Add(allocation);
        await db.SaveChangesAsync();
        db.RentalDeviceAssignments.Add(new RentalDeviceAssignment { ContractId = farm.ContractId,
            InstallationAllocationId = allocation.Id, UavId = farm.UavId, Code = allocation.Code, Name = allocation.Name });
        await db.SaveChangesAsync();

        var path = await ApproveQuantitiesAsync(admin, technician, jobId, [new(productId, 1)]);
        var selection = new SelectMaterialSerials(1, [new(productId, "MF03-0")]);
        await DataAsync(await technician.PostAsJsonAsync(path + "/serials", selection));
        var jobPath = $"/api/service-jobs/{jobId}";
        var assigned = await DataAsync(await admin.PostAsJsonAsync(jobPath + "/assignment", new
        {
            expectedRevision = job.Revision, type = job.Type.ToString(), technicianId = nextTechnicianId,
            departureAt = DateTimeOffset.UtcNow.AddDays(2).AddMinutes(-30), scheduledAt = DateTimeOffset.UtcNow.AddDays(2), scheduledEndAt = DateTimeOffset.UtcNow.AddDays(2).AddHours(2), note = "Bàn giao công việc."
        }));
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.GetAsync(path)).StatusCode);
        var returned = await DataAsync(await next.GetAsync(path));
        Assert.Equal("IssueReturned", returned.GetProperty("status").GetString());
        Assert.NotNull((await db.Set<ServiceMaterialSerial>().AsNoTracking().SingleAsync()).ReleasedAt);
        var acceptedJob = await DataAsync(await next.PostAsJsonAsync(jobPath + "/assignment-response", new { accept = true, expectedRevision = assigned.GetProperty("revision").GetInt32() }));
        await DataAsync(await next.PostAsJsonAsync(jobPath + "/start", new { expectedRevision = acceptedJob.GetProperty("revision").GetInt32() }));
        await DataAsync(await next.PostAsJsonAsync(path + "/serials", selection with { ExpectedVersion = 2 }));
        var assignments = db.RentalDeviceAssignments.OrderBy(a => a.Id)
            .Select(a => new { a.Id, a.ContractId, a.InstallationAllocationId, a.SensorNodeId, a.UavId, a.GatewayId, a.ReturnedAt });
        var zoneSerials = db.Set<RentalInstalledSerial>().OrderBy(s => s.Id)
            .Select(s => new { s.Id, s.RentalZoneId, s.SetupId, s.Setup.StockSerial.InventoryDeviceId });
        var farmSerials = db.Set<ElectronicRentalFarmSerial>().OrderBy(s => s.Id)
            .Select(s => new { s.Id, s.ElectronicRentalId, s.SetupId, s.Setup.StockSerial.InventoryDeviceId });
        var assignedBefore = await assignments.ToArrayAsync();
        var zoneBefore = await zoneSerials.ToArrayAsync();
        var farmBefore = await farmSerials.ToArrayAsync();
        Assert.Single(assignedBefore);
        Assert.Equal(2, zoneBefore.Length);
        Assert.Equal(2, farmBefore.Length);
        var missions = scope.ServiceProvider.GetRequiredService<IMissionRepository>();
        async Task CheckMissionAccessAsync()
        {
            var mission = new Mission { FarmId = farm.FarmId, CreatedByUserId = farm.OwnerId,
                UavId = farm.UavId, GatewayId = farm.GatewayId };
            await missions.EnsureRentalAsync(mission, DateTimeOffset.UtcNow, default);
            mission.FarmId = farm.OtherFarmId;
            await Assert.ThrowsAsync<BusinessRuleException>(() => missions.EnsureRentalAsync(mission, DateTimeOffset.UtcNow, default));
        }
        await CheckMissionAccessAsync();
        var issued = await DataAsync(await admin.PostAsJsonAsync(path + "/issue-review", new ReviewMaterialQuantity(2, true, null)));
        Assert.Equal(assignedBefore, await assignments.ToArrayAsync());
        Assert.Equal(zoneBefore, await zoneSerials.ToArrayAsync());
        Assert.Equal(farmBefore, await farmSerials.ToArrayAsync());
        await CheckMissionAccessAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await next.PostAsJsonAsync(path + "/cancel",
            new CancelServiceMaterial(issued.GetProperty("revision").GetInt32(), "Hủy sau xuất."))).StatusCode);
        var pending = await ApproveQuantitiesAsync(admin, next, jobId, [new(secondProductId, 1)], "other-request");
        await DataAsync(await next.PostAsJsonAsync(pending + "/serials", new SelectMaterialSerials(1, [new(secondProductId, "MF03-1")])));

        // Stage an owner-confirmed report, then close through the ordinary Admin endpoint.
        await db.Entry(job).ReloadAsync();
        job.Status = ServiceJobStatus.OWNER_CONFIRMED;
        var report = new ServiceReport { JobId = jobId, Revision = 1, TechnicianId = nextTechnicianId,
            CreatedAt = DateTimeOffset.UtcNow, ConfirmedByUserId = farm.OwnerId, ConfirmedAt = DateTimeOffset.UtcNow,
            PaperworkJson = "[]", ConnectivityPassed = true, OperationPassed = true };
        db.Add(report);
        await db.SaveChangesAsync();
        await DataAsync(await admin.PostAsJsonAsync(jobPath + "/approve", new { expectedRevision = job.Revision, reportId = report.Id, note = "Đồng ý đóng việc." }));
        var closed = await DataAsync(await next.GetAsync(pending));
        Assert.Equal("Cancelled", closed.GetProperty("status").GetString());
        Assert.Equal("JobClosedCancellation", closed.GetProperty("disposition").GetProperty("kind").GetString());
        var reconciliation = await DataAsync(await admin.GetAsync(path));
        Assert.Equal("Issued", reconciliation.GetProperty("status").GetString());
        Assert.Equal("ReconciliationRequired", reconciliation.GetProperty("disposition").GetProperty("kind").GetString());
        var movements = await db.Set<StockMovement>().Include(m => m.Device).Where(m => m.ServiceMaterialSerialId != null).ToArrayAsync();
        Assert.Equal(InventoryDeviceStatus.Issued, Assert.Single(movements).Device.Status);
        var stock = (await DataAsync(await admin.GetAsync("/api/admin/inventory/products"))).EnumerateArray();
        Assert.Equal(0, stock.Single(p => p.GetProperty("id").GetInt32() == secondProductId).GetProperty("heldQuantity").GetInt32());
        Assert.Equal(1, await db.Set<ServiceMaterialSerial>().CountAsync(s => s.ReleasedAt == null));
    }

    private async Task<string> ApproveQuantitiesAsync(HttpClient admin, HttpClient technician, int job, MaterialQuantity[] quantities, string requestId = "mobile-1")
    {
        var collection = $"/api/service-jobs/{job}/material-requests";
        var created = await DataAsync(await technician.PostAsJsonAsync(collection, Request with { RequestId = requestId, Lines = quantities }));
        var path = collection + "/" + created.GetProperty("id").GetInt32();
        await DataAsync(await admin.PostAsJsonAsync(path + "/quantity-review", new ReviewMaterialQuantity(1, true, null)));
        return path;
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
