using System.Net.Http.Json;
using System.Net;
using System.Text.Json;
using ClosedXML.Excel;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class PublicContentApiTests(ApiFactory factory)
{
    [Fact]
    public async Task StockPublicationIsAtomicAndPreservesPriceHistory()
    {
        const string path = "/api/admin/public-devices";
        using var admin = factory.CreateApiClient();
        using var engineer = factory.CreateApiClient();
        async Task Login(HttpClient client, string email)
        {
            var result = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" });
            client.DefaultRequestHeaders.Authorization = new("Bearer", (await Data(result)).GetProperty("accessToken").GetString());
        }
        static async Task<JsonElement> Data(HttpResponseMessage response)
        {
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        }
        await Login(admin, "admin@example.com");
        await Login(engineer, "engineer@example.com");
        var sku = Guid.NewGuid().ToString("N").ToUpperInvariant();
        const string specs = "Dải đo kiểm thử";
        await Data(await admin.PostAsJsonAsync("/api/admin/inventory/imports", new { quantity = 1, entries = new[] {
            new { sku, batchCode = "LOT", title = "Sensor", measurements = new[] { "Độ ẩm đất" }, technicalSpecifications = specs, purchasePrice = 39000 }
        } }));
        async Task<JsonElement> Stock() => (await Data(await admin.GetAsync("/api/admin/inventory/products")))
            .EnumerateArray().Single(x => x.GetProperty("sku").GetString() == sku);
        var typeId = (await Stock()).GetProperty("id").GetInt32();
        var image = new { contentType = "image/png", dataBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=" };
        var create = new { expectedRevision = 0, kind = "DEVICE", title = "Sensor", inventoryDeviceTypeId = typeId, body = "Mô tả",
            estimatedMonthlyRentVnd = 12000, publishOnSave = true, technicalSpecifications = specs, confirmSpecifications = false, image };
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path, create)).StatusCode);
        var failed = await Stock();
        Assert.False(failed.GetProperty("hasImage").GetBoolean());
        Assert.Equal(JsonValueKind.Null, failed.GetProperty("publicContentId").ValueKind);
        var saved = await Data(await admin.PostAsJsonAsync(path, create with { confirmSpecifications = true }));
        Assert.True(saved.GetProperty("published").GetBoolean());
        var id = saved.GetProperty("id").GetInt32();
        var item = path + "/" + id;
        var edit = new { kind = "DEVICE", title = "Sensor", inventoryDeviceTypeId = typeId, expectedRevision = 1,
            body = "Cập nhật", estimatedMonthlyRentVnd = 15000, technicalSpecifications = specs };
        await Data(await admin.PutAsJsonAsync(item, edit));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(item, edit)).StatusCode);
        async Task CheckCatalog(bool visible)
        {
            foreach (var response in new[] { await admin.GetAsync("/api/public-devices"), await engineer.GetAsync("/api/consultations/rental-catalog") })
            {
                var rows = (await Data(response)).EnumerateArray().Where(x => x.GetProperty("id").GetInt32() == id);
                if (!visible) { Assert.Empty(rows); continue; }
                var row = Assert.Single(rows);
                Assert.Equal(15000, row.GetProperty("estimatedMonthlyRentVnd").GetDecimal());
                Assert.False(row.TryGetProperty("purchasePrice", out _));
            }
        }
        await CheckCatalog(true);
        await Data(await admin.PostAsJsonAsync(item + "/unpublish", new { expectedRevision = 2 }));
        await CheckCatalog(false);
        var hidden = await Stock();
        Assert.Equal("Cập nhật", hidden.GetProperty("publicDescription").GetString());
        Assert.Equal(15000, hidden.GetProperty("estimatedMonthlyRentVnd").GetDecimal());
        var restore = create with { expectedRevision = 3, image = null!, confirmSpecifications = true, body = "Cập nhật", estimatedMonthlyRentVnd = 15000 };
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(item, restore with { confirmSpecifications = false, estimatedMonthlyRentVnd = 999 })).StatusCode);
        Assert.Equal(15000, (await Stock()).GetProperty("estimatedMonthlyRentVnd").GetDecimal());
        await Data(await admin.PutAsJsonAsync(item, restore));
        await CheckCatalog(true);
        Assert.Equal(39000, (await Stock()).GetProperty("purchaseTotal").GetDecimal());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Null((await db.PublicContent.SingleAsync(x => x.Id == id)).Image);
        Assert.Equal(new decimal?[] { 12000, 15000, 15000, 15000 }, await db.Set<PublicPriceVersion>()
            .Where(x => x.PublicContentId == id).OrderBy(x => x.Revision).Select(x => x.MonthlyRentVnd).ToArrayAsync());
    }

    [Fact]
    public async Task Admin_manages_publication_with_revision_checks_and_owner_is_denied()
    {
        const string path = "/api/admin/public-devices";
        using var client = factory.CreateApiClient();
        var sku = Guid.NewGuid().ToString("N").ToUpperInvariant();
        var body = new { expectedRevision = 0, kind = "DEVICE", title = "Rental sensor", body = "For field monitoring",
            inventoryDeviceTypeId = 1, estimatedMonthlyRentVnd = 12000 };
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(path, body)).StatusCode);
        async Task Login(string email)
        {
            var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" });
            response.EnsureSuccessStatusCode();
            var token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString();
            client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        }
        await Login("owner@example.com");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path, body)).StatusCode);
        await Login("admin@example.com");
        (await client.PostAsJsonAsync("/api/admin/inventory/imports", new { quantity = 1, entries = new[] {
            new { sku, batchCode = "LOT", title = "Rental sensor", measurements = new[] { "Độ ẩm đất" }, technicalSpecifications = "Dải đo kiểm thử", image = new { contentType = "image/png",
                dataBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=" } }
        } })).EnsureSuccessStatusCode();
        var inventory = await client.GetFromJsonAsync<JsonElement>("/api/admin/inventory/products");
        var typeId = inventory.GetProperty("data").EnumerateArray().Single(x => x.GetProperty("sku").GetString() == sku).GetProperty("id").GetInt32();
        async Task<bool> IsCandidate() => (await client.GetFromJsonAsync<JsonElement>("/api/admin/inventory/publication-candidates"))
            .GetProperty("data").EnumerateArray().Any(item => item.GetProperty("id").GetInt32() == typeId);
        Assert.True(await IsCandidate());
        var publishRequest = body with { inventoryDeviceTypeId = typeId };
        var concurrent = await Task.WhenAll(client.PostAsJsonAsync(path, publishRequest), client.PostAsJsonAsync(path, publishRequest));
        var created = Assert.Single(concurrent, response => response.IsSuccessStatusCode);
        var rejected = Assert.Single(concurrent, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Contains("Thiết bị này đã có bài đăng sản phẩm", (await rejected.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        created.EnsureSuccessStatusCode();
        Assert.False(await IsCandidate());
        var draft = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.False(draft.GetProperty("published").GetBoolean());
        Assert.True(draft.GetProperty("hasImage").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(path, new {
            body.expectedRevision, body.kind, body.title, body.body, inventoryDeviceTypeId = typeId,
            body.estimatedMonthlyRentVnd, removeImage = true
        })).StatusCode);
        var id = draft.GetProperty("id").GetInt32();
        var item = $"{path}/{id}";
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/public-devices/{id}")).StatusCode);
        async Task EditSpecifications(string specifications)
        {
            (await client.PutAsJsonAsync($"/api/admin/inventory/products/{typeId}", new {
                title = "Rental sensor", measurements = new[] { "Độ ẩm đất" }, technicalSpecifications = specifications
            })).EnsureSuccessStatusCode();
        }
        await EditSpecifications("");
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"{item}/publish",
            new { expectedRevision = 1, confirmSpecifications = true })).StatusCode);
        await EditSpecifications("Dải đo kiểm thử");
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"{item}/publish", new { expectedRevision = 1 })).StatusCode);
        (await client.PostAsJsonAsync($"{item}/publish", new { expectedRevision = 1, confirmSpecifications = true })).EnsureSuccessStatusCode();
        Assert.False(await IsCandidate());
        var detail = (await client.GetFromJsonAsync<JsonElement>($"/api/public-devices/{id}")).GetProperty("data");
        Assert.Equal("For field monitoring", detail.GetProperty("body").GetString());
        Assert.Equal(12000, detail.GetProperty("estimatedMonthlyRentVnd").GetDecimal());
        Assert.Equal(1, detail.GetProperty("availableQuantity").GetInt32());
        Assert.Equal($"/api/public-devices/{id}/image", detail.GetProperty("imageUrl").GetString());
        Assert.Equal("Dải đo kiểm thử", detail.GetProperty("technicalSpecifications").GetString());
        Assert.False(detail.TryGetProperty("sku", out _));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync($"/api/admin/inventory/products/{typeId}", new {
            title = "Rental sensor", measurements = new[] { "Độ ẩm đất" }, technicalSpecifications = "Nội dung mới"
        })).StatusCode);
        var revisedDetail = (await client.GetFromJsonAsync<JsonElement>($"/api/public-devices/{id}")).GetProperty("data");
        Assert.Equal("Dải đo kiểm thử", revisedDetail.GetProperty("technicalSpecifications").GetString());
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var product = await db.PublicContent.FindAsync(id);
            Assert.NotNull(product);
            product.ImageType = "image/jpeg";
            product.Image = [1, 2, 3];
            await db.SaveChangesAsync();
        }
        var expectedImage = await client.GetByteArrayAsync($"/api/admin/inventory/products/{typeId}/image");
        Assert.Equal(expectedImage, await client.GetByteArrayAsync($"/api/public-devices/{id}/image"));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"{item}/unpublish", new { expectedRevision = 1 })).StatusCode);
        (await client.PutAsJsonAsync(item, body with {
            inventoryDeviceTypeId = typeId, expectedRevision = 2, estimatedMonthlyRentVnd = 25000, body = "Updated description"
        })).EnsureSuccessStatusCode();
        var template = await client.GetByteArrayAsync("/api/admin/inventory/imports/template");
        using (var workbook = new XLWorkbook(new MemoryStream(template)))
        {
            var sheet = workbook.Worksheet("Nhap_Kho");
            sheet.Cell("A2").Value = sku;
            sheet.Cell("B2").Value = "EXCEL";
            sheet.Cell("C2").Value = 10;
            sheet.Cell("D2").Value = 1000;
            sheet.Cell("E2").Value = "2026-01-01";
            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(stream.ToArray()), "file", "NhapKho.xlsx");
            (await client.PostAsync("/api/admin/inventory/imports/excel", form)).EnsureSuccessStatusCode();
        }
        (await client.PostAsJsonAsync("/api/admin/inventory/imports", new {
            quantity = 1, entries = new[] { new { sku, batchCode = "SECOND" } }
        })).EnsureSuccessStatusCode();
        var updated = (await client.GetFromJsonAsync<JsonElement>($"/api/public-devices/{id}")).GetProperty("data");
        Assert.Equal("Updated description", updated.GetProperty("body").GetString());
        Assert.Equal(25000, updated.GetProperty("estimatedMonthlyRentVnd").GetDecimal());
        Assert.Equal(12, updated.GetProperty("availableQuantity").GetInt32());
        Assert.Equal(id, updated.GetProperty("id").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(path, publishRequest)).StatusCode);
        (await client.PostAsJsonAsync($"{item}/unpublish", new { expectedRevision = 3 })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/public-devices/{id}")).StatusCode);
        Assert.False(await IsCandidate());
        var republished = await client.PostAsJsonAsync($"{item}/publish", new { expectedRevision = 4, confirmSpecifications = true });
        republished.EnsureSuccessStatusCode();
        Assert.Equal(id, (await republished.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32());
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Set<InventoryDevice>().Where(device => device.ProductId == typeId)
                .ExecuteUpdateAsync(update => update.SetProperty(device => device.Status, InventoryDeviceStatus.Damaged));
        }
        var soldOut = (await client.GetFromJsonAsync<JsonElement>($"/api/public-devices/{id}")).GetProperty("data");
        Assert.Equal("OUT_OF_STOCK", soldOut.GetProperty("supplyStatus").GetString());
        (await client.PostAsJsonAsync("/api/admin/inventory/imports", new {
            quantity = 1, entries = new[] { new { sku, batchCode = "RESTOCK" } }
        })).EnsureSuccessStatusCode();
        var restocked = (await client.GetFromJsonAsync<JsonElement>($"/api/public-devices/{id}")).GetProperty("data");
        Assert.Equal(1, restocked.GetProperty("availableQuantity").GetInt32());
        Assert.Equal("IN_STOCK", restocked.GetProperty("supplyStatus").GetString());
        Assert.Equal(25000, restocked.GetProperty("estimatedMonthlyRentVnd").GetDecimal());
        Assert.False(await IsCandidate());
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(5, await db.Set<PublicPriceVersion>().CountAsync(version => version.PublicContentId == id));
        }
    }

    [Fact]
    public async Task PublishesImportedGatewaysAndUavWithoutSensorMeasurements()
    {
        using var client = factory.CreateApiClient();
        using var login = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@example.com", password = "Test-password-123!" });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization = new("Bearer",
            (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        const string inventory = "/api/admin/inventory";
        const string catalog = "/api/admin/public-devices";
        var prefix = Guid.NewGuid().ToString("N").ToUpperInvariant();
        var roles = new[] { "UAV", "UAV_GATEWAY", "SENSOR_GATEWAY" };
        using var workbook = new XLWorkbook(new MemoryStream(await client.GetByteArrayAsync(inventory + "/imports/template")));
        workbook.Worksheet("Danh_Muc").Cell("A2").Value = prefix;
        workbook.Worksheet("Danh_Muc").Cell("B2").Value = "Imported equipment";
        var products = workbook.Worksheet("San_Pham");
        var serials = workbook.Worksheet("Nhap_Kho");
        for (var index = 0; index < roles.Length; index++)
        {
            var row = index + 2;
            var sku = prefix + "-" + roles[index];
            products.Cell(row, 1).Value = sku;
            products.Cell(row, 2).Value = prefix;
            products.Cell(row, 3).Value = roles[index];
            products.Cell(row, 8).Value = "Manufacturer specifications";
            products.Cell(row, 9).Value = roles[index];
            serials.Cell(row, 1).Value = sku;
            serials.Cell(row, 2).Value = "LOT";
            serials.Cell(row, 3).Value = 1;
            serials.Cell(row, 4).Value = 1000;
            serials.Cell(row, 5).Value = "2026-01-01";
        }
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(stream.ToArray()), "file", "NhapKho.xlsx");
        using var imported = await client.PostAsync(inventory + "/imports/excel", form);
        Assert.True(imported.IsSuccessStatusCode, await imported.Content.ReadAsStringAsync());
        var stock = (await client.GetFromJsonAsync<JsonElement>(inventory + "/products")).GetProperty("data");
        foreach (var role in roles)
        {
            var type = Assert.Single(stock.EnumerateArray(), x => x.GetProperty("sku").GetString() == prefix + "-" + role);
            Assert.Equal(role, type.GetProperty("deploymentRole").GetString());
            if (role == "SENSOR_GATEWAY")
                Assert.Equal("NODEMCU_V2_ESP12E", type.GetProperty("sensorBoardCode").GetString());
            (await client.PutAsJsonAsync(inventory + "/products/" + type.GetProperty("id").GetInt32(), new
            {
                title = role, measurements = Array.Empty<string>(),
                image = new { contentType = "image/png", dataBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=" }
            })).EnsureSuccessStatusCode();
            using var draft = await client.PostAsJsonAsync(catalog, new
            {
                expectedRevision = 0, inventoryDeviceTypeId = type.GetProperty("id").GetInt32(),
                title = role, body = "Rental hardware", estimatedMonthlyRentVnd = 10000
            });
            draft.EnsureSuccessStatusCode();
            var id = (await draft.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
            using var published = await client.PostAsJsonAsync($"{catalog}/{id}/publish",
                new { expectedRevision = 1, confirmSpecifications = true });
            Assert.True(published.IsSuccessStatusCode, await published.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task Anonymous_reader_sees_only_published_entries_and_images_even_after_unpublishing()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var visible = new PublicContent { Kind = PublicContentKind.DEVICE, Title = "Soil monitor", Body = "Soil moisture", Published = true,
            EstimatedMonthlyRentVnd = 0, ImageType = "image/png", Image = [1, 2, 3] };
        var draft = new PublicContent { Kind = PublicContentKind.WARRANTY, Title = "Draft policy", Body = "Under review",
            ImageType = "image/jpeg", Image = [4] };
        db.PublicContent.AddRange(visible, draft);
        await db.SaveChangesAsync();
        using var visitor = factory.CreateApiClient();
        const string path = "/api/public-devices";
        var response = await visitor.GetFromJsonAsync<JsonElement>(path);
        var entry = Assert.Single(response.GetProperty("data").EnumerateArray(), item => item.GetProperty("id").GetInt32() == visible.Id);
        Assert.Equal(visible.Id, entry.GetProperty("id").GetInt32());
        Assert.Equal(0, entry.GetProperty("estimatedMonthlyRentVnd").GetDecimal());
        Assert.Equal(visible.Image, await visitor.GetByteArrayAsync($"{path}/{visible.Id}/image"));
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"{path}/{draft.Id}/image")).StatusCode);
        visible.Published = false;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"{path}/{visible.Id}/image")).StatusCode);
    }
}
