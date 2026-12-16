using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class InventoryQuantityTests(ApiFactory factory)
{
    private const string Root = "/api/admin/inventory";
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=";

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(10)]
    [InlineData(500)]
    public async Task QuantityImportCreatesRequestedDevicesAndReceiptTotal(int quantity)
    {
        using var admin = await Admin();
        var sku = NewSku();
        var receipt = await Import(admin, sku, " lot-01 ", quantity, newType: true, price: 28000);

        Assert.Equal(quantity, receipt.GetProperty("quantity").GetInt32());
        Assert.Equal(quantity * 28000m, receipt.GetProperty("purchaseTotal").GetDecimal());
        Assert.Equal(Enumerable.Range(1, quantity).Select(n => $"{sku}-LOT-01-{n:D4}"), Codes(receipt));
        Assert.All(receipt.GetProperty("devices").EnumerateArray(), device =>
        {
            Assert.Equal("LOT-01", device.GetProperty("batchCode").GetString());
            Assert.Equal(28000m, device.GetProperty("purchasePrice").GetDecimal());
            Assert.Equal("Quantity test supplier", device.GetProperty("supplier").GetString());
            Assert.Equal("2026-01-01", device.GetProperty("importDate").GetString());
            Assert.Equal("Quantity test receipt", device.GetProperty("note").GetString());
        });
        var product = await Product(admin, sku);
        Assert.Equal(quantity, product.GetProperty("total").GetInt32());
        Assert.Equal(quantity, product.GetProperty("availableQuantity").GetInt32());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(501)]
    [InlineData(1.5)]
    public async Task InvalidQuantityDoesNotCreateSkuOrReceipt(double quantity)
    {
        using var admin = await Admin();
        var sku = NewSku();
        using var response = await admin.PostAsJsonAsync(Root + "/imports", new
        {
            quantity, newType = true, entries = new[] { Entry(sku, "LOT") }
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(JsonValueKind.Undefined, (await Product(admin, sku)).ValueKind);
        Assert.Empty((await Data(await admin.GetAsync(Root + "/imports?search=" + sku))).EnumerateArray());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task QuantityRequiresBatch(string? batch)
    {
        using var admin = await Admin();
        var sku = NewSku();
        using var response = await admin.PostAsJsonAsync(Root + "/imports", new
        {
            quantity = 2, newType = true, entries = new[] { Entry(sku, batch) }
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(JsonValueKind.Undefined, (await Product(admin, sku)).ValueKind);
    }

    [Fact]
    public async Task RepeatedBatchContinuesSequenceWhileOtherBatchesAndSkusStartAtOne()
    {
        using var admin = await Admin();
        var sku = NewSku();
        await Import(admin, sku, "LOT", 2, true);
        Assert.Equal(new[] { sku + "-LOT-0003", sku + "-LOT-0004" }, Codes(await Import(admin, sku, " lot ", 2)));
        Assert.Equal(new[] { sku + "-NEW-0001" }, Codes(await Import(admin, sku, "NEW", 1)));
        var other = NewSku();
        Assert.Equal(new[] { other + "-LOT-0001" }, Codes(await Import(admin, other, "LOT", 1, true)));
    }

    [Fact]
    public async Task ConcurrentManualImportsCommitDisjointSerialsAndMovements()
    {
        using var admin = await Admin();
        var sku = NewSku();
        await Import(admin, sku, "LOT", 1, true);
        var receipts = await Task.WhenAll(Import(admin, sku, "LOT", 10), Import(admin, sku, "LOT", 10));
        Assert.Equal(20, receipts.SelectMany(Codes).Distinct().Count());
        Assert.Equal(new[] { sku + "-LOT-0022" }, Codes(await Import(admin, sku, "LOT", 1)));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var id = (await Product(admin, sku)).GetProperty("id").GetInt32();
        Assert.Equal(22, await db.Set<StockMovement>().CountAsync(x => x.Device.ProductId == id));
        Assert.Equal(4, await db.Set<StockImport>().CountAsync(x => x.Devices.Any(d => d.ProductId == id)));
    }

    [Fact]
    public async Task LegacySerialHighWaterAndRetirementAreRespectedAbove9999()
    {
        using var admin = await Admin();
        var sku = NewSku();
        await SeedLegacy(admin, sku, "LOT", sku + "-LOT-9999");
        var receipt = await Import(admin, sku, "LOT", 1);
        Assert.Equal(new[] { sku + "-LOT-10000" }, Codes(receipt));
        var device = receipt.GetProperty("devices")[0].GetProperty("id").GetInt32();
        (await admin.PutAsJsonAsync(Root + $"/devices/{device}/status", new
        {
            status = InventoryDeviceStatus.Retired, expectedStatus = InventoryDeviceStatus.Available,
            reason = "Retirement regression test"
        })).EnsureSuccessStatusCode();
        await SeedLegacy(admin, sku, null, sku + "-LOT-12000");
        Assert.Equal(new[] { sku + "-LOT-12001" }, Codes(await Import(admin, sku, "LOT", 1)));
    }

    [Fact]
    public async Task AmbiguousPrefixRejectsNewSkuAndRollsBackReceipt()
    {
        using var admin = await Admin();
        var sku = NewSku();
        await Import(admin, sku + "-A", "B", 1, true);
        using var response = await admin.PostAsJsonAsync(Root + "/imports", new
        {
            quantity = 2, newType = true, entries = new[] { Entry(sku, "A-B") }
        });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(JsonValueKind.Undefined, (await Product(admin, sku)).ValueKind);
        Assert.Equal(new[] { sku + "-A-B-0002" }, Codes(await Import(admin, sku + "-A", "B", 1)));
    }

    [Fact]
    public async Task TooLongSerialAndOverflowDoNotCreatePartialInventory()
    {
        using var admin = await Admin();
        var sku = NewSku();
        using var longResponse = await admin.PostAsJsonAsync(Root + "/imports", new
        {
            quantity = 2, newType = true, entries = new[] { Entry(sku, new string('B', 120)) }
        });
        Assert.Equal(HttpStatusCode.BadRequest, longResponse.StatusCode);
        Assert.Equal(JsonValueKind.Undefined, (await Product(admin, sku)).ValueKind);
        await SeedLegacy(admin, sku, "LOT", sku + "-LOT-9223372036854775808");
        using var overflow = await admin.PostAsJsonAsync(Root + "/imports", new
        {
            quantity = 1, entries = new[] { Entry(sku, "LOT") }
        });
        Assert.Equal(HttpStatusCode.Conflict, overflow.StatusCode);
        Assert.Equal(1, (await Product(admin, sku)).GetProperty("total").GetInt32());
    }

    [Theory]
    [InlineData("-SKU", "LOT")]
    [InlineData("SKU", "LÔ")]
    [InlineData("SKU", "A B")]
    public async Task RejectsCodesOutsideDeviceAlphabet(string prefix, string batch)
    {
        using var admin = await Admin();
        var sku = prefix + NewSku();
        using var result = await admin.PostAsJsonAsync(Root + "/imports", new
        {
            quantity = 1, newType = true, entries = new[] { Entry(sku, batch) }
        });
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.Equal(JsonValueKind.Undefined, (await Product(admin, sku)).ValueKind);
    }

    [Fact]
    public async Task AutomaticModeRejectsExplicitSerialAndMultipleEntries()
    {
        using var admin = await Admin();
        var sku = NewSku();
        using var explicitSerial = await admin.PostAsJsonAsync(Root + "/imports", new
        {
            quantity = 2, entries = new[] { Entry(sku, "LOT", serial: "CLIENT-SERIAL") }
        });
        Assert.Equal(HttpStatusCode.BadRequest, explicitSerial.StatusCode);
        using var multiple = await admin.PostAsJsonAsync(Root + "/imports", new
        {
            quantity = 2, entries = new[] { Entry(sku, "LOT"), Entry(sku, "OTHER") }
        });
        Assert.Equal(HttpStatusCode.BadRequest, multiple.StatusCode);
        Assert.Equal(JsonValueKind.Undefined, (await Product(admin, sku)).ValueKind);
    }

    [Fact]
    public async Task ExcelQuantityAndManualConcurrentImportsPreserveSerialAndReplayProtection()
    {
        using var admin = await Admin();
        var sku = NewSku();
        await Import(admin, sku, "LOT", 1, true);
        using var workbook = new XLWorkbook(new MemoryStream(await admin.GetByteArrayAsync(Root + "/imports/template")));
        var sheet = workbook.Worksheet("Nhap_Kho");
        sheet.Cell("A2").Value = sku;
        sheet.Cell("B2").Value = "lot";
        sheet.Cell("C2").Value = 2;
        sheet.Cell("D2").Value = 5000;
        sheet.Cell("E2").Value = "2026-01-01";
        using var stream = new MemoryStream(); workbook.SaveAs(stream);
        var bytes = stream.ToArray();
        async Task<JsonElement> Upload(bool preview = false)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(bytes), "file", "legacy.xlsx");
            return await Data(await admin.PostAsync(Root + "/imports/excel" + (preview ? "/preview" : ""), form));
        }
        Assert.Empty((await Upload(true)).GetProperty("issues").EnumerateArray());
        Assert.Equal(new[] { sku + "-LOT-0002" }, Codes(await Import(admin, sku, "LOT", 1)));
        var excel = Upload();
        var manual = Import(admin, sku, "LOT", 2);
        await Task.WhenAll(excel, manual);
        Assert.False((await excel).GetProperty("alreadyImported").GetBoolean());
        Assert.True((await Upload()).GetProperty("alreadyImported").GetBoolean());
        var next = Codes(await Import(admin, sku, "LOT", 1));
        Assert.Equal(sku + "-LOT-0007", Assert.Single(next));
        Assert.Equal(7, (await Product(admin, sku)).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task QuantityImportRequiresAdministrator()
    {
        using var anonymous = factory.CreateApiClient();
        var body = new { quantity = 2, entries = new[] { Entry(NewSku(), "LOT") } };
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(Root + "/imports", body)).StatusCode);
        var login = await Data(await anonymous.PostAsJsonAsync("/api/auth/login",
            new { email = "owner@example.com", password = "Test-password-123!" }));
        anonymous.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.PostAsJsonAsync(Root + "/imports", body)).StatusCode);
    }

    [Fact]
    public async Task DatabaseFailureRollsBackNewSkuCounterAndEveryDevice()
    {
        var sku = NewSku();
        await using (var failingScope = factory.Services.CreateAsyncScope())
        {
            var inventory = failingScope.ServiceProvider.GetRequiredService<IInventoryRepository>();
            var entry = new StockEntry(sku, null, 30000m, "LOT", null, new DateOnly(2026, 1, 1), null,
                Title: "Rollback test", Image: new EvidenceImageData("image/png", Png));
            // Invalid actor forces a database FK failure after SKU/counter allocation, not validation failure.
            await Assert.ThrowsAsync<DbUpdateException>(() => inventory.ImportAsync([entry], -1, default,
                newType: true, quantity: 10));
        }
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Set<InventoryDeviceType>().AnyAsync(x => x.Sku == sku));
        Assert.False(await db.Set<InventoryDevice>().AnyAsync(x => x.DeviceCode.StartsWith(sku + "-")));
        Assert.False(await db.Set<InventorySerialCounter>().AnyAsync(x => x.Prefix == sku + "-LOT-"));
        using var admin = await Admin();
        Assert.Equal(new[] { sku + "-LOT-0001" }, Codes(await Import(admin, sku, "LOT", 1, true)));
    }

    [Fact]
    public async Task SequenceGrowthCannotOverflowSerialLengthOrConsumeCounterOnFailure()
    {
        using var admin = await Admin();
        var sku = NewSku();
        var batch = new string('B', 58 - sku.Length);
        var prefix = sku + "-" + batch + "-";
        Assert.Equal(60, prefix.Length);
        await SeedLegacy(admin, sku, batch, prefix + "9998");
        using var response = await admin.PostAsJsonAsync(Root + "/imports", new
        {
            quantity = 2, entries = new[] { Entry(sku, batch) }
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(new[] { prefix + "9999" }, Codes(await Import(admin, sku, batch, 1)));
    }

    [Fact]
    public async Task LegacyMetadataCollisionIsRejectedEvenWithoutAnExistingCounter()
    {
        using var admin = await Admin();
        var sku = NewSku();
        await SeedLegacy(admin, sku + "-A", " b ", "OLD-" + sku);
        using var response = await admin.PostAsJsonAsync(Root + "/imports", new
        {
            quantity = 1, newType = true, entries = new[] { Entry(sku, "A-B") }
        });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(JsonValueKind.Undefined, (await Product(admin, sku)).ValueKind);
    }

    [Fact]
    public async Task AutomaticRequestCanOmitSerialAndPreservesMaximumWholeVndPrice()
    {
        using var admin = await Admin();
        var sku = NewSku();
        var id = (await Data(await admin.PostAsJsonAsync(Root + "/imports", new
        {
            quantity = 2, newType = true,
            entries = new[] { new { sku, batchCode = "LOT", purchasePrice = 999999999999999999m,
                title = "Precision test", image = new { contentType = "image/png", dataBase64 = Png } } }
        }))).GetInt32();
        var receipt = await Data(await admin.GetAsync(Root + $"/imports/{id}"));
        Assert.Equal(1999999999999999998m, receipt.GetProperty("purchaseTotal").GetDecimal());
        Assert.Equal(2, receipt.GetProperty("quantity").GetInt32());
    }

    [Fact]
    public async Task SameRequestSerializesRetriesAndReturnsOneCommittedReceipt()
    {
        using var client = await Admin();
        var sku = NewSku();
        var body = new { requestId = Guid.NewGuid(), newType = true, quantity = 2, entries = new[] { Entry(sku, " lot-a ", 35000) } };
        var ids = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
            (await Data(await client.PostAsJsonAsync(Root + "/imports", body))).GetInt32()));
        Assert.Equal(ids[0], ids[1]);
        Assert.Equal(2, (await Product(client, sku)).GetProperty("total").GetInt32());
        using var conflict = await client.PostAsJsonAsync(Root + "/imports", body with { quantity = 3 });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var next = await Import(client, sku, "LOT-A", 1);
        Assert.Equal(sku + "-LOT-A-0003", Assert.Single(Codes(next)));
        await Import(client, sku, "LOT-B", 1);
        var batches = await Data(await client.GetAsync(Root + "/batches?productId=" +
            (await Product(client, sku)).GetProperty("id").GetInt32() + "&page=1&pageSize=10&search=lot-a"));
        var row = Assert.Single(batches.EnumerateArray());
        Assert.Equal(3, row.GetProperty("quantity").GetInt32());
        Assert.Equal(2, row.GetProperty("receipts").GetInt32());
    }

    [Fact]
    public async Task ExplicitSerialListsAreRejectedEvenWithValidQuantity()
    {
        using var client = await Admin();
        var sku = NewSku();
        var codes = new[] { sku + "-A", sku + "-B" };
        var body = new { newType = true, requestId = Guid.NewGuid(), serials = codes, quantity = 2,
            entries = new[] { Entry(sku, "LOT", 999999999999999999m) } };
        foreach (var invalid in new[] { new[] { codes[0], "" }, new[] { codes[1], codes[1] }, new[] { codes[1] } })
        {
            using var rejected = await client.PostAsJsonAsync(Root + "/imports", body with { serials = invalid });
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        }
        using var explicitCodes = await client.PostAsJsonAsync(Root + "/imports", body);
        Assert.Equal(HttpStatusCode.BadRequest, explicitCodes.StatusCode);
        Assert.Equal(JsonValueKind.Undefined, (await Product(client, sku)).ValueKind);
    }

    [Fact]
    public async Task LegacyWorkbookIsReadableButCannotSupplySerials()
    {
        using var admin = await Admin();
        using var book = new XLWorkbook();
        book.AddWorksheet("Danh_Muc").Cell(1, 1).InsertData(new[] { new[] { "Mã danh mục", "Tên danh mục" } });
        book.AddWorksheet("San_Pham").Cell(1, 1).InsertData(new[] { new[] { "SKU", "Mã danh mục", "Tên sản phẩm",
            "Hình ảnh", "Mô tả", "DriverCode", "Chức năng đo", "Thông số kỹ thuật", "Loại thiết bị", "BoardProfile" } });
        var sku = NewSku();
        await Import(admin, sku, "LOT", 1, true);
        book.AddWorksheet("Nhap_Kho_Serial").Cell(1, 1).InsertData(new[]
        {
            new[] { "Mã phiếu nhập", "Ngày nhập", "SKU", "Serial", "Giá nhập", "Lô hàng", "Nhà cung cấp", "Ghi chú" },
            new[] { "OLD", "2026-01-01", sku, "EXTERNAL", "30000", "LOT", "", "" }
        });
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        async Task<HttpResponseMessage> Upload(string suffix)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(stream.ToArray()), "file", "old.xlsx");
            return await admin.PostAsync(Root + "/imports/excel" + suffix, form);
        }
        var preview = await Data(await Upload("/preview"));
        Assert.Equal("EXTERNAL", preview.GetProperty("serials")[0].GetProperty("serial").GetString());
        Assert.Equal("Mẫu cũ", Assert.Single(preview.GetProperty("issues").EnumerateArray()).GetProperty("column").GetString());
        using var rejected = await Upload("");
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal(sku + "-LOT-0002", Assert.Single(Codes(await Import(admin, sku, "LOT", 1))));
    }

    private async Task SeedLegacy(HttpClient admin, string sku, string? batch, string serial)
    {
        // Legacy serials cannot be supplied by any live receiving endpoint.
        var receipt = await Import(admin, sku, "SEED", 1);
        var id = receipt.GetProperty("devices")[0].GetProperty("id").GetInt32();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var device = await db.Set<InventoryDevice>().SingleAsync(x => x.Id == id);
        device.DeviceCode = serial;
        device.BatchCode = batch;
        await db.SaveChangesAsync();
    }

    private async Task<HttpClient> Admin()
    {
        var client = factory.CreateApiClient();
        var login = await Data(await client.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@example.com", password = "Test-password-123!" }));
        client.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("accessToken").GetString());
        return client;
    }

    private static string NewSku() => "Q-" + Guid.NewGuid().ToString("N").ToUpperInvariant();

    private static object Entry(string sku, string? batch, decimal? price = null, string? serial = null) => new
    {
        sku, batchCode = batch, deviceCode = serial, purchasePrice = price,
        title = "Quantity import test", image = new { contentType = "image/png", dataBase64 = Png },
        supplier = "Quantity test supplier", importDate = "2026-01-01", note = "Quantity test receipt"
    };

    private static async Task<JsonElement> Import(HttpClient client, string sku, string batch, int quantity,
        bool newType = false, decimal? price = null)
    {
        var id = (await Data(await client.PostAsJsonAsync(Root + "/imports", new
        {
            quantity, newType, entries = new[] { Entry(sku, batch, price) }
        }))).GetInt32();
        Assert.True(id > 0);
        return await Data(await client.GetAsync(Root + $"/imports/{id}"));
    }

    private static string[] Codes(JsonElement receipt) => receipt.GetProperty("devices").EnumerateArray()
        .Select(device => device.GetProperty("deviceCode").GetString()!).Order(StringComparer.Ordinal).ToArray();

    private static async Task<JsonElement> Product(HttpClient client, string sku) =>
        (await Data(await client.GetAsync(Root + "/products"))).EnumerateArray()
        .SingleOrDefault(product => product.GetProperty("sku").GetString() == sku);

    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, body);
            using var payload = JsonDocument.Parse(body);
            return payload.RootElement.GetProperty("data").Clone();
        }
    }
}
