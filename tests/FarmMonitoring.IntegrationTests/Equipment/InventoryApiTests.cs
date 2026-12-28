using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class InventoryApiTests(ApiFactory factory)
{
    private const string Root = "/api/admin/inventory";
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=";

    [Fact]
    public async Task AdminCategoriesShareCodesWithWorkbookAndKeepSkuLinks()
    {
        using var admin = factory.CreateApiClient();
        using var engineer = factory.CreateApiClient();
        async Task Login(HttpClient client, string email)
        {
            var result = await Data(await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" }));
            client.DefaultRequestHeaders.Authorization = new("Bearer", result.GetProperty("accessToken").GetString());
        }
        await Login(admin, "admin@example.com");
        await Login(engineer, "engineer@example.com");
        const string path = Root + "/categories";
        var sku = Guid.NewGuid().ToString("N").ToUpperInvariant();
        var code = "CAT-" + sku;
        var request = new { code = $"  {code.ToLowerInvariant()}  ", name = "  Cảm   biến  " };
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsJsonAsync(path, request)).StatusCode);
        foreach (var bad in new[] { request with { code = " " }, request with { name = "  " },
            request with { code = new string('a', 65) }, request with { name = new string('a', 201) } })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(path, bad)).StatusCode);
        var created = await Data(await admin.PostAsJsonAsync(path, request));
        Assert.Equal(code, created.GetProperty("code").GetString());
        Assert.Equal("Cảm biến", created.GetProperty("name").GetString());
        var id = created.GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path, request with { code = code })).StatusCode);
        var item = path + "/" + id;
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PutAsJsonAsync(item, request)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(item, request with { code = "DIFFERENT" })).StatusCode);

        using var book = new XLWorkbook(new MemoryStream(await admin.GetByteArrayAsync(Root + "/imports/template")));
        book.Worksheet("Danh_Muc").Cell("A2").Value = request.code;
        book.Worksheet("Danh_Muc").Cell("B2").Value = request.name;
        Product(book, 2, sku, "Cảm biến DHT11");
        StockRow(book, 2, sku);
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(stream.ToArray()), "file", "inventory.xlsx");
        await Data(await admin.PostAsync(Root + "/imports/excel", form));
        var renamed = await Data(await admin.PutAsJsonAsync(item, new { name = "Cảm biến nhiệt" }));
        Assert.Equal(1, renamed.GetProperty("skuCount").GetInt32());
        var category = Assert.Single((await Data(await admin.GetAsync(path))).EnumerateArray(), c => c.GetProperty("code").GetString() == code);
        Assert.Equal("Cảm biến nhiệt", category.GetProperty("name").GetString());
        async Task<JsonElement> ProductRow() => (await Data(await admin.GetAsync(Root + "/products"))).EnumerateArray()
            .Single(row => row.GetProperty("sku").GetString() == sku);
        var product = await ProductRow();
        Assert.Equal(id, product.GetProperty("categoryId").GetInt32());
        var url = Root + "/products/" + product.GetProperty("id").GetInt32();
        var edit = new { title = "Cảm biến DHT11", measurements = new[] { "air_temperature", "air_humidity" }, driverCode = "DHT11" };
        (await admin.PutAsJsonAsync(url, edit)).EnsureSuccessStatusCode();
        Assert.Equal(id, (await ProductRow()).GetProperty("categoryId").GetInt32());
        (await admin.PutAsJsonAsync(url, new { edit.title, edit.measurements, edit.driverCode, removeCategory = true })).EnsureSuccessStatusCode();
        Assert.Equal(JsonValueKind.Null, (await ProductRow()).GetProperty("categoryId").ValueKind);
        (await admin.PutAsJsonAsync(url, new { edit.title, edit.measurements, edit.driverCode, categoryId = id })).EnsureSuccessStatusCode();
        Assert.Equal(id, (await ProductRow()).GetProperty("categoryId").GetInt32());
    }

    [Fact]
    public async Task ManualAndExcelImportsDeriveMeasurementsFromSkuDriver()
    {
        using var admin = factory.CreateApiClient();
        var login = await Data(await admin.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@example.com", password = "Test-password-123!" }));
        admin.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("accessToken").GetString());
        var catalog = await Data(await admin.GetAsync("/api/installations/hardware-catalog"));
        var drivers = catalog.GetProperty("drivers").EnumerateArray().ToArray();
        Assert.Equal(new[] { "DHT11", "SOIL_MOISTURE" }, drivers.Select(d => d.GetProperty("code").GetString()).Order());
        var dhtDriver = drivers.Single(d => d.GetProperty("code").GetString() == "DHT11");
        Assert.Equal("DIGITAL", dhtDriver.GetProperty("signal").GetString());
        Assert.Equal(new[] { "air_humidity", "air_temperature" },
            dhtDriver.GetProperty("measurements").EnumerateArray().Select(m => m.GetString()).Order());
        using var unknown = await admin.PostAsJsonAsync(Root + "/imports", new
        {
            newType = true, quantity = 1, entries = new[] { new { sku = Guid.NewGuid().ToString("N"), batchCode = "L1",
                title = "Invalid driver", driverCode = "UNKNOWN_SENSOR", image = new { contentType = "image/png", dataBase64 = Png } } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        var soilDriver = Assert.Single(drivers, driver => driver.GetProperty("code").GetString() == "SOIL_MOISTURE");
        Assert.Equal("ANALOG", soilDriver.GetProperty("signal").GetString());
        Assert.Equal("soil_moisture", Assert.Single(soilDriver.GetProperty("measurements").EnumerateArray()).GetString());
        Assert.DoesNotContain(drivers, driver => driver.GetProperty("code").GetString() == "SOIL_MOISTURE_ANALOG");
        var dhtSku = "DHT-" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        var soilSku = "SOIL-" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        await Data(await admin.PostAsJsonAsync(Root + "/imports", new
        {
            newType = true, quantity = 1, entries = new[] { new { sku = dhtSku, batchCode = "L1", title = "DHT11", driverCode = "DHT11",
                image = new { contentType = "image/png", dataBase64 = Png } } }
        }));

        var template = await admin.GetByteArrayAsync(Root + "/imports/template");
        async Task<HttpResponseMessage> Upload(string? measurement, bool preview = false, bool legacy = false)
        {
            using var workbook = new XLWorkbook(new MemoryStream(template));
            Product(workbook, 2, soilSku, "Soil moisture", "SOIL_MOISTURE");
            var productsSheet = workbook.Worksheet("San_Pham");
            Assert.Equal("soil_moisture", productsSheet.Cell("G2").GetString());
            var driverRange = Assert.Single(workbook.DefinedNames.Single(x => x.Name == "InventoryDrivers").Ranges);
            Assert.Equal(drivers.Select(d => d.GetProperty("code").GetString()), driverRange.Cells().Select(c => c.GetString()));
            Assert.True(productsSheet.Cell("K1").IsEmpty());
            Assert.Contains(driverRange.Cells(), cell => cell.GetString() == "SOIL_MOISTURE");
            Assert.DoesNotContain(driverRange.Cells(), cell => cell.GetString() == "SOIL_MOISTURE_ANALOG");
            if (measurement is not null)
                productsSheet.Cell("G2").Value = measurement;
            else
            {
                var catalogRow = Assert.Single(productsSheet.Column("P").CellsUsed(),
                    cell => cell.GetString() == "SOIL_MOISTURE").Address.RowNumber;
                productsSheet.Cell(catalogRow, 17).Value = "air_temperature";
            }
            if (legacy) productsSheet.Cell("F2").Value = "SOIL_MOISTURE_ANALOG";
            StockRow(workbook, 2, soilSku);
            if (legacy) workbook.Worksheet("Nhap_Kho").Cell("B2").Value = "LOT-LEGACY";
            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(stream.ToArray()), "file", "NhapKho.xlsx");
            return await admin.PostAsync(Root + "/imports/excel" + (preview ? "/preview" : ""), form);
        }
        using (var invalid = await Upload("air_temperature")) Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var preview = await Data(await Upload(null, preview: true));
        Assert.Empty(preview.GetProperty("issues").EnumerateArray());
        Assert.Equal("SOIL_MOISTURE", Assert.Single(preview.GetProperty("products").EnumerateArray()).GetProperty("driverCode").GetString());
        await Data(await Upload(null));
        var legacyPreview = await Data(await Upload(null, preview: true, legacy: true));
        Assert.Empty(legacyPreview.GetProperty("issues").EnumerateArray());
        Assert.Equal("SOIL_MOISTURE", Assert.Single(legacyPreview.GetProperty("products").EnumerateArray()).GetProperty("driverCode").GetString());
        await Data(await Upload(null, legacy: true));

        var products = (await Data(await admin.GetAsync(Root + "/products"))).EnumerateArray().ToArray();
        var dht = Assert.Single(products, type => type.GetProperty("sku").GetString() == dhtSku);
        var soil = Assert.Single(products, type => type.GetProperty("sku").GetString() == soilSku);
        Assert.Equal("DHT11", dht.GetProperty("driverCode").GetString());
        Assert.Equal(new[] { "air_humidity", "air_temperature" }, JsonSerializer.Deserialize<string[]>(dht.GetProperty("measurementsJson").GetString()!));
        Assert.Equal("SOIL_MOISTURE", soil.GetProperty("driverCode").GetString());
        Assert.Equal(new[] { "soil_moisture" }, JsonSerializer.Deserialize<string[]>(soil.GetProperty("measurementsJson").GetString()!));
    }

    [Fact]
    public async Task UpgradesLegacySoilSkuWithoutChangingOtherHardware()
    {
        const string previous = "20261206145950_B944InventoryThreeSheet";
        const string target = "20261207090000_NormalizeSoilMoistureDriverCode";
        await using var historical = new ApiFactory { InitialMigration = previous, SeedAccounts = false };
        await historical.InitializeAsync();
        await using var scope = historical.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO inventory_device_types ("Sku", "Title", "Active", "DeploymentRole", "DriverCode", "SensorBoardCode", "MeasurementsJson")
            VALUES ('SOIL-LEGACY', 'Existing probe', TRUE, 'SENSOR', 'SOIL_MOISTURE_ANALOG', NULL, '["soil_moisture"]'),
                   ('DHT-UNCHANGED', 'Air sensor', TRUE, 'SENSOR', 'DHT11', NULL, NULL),
                   ('BOARD-UNCHANGED', 'Sensor gateway', TRUE, 'SENSOR_GATEWAY', NULL, 'NODEMCU_V2_ESP12E', NULL)
            """);

        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(target);
        var rows = await db.Set<InventoryDeviceType>().AsNoTracking().Where(x => x.Sku != null)
            .ToDictionaryAsync(x => x.Sku!);
        Assert.Equal("SOIL_MOISTURE", rows["SOIL-LEGACY"].DriverCode);
        Assert.Equal("[\"soil_moisture\"]", rows["SOIL-LEGACY"].MeasurementsJson);
        Assert.Equal("DHT11", rows["DHT-UNCHANGED"].DriverCode);
        Assert.Equal("NODEMCU_V2_ESP12E", rows["BOARD-UNCHANGED"].SensorBoardCode);
        await migrator.MigrateAsync(previous);
        Assert.Equal("SOIL_MOISTURE_ANALOG", await db.Set<InventoryDeviceType>().Where(x => x.Sku == "SOIL-LEGACY")
            .Select(x => x.DriverCode).SingleAsync());
    }

    [Fact]
    public async Task ManualReceiptAcceptsExactlyOneSku()
    {
        using var admin = factory.CreateApiClient();
        var login = await Data(await admin.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@example.com", password = "Test-password-123!" }));
        admin.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("accessToken").GetString());
        var sku = Guid.NewGuid().ToString("N").ToUpperInvariant();
        var entry = new { sku, batchCode = "LOT", title = "Thiết bị kiểm thử", measurements = new[] { "Độ dẫn điện" },
            purchasePrice = 28000, image = new { contentType = "image/png", dataBase64 = Png } };
        Task<HttpResponseMessage> Import(object body) => admin.PostAsJsonAsync(Root + "/imports", body);
        using var bulk = await Import(new { quantity = 1, entries = new[] { entry, entry with { batchCode = "LOT2" } } });
        Assert.Equal(HttpStatusCode.BadRequest, bulk.StatusCode);
        await Data(await Import(new { quantity = 1, newType = true, entries = new[] { entry } }));
        using var duplicateType = await Import(new { quantity = 1, newType = true, entries = new[] { entry with { batchCode = "LOT2" } } });
        Assert.Equal(HttpStatusCode.Conflict, duplicateType.StatusCode);
        using var duplicateCode = await Import(new { quantity = 1, entries = new[] { new { sku, batchCode = "LOT", deviceCode = sku + "-LOT-0001" } } });
        Assert.Equal(HttpStatusCode.BadRequest, duplicateCode.StatusCode);
        await Data(await Import(new { quantity = 1, entries = new[] { new { sku, batchCode = "LOT2", purchasePrice = 25000 } } }));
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
        byte[] Workbook(Action<XLWorkbook>? change = null)
        {
            using var workbook = new XLWorkbook(new MemoryStream(template));
            Product(workbook, 2, sku, "Thiết bị kiểm thử");
            StockRow(workbook, 2, sku);
            StockRow(workbook, 3, sku);
            change?.Invoke(workbook);
            using var output = new MemoryStream();
            workbook.SaveAs(output);
            return output.ToArray();
        }
        async Task<HttpResponseMessage> Upload(byte[] bytes, bool preview = false, string? confirmation = null)
        {
            using var form = new MultipartFormDataContent();
            if (confirmation != null) form.Add(new StringContent(confirmation), "confirmationKey");
            form.Add(new ByteArrayContent(bytes), "file", "NhapKho.xlsx");
            return await admin.PostAsync(Root + "/imports/excel" + (preview ? "/preview" : ""), form);
        }
        async Task<JsonElement> FindType()
        {
            var catalog = await Data(await admin.GetAsync(Root + "/products"));
            return catalog.EnumerateArray().SingleOrDefault(row => row.GetProperty("sku").GetString() == sku);
        }
        Action<XLWorkbook>[] invalid =
        [
            book => book.Worksheet("Nhap_Kho").Cell("C3").Clear(),
            book => book.Worksheet("Nhap_Kho").Cell("C3").Value = 500,
            book => book.Worksheet("Nhap_Kho").Cell("D3").Value = -1,
            book => book.Worksheet("Nhap_Kho").Cell("D3").Value = "không hợp lệ",
            book => book.Worksheet("Nhap_Kho").Cell("E3").Value = "không hợp lệ",
            book => book.Worksheet("Nhap_Kho").Cell("E3").Value = "2099-01-01",
            book => book.Worksheet("Nhap_Kho").Cell("A3").Value = "MISSING-SKU",
            book => book.Worksheet("San_Pham").Cell("B2").Value = "MISSING-CATEGORY",
            book => book.Worksheet("San_Pham").Cell("F2").Value = "INVALID-DRIVER",
            book => book.Worksheet("San_Pham").Cell("J2").Value = "INVALID-BOARD",
            book => book.Worksheet("San_Pham").Cell("D2").Value = "https://example.test/image.png",
            book => book.Worksheet("San_Pham").Cell("O2").Value = "extra",
            book => book.Worksheet("Nhap_Kho").Cell("D3").FormulaA1 = "1+1",
            book => book.Worksheet("San_Pham").Cell("G2").FormulaA1 = "\"air_temperature\"",
            book => book.Worksheet("San_Pham").Delete(),
            book => Product(book, 3, sku, "SKU trùng")
        ];
        foreach (var change in invalid)
        {
            var bytes = Workbook(change);
            var preview = await Data(await Upload(bytes, preview: true));
            Assert.All(preview.GetProperty("issues").EnumerateArray(), issue =>
            {
                Assert.True(issue.GetProperty("row").GetInt32() >= 1);
                Assert.False(string.IsNullOrWhiteSpace(issue.GetProperty("sheet").GetString()));
                Assert.False(string.IsNullOrWhiteSpace(issue.GetProperty("column").GetString()));
            });
            Assert.NotEmpty(preview.GetProperty("issues").EnumerateArray());
            using var rejected = await Upload(bytes);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Equal(JsonValueKind.Undefined, (await FindType()).ValueKind);
        }
        var valid = Workbook(book =>
        {
            var products = book.Worksheet("San_Pham");
            Assert.Equal("Hình ảnh", products.Cell("D1").GetString());
            Assert.Contains("InventoryDrivers", products.Cell("F2").GetDataValidation().Value);
            Assert.True(products.Cell("J1").IsEmpty());
            using var image = new MemoryStream(Convert.FromBase64String(Png));
            products.AddPicture(image).MoveTo(products.Cell("D2"));
        });
        var withImage = await Data(await Upload(valid, preview: true));
        Assert.Empty(withImage.GetProperty("issues").EnumerateArray());
        Assert.Equal(Png, withImage.GetProperty("products")[0].GetProperty("image").GetProperty("dataBase64").GetString());
        Assert.Equal(JsonValueKind.Undefined, (await FindType()).ValueKind);
        var stale = Workbook(book =>
        {
            book.Worksheet("San_Pham").Cell("C2").Value = "Stale title";
        });
        var initialStalePreview = await Data(await Upload(stale, preview: true));
        Assert.Empty(initialStalePreview.GetProperty("issues").EnumerateArray());
        Assert.Equal(2, initialStalePreview.GetProperty("validDevices").GetInt32());
        Assert.Single(withImage.GetProperty("warnings").EnumerateArray());
        Assert.Equal(HttpStatusCode.Conflict, (await Upload(valid)).StatusCode);
        var key = withImage.GetProperty("confirmationKey").GetString();
        var results = await Task.WhenAll(Upload(valid, confirmation: key), Upload(valid, confirmation: key));
        var imported = await Task.WhenAll(results.Select(Data));
        Assert.Single(imported, row => row.GetProperty("alreadyImported").GetBoolean());
        Assert.Equal(imported[0].GetProperty("receipts")[0].GetProperty("id").GetInt32(),
            imported[1].GetProperty("receipts")[0].GetProperty("id").GetInt32());
        Assert.All(results, response => response.Dispose());
        Assert.Equal(2, (await FindType()).GetProperty("total").GetInt32());
        Assert.True((await Data(await Upload(valid))).GetProperty("alreadyImported").GetBoolean());
        using var rejectedAfterPreview = await Upload(stale);
        Assert.Equal(HttpStatusCode.BadRequest, rejectedAfterPreview.StatusCode);
        Assert.Equal(2, (await FindType()).GetProperty("total").GetInt32());
        var stalePreview = await Data(await Upload(stale, preview: true));
        Assert.Contains(stalePreview.GetProperty("issues").EnumerateArray(), issue => issue.GetProperty("column").GetString() == "Tên sản phẩm");

        var newSku = sku + "-NEW";
        var mixed = Workbook(book =>
        {
            Product(book, 3, newSku, "Thiết bị cùng phiếu", categoryRow: 3);
            StockRow(book, 2, sku);
            StockRow(book, 3, newSku);
            book.Worksheet("Nhap_Kho").Cell("E3").Value = "2026-01-02";
        });
        Assert.Equal(2, (await Data(await Upload(mixed))).GetProperty("receipts").GetArrayLength());
        var restocked = await FindType();
        Assert.Equal(3, restocked.GetProperty("total").GetInt32());
        Assert.Equal(Convert.FromBase64String(Png), await admin.GetByteArrayAsync(Root + $"/products/{restocked.GetProperty("id").GetInt32()}/image"));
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
            StockRow(workbook, 2, air, first ? 25000 : 28000);
            workbook.Worksheet("Nhap_Kho").Cell("C2").Value = first ? 30 : 20;
            if (first)
            {
                StockRow(workbook, 3, soil, 30000);
                workbook.Worksheet("Nhap_Kho").Cell("C3").Value = 50;
                Product(workbook, 2, air, "Cảm biến DHT11");
                Product(workbook, 3, soil, "Cảm biến độ ẩm đất", "SOIL_MOISTURE");
            }
            using var output = new MemoryStream();
            workbook.SaveAs(output);
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(output.ToArray()), "file", "NhapKho.xlsx");
            return (await Data(await admin.PostAsync(Root + "/imports/excel", form))).GetProperty("receipts")[0].GetProperty("id").GetInt32();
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
            Assert.False(type.GetProperty("hasImage").GetBoolean());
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
        Assert.Equal(new[] { "Danh_Muc", "San_Pham", "Nhap_Kho" }, workbook.Worksheets.Where(x => x.Visibility == XLWorksheetVisibility.Visible).Select(x => x.Name));
        Assert.NotNull(workbook.DefinedNames.SingleOrDefault(x => x.Name == "InventoryDrivers"));
        Assert.DoesNotContain(workbook.DefinedNames, x => x.Name == "InventoryBoards");
        Assert.Equal("@", workbook.Worksheet("Nhap_Kho").Cell("B2").Style.NumberFormat.Format);
        Product(workbook, 3, sku.ToUpperInvariant(), "Monitor", null, "OTHER", specifications: "Dải đo kiểm thử");
        workbook.Worksheet("San_Pham").Cell("G3").Value = "Độ pH đất; Nhiệt độ đất";
        StockRow(workbook, 3, sku, 25000);
        using var image = new MemoryStream(Convert.FromBase64String(Png));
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
        var preview = await Data(await Excel("/preview"));
        Assert.Equal(3, preview.GetProperty("serials")[0].GetProperty("row").GetInt32());
        Assert.Empty(preview.GetProperty("issues").EnumerateArray());
        Assert.Equal(JsonValueKind.Undefined, (await Type()).ValueKind);
        var receipt = await Data(await Excel(""));
        Assert.True(receipt.GetProperty("receipts")[0].GetProperty("id").GetInt32() > 0);
        Assert.Equal(1, await Available());
        var typeId = (await Type()).GetProperty("id").GetInt32();
        Assert.False((await Type()).GetProperty("hasImage").GetBoolean());
        var photo = new { title = "Monitor", measurements = new[] { "Độ pH đất", "Nhiệt độ đất" },
            image = new { contentType = "image/png", dataBase64 = Png } };
        (await admin.PutAsJsonAsync(Root + $"/products/{typeId}", photo)).EnsureSuccessStatusCode();
        var remove = new { photo.title, photo.measurements, removeImage = true };
        (await admin.PutAsJsonAsync(Root + $"/products/{typeId}", remove)).EnsureSuccessStatusCode();
        Assert.False((await Type()).GetProperty("hasImage").GetBoolean());
        (await admin.PutAsJsonAsync(Root + $"/products/{typeId}", photo)).EnsureSuccessStatusCode();
        Assert.Equal(image.ToArray(), await admin.GetByteArrayAsync(Root + $"/products/{typeId}/image"));
        var product = await Data(await admin.PostAsJsonAsync("/api/admin/public-devices", new
        {
            expectedRevision = 0, inventoryDeviceTypeId = typeId, title = "Monitor", body = "Field monitoring",
            estimatedMonthlyRentVnd = 15000, allowRental = true
        }));
        id = product.GetProperty("id").GetInt32();
        await Data(await admin.PostAsJsonAsync($"/api/admin/public-devices/{id}/publish", new { expectedRevision = 1, confirmSpecifications = true }));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(Root + $"/products/{typeId}", remove)).StatusCode);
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
        Assert.True((await Data(await Excel(""))).GetProperty("alreadyImported").GetBoolean());
        var device = Assert.Single((await Data(await admin.GetAsync(Root + $"/products/{typeId}/devices"))).EnumerateArray());
        Assert.Equal(sku.ToUpperInvariant() + "-LOT-0001", device.GetProperty("deviceCode").GetString());
        var deviceId = device.GetProperty("id").GetInt32();
        (await admin.PutAsJsonAsync(Root + $"/devices/{deviceId}/status",
            new { expectedStatus = 0, status = 1, reason = "Failed bench inspection" })).EnsureSuccessStatusCode();
        Assert.Equal(0, await Available());
        Assert.Equal("OUT_OF_STOCK", await Supply());
        Assert.Equal(2, (await Data(await admin.GetAsync(Root + "/history?search=" + sku.ToUpperInvariant()))).GetArrayLength());
        await Data(await admin.PostAsJsonAsync($"/api/admin/public-devices/{id}/unpublish", new { expectedRevision = 2 }));
        var publicCatalog = await Data(await visitor.GetAsync(publicPath));
        Assert.DoesNotContain(publicCatalog.EnumerateArray(), item => item.GetProperty("id").GetInt32() == id);
    }

    [Fact]
    public async Task ExcelUsesCatalogAndWarnsAcrossFormattingChanges()
    {
        using var admin = factory.CreateApiClient();
        var login = await Data(await admin.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@example.com", password = "Test-password-123!" }));
        admin.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("accessToken").GetString());
        var sku = Guid.NewGuid().ToString("N").ToUpperInvariant();
        async Task<XLWorkbook> Template() => new(new MemoryStream(await admin.GetByteArrayAsync(Root + "/imports/template")));
        async Task<HttpResponseMessage> Upload(byte[] bytes, bool preview = false, string? key = null)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(bytes), "file", "NhapKho.xlsx");
            if (key != null) form.Add(new StringContent(key), "confirmationKey");
            return await admin.PostAsync(Root + "/imports/excel" + (preview ? "/preview" : ""), form);
        }
        using var first = await Template();
        Product(first, 2, sku, "DHT11", role: "Cảm biến");
        StockRow(first, 2, sku);
        using var firstFile = new MemoryStream();
        first.SaveAs(firstFile);
        await Data(await Upload(firstFile.ToArray()));
        using var extra = await Template();
        Assert.Contains(extra.Worksheet("_Kho").Column(1).CellsUsed(), c => !c.HasFormula && c.GetString() == sku);
        Assert.Contains(extra.Worksheet("_Kho").Column(3).CellsUsed(), c => !c.HasFormula && c.GetString() == "CAT-" + sku);
        Assert.True(extra.Worksheet("Nhap_Kho").Cell("H2").HasFormula);
        StockRow(extra, 2, sku, 2000);
        using var extraFile = new MemoryStream();
        extra.SaveAs(extraFile);
        var check = await Data(await Upload(extraFile.ToArray(), true));
        Assert.Empty(check.GetProperty("categories").EnumerateArray());
        Assert.Empty(check.GetProperty("products").EnumerateArray());
        Assert.Empty(check.GetProperty("warnings").EnumerateArray());
        await Data(await Upload(extraFile.ToArray()));
        extra.Worksheet("Nhap_Kho").Column(1).Width = 45;
        using var saved = new MemoryStream();
        extra.SaveAs(saved);
        Task<HttpResponseMessage> Repeat(bool preview, string? key = null) => Upload(saved.ToArray(), preview, key);
        var review = await Data(await Repeat(true));
        Assert.Single(review.GetProperty("warnings").EnumerateArray());
        Assert.Equal(HttpStatusCode.Conflict, (await Repeat(false)).StatusCode);
        var ack = review.GetProperty("confirmationKey").GetString();
        Assert.False((await Data(await Repeat(false, ack))).GetProperty("alreadyImported").GetBoolean());
        Assert.True((await Data(await Repeat(false, ack))).GetProperty("alreadyImported").GetBoolean());
        using var next = await Template();
        var products = next.Worksheet("San_Pham");
        products.Cell("A2").Value = sku + "-B";
        products.Cell("B2").Value = "CAT-" + sku;
        products.Cell("C2").Value = "Gateway mới";
        products.Cell("I2").Value = "Gateway cảm biến";
        StockRow(next, 2, sku + "-B");
        using var nextFile = new MemoryStream();
        next.SaveAs(nextFile);
        var added = await Data(await Upload(nextFile.ToArray(), true));
        Assert.Equal("SENSOR_GATEWAY", added.GetProperty("products")[0].GetProperty("deploymentRole").GetString());
        await Data(await Upload(nextFile.ToArray()));
    }

    private static void Product(XLWorkbook workbook, int row, string sku, string title, string? driver = "DHT11",
        string role = "SENSOR", int categoryRow = 2, string specifications = "Dải đo kiểm thử\nĐiều kiện sử dụng")
    {
        var category = workbook.Worksheet("Danh_Muc");
        if (category.Cell(categoryRow, 1).IsEmpty())
        {
            category.Cell(categoryRow, 1).Value = "CAT-" + sku;
            category.Cell(categoryRow, 2).Value = "Danh mục kiểm thử";
        }
        var product = workbook.Worksheet("San_Pham");
        product.Cell(row, 1).Value = sku;
        product.Cell(row, 2).Value = category.Cell(categoryRow, 1).GetString();
        product.Cell(row, 3).Value = title;
        if (driver is not null) product.Cell(row, 6).Value = driver;
        product.Cell(row, 8).Value = specifications;
        product.Cell(row, 9).Value = role;
    }

    private static void StockRow(XLWorkbook workbook, int row, string sku, int? price = null)
    {
        var sheet = workbook.Worksheet("Nhap_Kho");
        sheet.Cell(row, 1).Value = sku;
        sheet.Cell(row, 2).Value = "LOT";
        sheet.Cell(row, 3).Value = 1;
        sheet.Cell(row, 4).Value = price ?? 1000;
        sheet.Cell(row, 5).Value = "2026-01-01";
    }

    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);
        using var payload = JsonDocument.Parse(body);
        return payload.RootElement.GetProperty("data").Clone();
    }
}
