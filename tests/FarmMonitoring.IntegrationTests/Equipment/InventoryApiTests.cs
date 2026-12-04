using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class InventoryApiTests(ApiFactory factory)
{
    private const string Root = "/api/admin/inventory";
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=";

    [Fact]
    public async Task ManualAndExcelImportsDeriveMeasurementsFromSkuDriver()
    {
        using var admin = factory.CreateApiClient();
        var login = await Data(await admin.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@example.com", password = "Test-password-123!" }));
        admin.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("accessToken").GetString());
        var dhtSku = "DHT-" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        var soilSku = "SOIL-" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        await Data(await admin.PostAsJsonAsync(Root + "/imports", new
        {
            newType = true, entries = new[] { new { sku = dhtSku, deviceCode = dhtSku, title = "DHT11", driverCode = "DHT11",
                image = new { contentType = "image/png", dataBase64 = Png } } }
        }));

        var template = await admin.GetByteArrayAsync(Root + "/imports/template");
        async Task<HttpResponseMessage> Upload(string? measurement)
        {
            using var workbook = new XLWorkbook(new MemoryStream(template));
            var sheet = workbook.Worksheet("Nhập kho");
            sheet.Cell("B2").Value = "Soil moisture";
            sheet.Cell("C2").Value = soilSku;
            if (measurement is not null) sheet.Cell("D2").Value = measurement;
            sheet.Cell("F2").Value = soilSku;
            sheet.Cell("L2").Value = "SOIL_MOISTURE_ANALOG";
            using var image = new MemoryStream(Convert.FromBase64String(Png));
            sheet.AddPicture(image).MoveTo(sheet.Cell("A2"));
            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(stream.ToArray()), "file", "NhapKho.xlsx");
            return await admin.PostAsync(Root + "/imports/excel", form);
        }
        using (var invalid = await Upload("air_temperature")) Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        await Data(await Upload(null));

        var products = (await Data(await admin.GetAsync(Root + "/products"))).EnumerateArray().ToArray();
        var dht = Assert.Single(products, type => type.GetProperty("sku").GetString() == dhtSku);
        var soil = Assert.Single(products, type => type.GetProperty("sku").GetString() == soilSku);
        Assert.Equal("DHT11", dht.GetProperty("driverCode").GetString());
        Assert.Equal(new[] { "air_humidity", "air_temperature" }, JsonSerializer.Deserialize<string[]>(dht.GetProperty("measurementsJson").GetString()!));
        Assert.Equal("SOIL_MOISTURE_ANALOG", soil.GetProperty("driverCode").GetString());
        Assert.Equal(new[] { "soil_moisture" }, JsonSerializer.Deserialize<string[]>(soil.GetProperty("measurementsJson").GetString()!));
    }

    [Fact]
    public async Task ManualReceiptAcceptsExactlyOneDevice()
    {
        using var admin = factory.CreateApiClient();
        var login = await Data(await admin.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@example.com", password = "Test-password-123!" }));
        admin.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("accessToken").GetString());
        var sku = Guid.NewGuid().ToString("N").ToUpperInvariant();
        var entry = new { sku, deviceCode = "001-" + sku, title = "Thiết bị kiểm thử", measurements = new[] { "Độ dẫn điện" },
            purchasePrice = 28000, image = new { contentType = "image/png", dataBase64 = Png } };
        Task<HttpResponseMessage> Import(object body) => admin.PostAsJsonAsync(Root + "/imports", body);
        using var bulk = await Import(new { entries = new[] { entry, entry with { deviceCode = "002-" + sku } } });
        Assert.Equal(HttpStatusCode.BadRequest, bulk.StatusCode);
        await Data(await Import(new { newType = true, entries = new[] { entry } }));
        using var duplicateType = await Import(new { newType = true, entries = new[] { entry with { deviceCode = "002-" + sku } } });
        Assert.Equal(HttpStatusCode.Conflict, duplicateType.StatusCode);
        using var duplicateCode = await Import(new { entries = new[] { entry } });
        Assert.Equal(HttpStatusCode.BadRequest, duplicateCode.StatusCode);
        await Data(await Import(new { entries = new[] { new { sku, deviceCode = "002-" + sku, purchasePrice = 25000 } } }));
        var summary = await Data(await admin.GetAsync(Root + "/imports?search=" + sku));
        Assert.Equal(2, summary.GetArrayLength());
        Assert.All(summary.EnumerateArray(), receipt => Assert.Equal(1, receipt.GetProperty("quantity").GetInt32()));
        Assert.Equal(53000m, summary.EnumerateArray().Sum(receipt => receipt.GetProperty("purchaseTotal").GetDecimal()));
    }

    [Fact]
    public async Task InvalidExcelIsAtomicAndConcurrentConfirmationCannotDuplicateDevices()
    {
        using var admin = factory.CreateApiClient();
        var login = await Data(await admin.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@example.com", password = "Test-password-123!" }));
        admin.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("accessToken").GetString());
        var sku = Guid.NewGuid().ToString("N").ToUpperInvariant();
        var template = await admin.GetByteArrayAsync(Root + "/imports/template");
        byte[] Workbook(Action<IXLWorksheet>? change = null)
        {
            using var workbook = new XLWorkbook(new MemoryStream(template));
            var sheet = workbook.Worksheet("Nhập kho");
            using var image = new MemoryStream(Convert.FromBase64String(Png));
            sheet.AddPicture(image).MoveTo(sheet.Cell("A2"));
            sheet.Cell("B2").Value = "Thiết bị kiểm thử";
            sheet.Cell("C2").Value = sku;
            sheet.Cell("D2").Value = "Cường độ ánh sáng";
            sheet.Cell("E2").Value = "Dải đo kiểm thử\nĐiều kiện sử dụng";
            sheet.Cell("F2").Value = "001-" + sku;
            sheet.Cell("C3").Value = sku;
            sheet.Cell("F3").Value = "002-" + sku;
            change?.Invoke(sheet);
            using var output = new MemoryStream();
            workbook.SaveAs(output);
            return output.ToArray();
        }
        async Task<HttpResponseMessage> Upload(byte[] bytes, bool preview = false)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(bytes), "file", "NhapKho.xlsx");
            return await admin.PostAsync(Root + "/imports/excel" + (preview ? "/preview" : ""), form);
        }
        async Task<JsonElement> FindType()
        {
            var catalog = await Data(await admin.GetAsync(Root + "/products"));
            return catalog.EnumerateArray().SingleOrDefault(row => row.GetProperty("sku").GetString() == sku);
        }
        Action<IXLWorksheet>[] invalid =
        [
            sheet => sheet.Cell("F3").Clear(),
            sheet => sheet.Cell("F3").Value = "001-" + sku,
            sheet => sheet.Cell("G3").Value = -1,
            sheet => sheet.Cell("G3").Value = "không hợp lệ",
            sheet => sheet.Cell("J3").Value = "không hợp lệ",
            sheet => sheet.Cell("J3").Value = "2099-01-01",
            sheet => sheet.Cell("D3").Value = "Độ ẩm đất",
            sheet => sheet.Cell("E3").Value = "Thông số khác",
            sheet => sheet.Cell("A3").Value = "https://example.test/image.png",
            sheet => sheet.Cell("G3").FormulaA1 = "1+1"
        ];
        foreach (var change in invalid)
        {
            var bytes = Workbook(change);
            var preview = await Data(await Upload(bytes, preview: true));
            Assert.Contains(preview.EnumerateArray(), row => row.GetProperty("row").GetInt32() == 3 &&
                row.GetProperty("error").ValueKind == JsonValueKind.String);
            using var rejected = await Upload(bytes);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Equal(JsonValueKind.Undefined, (await FindType()).ValueKind);
        }
        var valid = Workbook();
        await Data(await Upload(valid, preview: true));
        Assert.Equal(JsonValueKind.Undefined, (await FindType()).ValueKind);
        var results = await Task.WhenAll(Upload(valid), Upload(valid));
        Assert.Single(results, response => response.IsSuccessStatusCode);
        Assert.All(results, response => response.Dispose());
        Assert.Equal(2, (await FindType()).GetProperty("total").GetInt32());
        using var retry = await Upload(valid);
        Assert.Equal(HttpStatusCode.BadRequest, retry.StatusCode);

        var newSku = sku + "-NEW";
        using var secondImage = new MemoryStream(Convert.FromBase64String(Png));
        var mixed = Workbook(sheet =>
        {
            sheet.Cell("F2").Value = "003-" + sku;
            sheet.Cell("C3").Value = newSku;
            sheet.Cell("B3").Value = "Thiết bị cùng phiếu";
            sheet.Cell("D3").Value = "Độ dẫn điện";
            sheet.Cell("F3").Value = "004-" + sku;
            sheet.AddPicture(secondImage).MoveTo(sheet.Cell("A3"));
        });
        await Data(await Upload(mixed));
        Assert.Equal(3, (await FindType()).GetProperty("total").GetInt32());
        var catalog = await Data(await admin.GetAsync(Root + "/products"));
        var added = Assert.Single(catalog.EnumerateArray(), row => row.GetProperty("sku").GetString() == newSku);
        Assert.Equal(1, added.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task ImportsEightyDevicesAndAppendsTwentyWithoutDuplicatingTypes()
    {
        using var admin = factory.CreateApiClient();
        var login = await Data(await admin.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@example.com", password = "Test-password-123!" }));
        admin.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("accessToken").GetString());
        var prefix = Guid.NewGuid().ToString("N").ToUpperInvariant();
        var air = prefix + "-AIR";
        var soil = prefix + "-SOIL";
        var template = await admin.GetByteArrayAsync(Root + "/imports/template");
        async Task<int> Upload(bool first)
        {
            using var workbook = new XLWorkbook(new MemoryStream(template));
            var sheet = workbook.Worksheet("Nhập kho");
            using var airImage = new MemoryStream(Convert.FromBase64String(Png));
            using var soilImage = new MemoryStream(Convert.FromBase64String(Png));
            var count = first ? 80 : 20;
            for (var index = 0; index < count; index++)
            {
                var row = index + 2;
                sheet.Cell(row, 3).Value = index < 30 ? air : soil;
                sheet.Cell(row, 6).Value = $"{prefix}-{(first ? 0 : 1)}-{index:000}";
                sheet.Cell(row, 7).Value = first ? index < 30 ? 25000 : 30000 : 28000;
            }
            if (first)
            {
                sheet.Cell("B2").Value = "Cảm biến DHT11";
                sheet.Cell("D2").Value = "Nhiệt độ không khí; Độ ẩm không khí";
                sheet.Cell("B32").Value = "Cảm biến độ ẩm đất";
                sheet.Cell("D32").Value = "Độ ẩm đất";
                sheet.AddPicture(airImage).MoveTo(sheet.Cell("A2"));
                sheet.AddPicture(soilImage).MoveTo(sheet.Cell("A32"));
            }
            using var output = new MemoryStream();
            workbook.SaveAs(output);
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(output.ToArray()), "file", "NhapKho.xlsx");
            return (await Data(await admin.PostAsync(Root + "/imports/excel", form))).GetInt32();
        }

        var firstReceipt = await Upload(true);
        var receipt = await Data(await admin.GetAsync(Root + $"/imports/{firstReceipt}"));
        Assert.Equal(80, receipt.GetProperty("quantity").GetInt32());
        Assert.Equal(2250000m, receipt.GetProperty("purchaseTotal").GetDecimal());
        await Upload(false);
        var catalog = await Data(await admin.GetAsync(Root + "/products"));
        var owned = catalog.EnumerateArray().Where(x => x.GetProperty("sku").GetString()?.StartsWith(prefix) == true).ToArray();
        Assert.Equal(2, owned.Length);
        var dht = owned.Single(x => x.GetProperty("sku").GetString() == air);
        Assert.Equal(50, dht.GetProperty("total").GetInt32());
        Assert.Equal(1310000m, dht.GetProperty("purchaseTotal").GetDecimal());
        var typeId = dht.GetProperty("id").GetInt32();
        var serials = new HashSet<string>();
        for (var page = 1; page <= 5; page++)
        {
            var result = await admin.GetFromJsonAsync<JsonElement>(Root + $"/products/{typeId}/devices?page={page}&pageSize=10");
            Assert.Equal(page, result.GetProperty("pagination").GetProperty("page").GetInt32());
            var items = result.GetProperty("data");
            Assert.Equal(10, items.GetArrayLength());
            foreach (var device in items.EnumerateArray())
                Assert.True(serials.Add(device.GetProperty("deviceCode").GetString()!));
        }
        Assert.Equal(50, serials.Count);
        Assert.All(owned, row => Assert.Equal(JsonValueKind.Null, row.GetProperty("publicContentId").ValueKind));
        foreach (var type in owned)
            Assert.Equal(Convert.FromBase64String(Png), await admin.GetByteArrayAsync(Root + $"/products/{type.GetProperty("id").GetInt32()}/image"));
    }

    [Fact]
    public async Task ExcelPreviewAndImportPreserveLabelsAndUpdateAvailabilityAndAudit()
    {
        using var admin = factory.CreateApiClient();
        using var visitor = factory.CreateApiClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync(Root + "/products")).StatusCode);
        var login = await Data(await admin.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@example.com", password = "Test-password-123!" }));
        admin.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("accessToken").GetString());
        var sku = Guid.NewGuid().ToString("N");
        var id = 0;
        const string publicPath = "/api/public-devices";
        Assert.DoesNotContain((await Data(await visitor.GetAsync(publicPath))).EnumerateArray(),
            item => item.GetProperty("id").GetInt32() == id);
        async Task<string?> Supply()
        {
            var entry = (await Data(await visitor.GetAsync(publicPath))).EnumerateArray()
                .Single(item => item.GetProperty("id").GetInt32() == id);
            Assert.False(entry.TryGetProperty("purchasePrice", out _));
            Assert.False(entry.TryGetProperty("deviceCode", out _));
            Assert.Equal(await Available(), entry.GetProperty("availableQuantity").GetInt32());
            Assert.Equal(15000m, entry.GetProperty("estimatedMonthlyRentVnd").GetDecimal());
            return entry.GetProperty("supplyStatus").GetString();
        }
        var template = await admin.GetByteArrayAsync(Root + "/imports/template");
        using var workbook = new XLWorkbook(new MemoryStream(template));
        Assert.Single(workbook.Worksheets);
        var sheet = workbook.Worksheet("Nhập kho");
        Assert.Equal("@", sheet.Cell("F2").Style.NumberFormat.Format);
        sheet.Cell("B3").Value = "Monitor";
        sheet.Cell("C3").Value = sku;
        sheet.Cell("D3").Value = "Độ pH đất; Nhiệt độ đất";
        sheet.Cell("E3").Value = "Dải đo kiểm thử";
        sheet.Cell("F3").Value = "000" + sku;
        sheet.Cell("G3").Value = 25000;
        using var image = new MemoryStream(Convert.FromBase64String(Png));
        sheet.AddPicture(image).MoveTo(sheet.Cell("A3"));
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        async Task<HttpResponseMessage> Excel(string suffix)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(stream.ToArray()), "file", "NhapKho.xlsx");
            return await admin.PostAsync(Root + "/imports/excel" + suffix, form);
        }
        async Task<JsonElement> Type()
        {
            var catalog = await Data(await admin.GetAsync(Root + "/products"));
            return catalog.EnumerateArray().SingleOrDefault(x => x.GetProperty("sku").GetString() == sku.ToUpperInvariant());
        }
        async Task<int> Available() => (await Type()).GetProperty("availableQuantity").GetInt32();
        var preview = (await Data(await Excel("/preview")))[0];
        Assert.Equal(3, preview.GetProperty("row").GetInt32());
        Assert.Equal(JsonValueKind.Null, preview.GetProperty("error").ValueKind);
        Assert.Equal(JsonValueKind.Undefined, (await Type()).ValueKind);
        var receipt = await Data(await Excel(""));
        Assert.True(receipt.GetInt32() > 0);
        Assert.Equal(1, await Available());
        var typeId = (await Type()).GetProperty("id").GetInt32();
        Assert.Equal(image.ToArray(), await admin.GetByteArrayAsync(Root + $"/products/{typeId}/image"));
        var product = await Data(await admin.PostAsJsonAsync("/api/admin/public-devices", new
        {
            expectedRevision = 0, inventoryDeviceTypeId = typeId, title = "Monitor", body = "Field monitoring",
            estimatedMonthlyRentVnd = 15000, allowRental = true
        }));
        id = product.GetProperty("id").GetInt32();
        await Data(await admin.PostAsJsonAsync($"/api/admin/public-devices/{id}/publish", new { expectedRevision = 1, confirmSpecifications = true }));
        using var edit = await admin.PutAsJsonAsync(Root + $"/products/{typeId}", new
        {
            title = "Máy đo cập nhật", measurements = new[] { "Độ pH đất", "  Độ   dẫn điện " }
        });
        Assert.Equal(HttpStatusCode.NoContent, edit.StatusCode);
        Assert.Equal(sku.ToUpperInvariant(), (await Type()).GetProperty("sku").GetString());
        Assert.Equal(image.ToArray(), await admin.GetByteArrayAsync(Root + $"/products/{typeId}/image"));
        var updated = (await Data(await visitor.GetAsync(publicPath))).EnumerateArray()
            .Single(item => item.GetProperty("id").GetInt32() == id);
        Assert.Equal("Máy đo cập nhật", updated.GetProperty("title").GetString());
        Assert.Equal(15000m, updated.GetProperty("estimatedMonthlyRentVnd").GetDecimal());
        Assert.Equal(image.ToArray(), await visitor.GetByteArrayAsync(publicPath + $"/{id}/image"));
        using var engineer = factory.CreateApiClient();
        var engineerLogin = await Data(await engineer.PostAsJsonAsync("/api/auth/login",
            new { email = "engineer@example.com", password = "Test-password-123!" }));
        engineer.DefaultRequestHeaders.Authorization = new("Bearer", engineerLogin.GetProperty("accessToken").GetString());
        using var forbidden = await engineer.PutAsJsonAsync(Root + $"/products/{typeId}",
            new { title = "Không có quyền", measurements = Array.Empty<string>() });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        var rental = await Data(await engineer.GetAsync("/api/consultations/rental-catalog"));
        var offered = Assert.Single(rental.EnumerateArray(), row => row.GetProperty("id").GetInt32() == id);
        Assert.Contains("Độ dẫn điện", JsonSerializer.Deserialize<string[]>(offered.GetProperty("measurementsJson").GetString()!)!);
        Assert.Equal(id, offered.GetProperty("publicContentId").GetInt32());
        Assert.Equal(typeId, offered.GetProperty("inventoryDeviceTypeId").GetInt32());
        Assert.Equal(image.ToArray(), await engineer.GetByteArrayAsync($"/api/consultations/rental-catalog/{id}/image"));
        Assert.Equal("IN_STOCK", await Supply());
        Assert.Equal(HttpStatusCode.BadRequest, (await Excel("")).StatusCode);
        var device = Assert.Single((await Data(await admin.GetAsync(Root + $"/products/{typeId}/devices"))).EnumerateArray());
        Assert.Equal("000" + sku, device.GetProperty("deviceCode").GetString());
        var deviceId = device.GetProperty("id").GetInt32();
        (await admin.PutAsJsonAsync(Root + $"/devices/{deviceId}/status",
            new { expectedStatus = 0, status = 1, reason = "Failed bench inspection" })).EnsureSuccessStatusCode();
        Assert.Equal(0, await Available());
        Assert.Equal("OUT_OF_STOCK", await Supply());
        Assert.Equal(2, (await Data(await admin.GetAsync(Root + "/history?search=000" + sku))).GetArrayLength());
        await Data(await admin.PostAsJsonAsync($"/api/admin/public-devices/{id}/unpublish", new { expectedRevision = 2 }));
        var publicCatalog = await Data(await visitor.GetAsync(publicPath));
        Assert.DoesNotContain(publicCatalog.EnumerateArray(), item => item.GetProperty("id").GetInt32() == id);
    }

    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);
        using var payload = JsonDocument.Parse(body);
        return payload.RootElement.GetProperty("data").Clone();
    }
}
