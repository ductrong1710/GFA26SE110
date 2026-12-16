using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class InventoryFirmwareDriverTests(ApiFactory factory)
{
    private const string Root = "/api/admin/inventory";
    private const string Catalog = "/api/admin/sensor-drivers";
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=";

    [Fact]
    public async Task Sensor_requires_a_driver_and_gateway_defaults_to_esp8266()
    {
        using var admin = await Login();
        var sku = Guid.NewGuid().ToString("N");
        Task<HttpResponseMessage> Import(string deploymentRole) => admin.PostAsJsonAsync(Root + "/imports",
            new { newType = true, quantity = 1, entries = new[] { new { sku, title = "Gateway", batchCode = "LOT", deploymentRole } } });
        Assert.Equal(HttpStatusCode.BadRequest, (await Import("SENSOR")).StatusCode);
        await Data(await Import("SENSOR_GATEWAY"));
        var product = await Product(admin, sku);
        Assert.Equal("NODEMCU_V2_ESP12E", product.GetProperty("sensorBoardCode").GetString());
        var path = Root + "/products/" + product.GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(path,
            new { title = "Sensor", measurements = Array.Empty<string>(), deploymentRole = "SENSOR", sensorBoardCode = "" })).StatusCode);
    }

    [Fact]
    public async Task Published_binding_is_sku_scoped_and_deprecated_history_survives_serial_imports()
    {
        using var admin = await Login();
        var (id, board) = await Publish(admin);
        var sku = Guid.NewGuid().ToString("N");
        await Data(await admin.PostAsJsonAsync(Root + "/imports", new { newType = true, quantity = 1, entries = new[] { Entry(sku, id) } }));
        var product = await Product(admin, sku);
        Assert.Equal(id, product.GetProperty("firmwareDriverId").GetInt32());
        Assert.Equal(board, product.GetProperty("firmwareDriver").GetProperty("boardType").GetString());
        Assert.Equal("1.1.0", product.GetProperty("firmwareDriver").GetProperty("firmwareVersion").GetString());
        Assert.Equal("DHT11", product.GetProperty("driverCode").GetString());
        await Deprecate(admin, board);
        await Data(await admin.PostAsJsonAsync(Root + "/imports", new { quantity = 1, entries = new[] { new { sku, batchCode = "LOT" } } }));
        product = await Product(admin, sku);
        Assert.Equal(2, product.GetProperty("total").GetInt32());
        Assert.Equal("DEPRECATED", product.GetProperty("firmwareDriver").GetProperty("status").GetString());
        var path = Root + "/products/" + product.GetProperty("id").GetInt32();
        (await admin.PutAsJsonAsync(path, new { title = "Updated sensor", measurements = Array.Empty<string>(), firmwareDriverId = id })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(path,
            new { title = "Wrong role", measurements = Array.Empty<string>(), deploymentRole = "UAV", firmwareDriverId = id })).StatusCode);
        (await admin.PutAsJsonAsync(path, new { title = "Unconfigured", measurements = Array.Empty<string>(), firmwareDriverId = 0 })).EnsureSuccessStatusCode();
        Assert.Equal(JsonValueKind.Null, (await Product(admin, sku)).GetProperty("firmwareDriverId").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(path,
            new { title = "Deprecated selection", measurements = Array.Empty<string>(), firmwareDriverId = id })).StatusCode);
    }

    [Fact]
    public async Task Invalid_or_incompatible_new_selections_leave_inventory_unchanged()
    {
        using var admin = await Login();
        var (id, board) = await Publish(admin);
        foreach (var entry in new[] { Entry(Guid.NewGuid().ToString("N"), int.MaxValue),
            Entry(Guid.NewGuid().ToString("N"), id) with { sensorBoardCode = "NODEMCU_V2_ESP12E" },
            Entry(Guid.NewGuid().ToString("N"), -1) })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(Root + "/imports", new { quantity = 1, entries = new[] { entry } })).StatusCode);
            Assert.DoesNotContain((await Data(await admin.GetAsync(Root + "/products"))).EnumerateArray(),
                product => product.GetProperty("sku").GetString() == entry.sku.ToUpperInvariant());
        }
        await Deprecate(admin, board);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(Root + "/imports",
            new { quantity = 1, entries = new[] { Entry(Guid.NewGuid().ToString("N"), id) } })).StatusCode);
    }

    [Fact]
    public async Task Excel_preview_and_confirmation_revalidate_driver_and_accept_optional_firmware()
    {
        using var admin = await Login();
        var (id, board) = await Publish(admin);
        var sku = Guid.NewGuid().ToString("N");
        var template = await admin.GetByteArrayAsync(Root + "/imports/template");
        byte[] Workbook(bool previous = false, bool mismatch = false)
        {
            using var book = new XLWorkbook(new MemoryStream(template));
            var categories = book.Worksheet("Danh_Muc");
            categories.Cell("A2").Value = "SENSORS"; categories.Cell("B2").Value = "Sensors";
            var sheet = book.Worksheet("San_Pham");
            Assert.True(sheet.Cell("K1").IsEmpty());
            // Simulate a previously downloaded template with the optional technical column.
            sheet.Cell("J1").Value = "BoardProfile";
            sheet.Cell("K1").Value = "FirmwareDriverId";
            sheet.Cell("A2").Value = sku; sheet.Cell("B2").Value = "SENSORS";
            sheet.Cell("C2").Value = "Excel sensor"; sheet.Cell("F2").Value = "DHT11";
            sheet.Cell("I2").Value = "SENSOR"; sheet.Cell("K2").Value = mismatch ? int.MaxValue : id;
            var stock = book.Worksheet("Nhap_Kho");
            stock.Cell("A2").Value = sku;
            stock.Cell("B2").Value = "L1";
            stock.Cell("C2").Value = 2;
            stock.Cell("D2").Value = 1000;
            stock.Cell("E2").Value = DateTime.UtcNow.Date;
            if (previous) sheet.Cell("K2").Clear();
            using var output = new MemoryStream(); book.SaveAs(output); return output.ToArray();
        }
        async Task<HttpResponseMessage> Upload(byte[] bytes, bool preview)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(bytes), "file", "drivers.xlsx");
            return await admin.PostAsync(Root + "/imports/excel" + (preview ? "/preview" : ""), form);
        }
        var valid = Workbook();
        Assert.Empty((await Data(await Upload(valid, true))).GetProperty("issues").EnumerateArray());
        Assert.Contains((await Data(await Upload(Workbook(mismatch: true), true))).GetProperty("issues").EnumerateArray(), row => row.GetProperty("column").GetString() == "FirmwareDriverId");
        var pendingSku = sku;
        sku = Guid.NewGuid().ToString("N");
        await Data(await Upload(Workbook(), false));
        var confirmed = await Product(admin, sku);
        Assert.Equal(id, confirmed.GetProperty("firmwareDriverId").GetInt32());
        Assert.Equal(2, confirmed.GetProperty("total").GetInt32());
        sku = pendingSku;
        await Deprecate(admin, board);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(valid, false)).StatusCode);
        await Data(await Upload(Workbook(previous: true), false));
        var product = await Product(admin, sku);
        Assert.Equal(2, product.GetProperty("total").GetInt32());
        Assert.Equal(JsonValueKind.Null, product.GetProperty("firmwareDriverId").ValueKind);
    }

    private static object Image() => new { contentType = "image/png", dataBase64 = Png };
    [Fact]
    public async Task Existing_serial_import_cannot_replace_sku_binding_and_anonymous_users_cannot_select()
    {
        using var admin = await Login();
        var (id, _) = await Publish(admin);
        var (other, _) = await Publish(admin);
        var sku = Guid.NewGuid().ToString("N");
        await Data(await admin.PostAsJsonAsync(Root + "/imports", new { quantity = 1, entries = new[] { Entry(sku, id) } }));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(Root + "/imports",
            new { quantity = 1, entries = new[] { new { sku, batchCode = "LOT", firmwareDriverId = other } } })).StatusCode);
        var product = await Product(admin, sku);
        Assert.Equal(id, product.GetProperty("firmwareDriverId").GetInt32());
        Assert.Equal(1, product.GetProperty("total").GetInt32());
        using var anonymous = factory.CreateApiClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(Root + "/products/" + product.GetProperty("id").GetInt32(),
            new { title = "Unauthorized", measurements = Array.Empty<string>(), firmwareDriverId = other })).StatusCode);
        (await admin.PutAsJsonAsync(Root + "/products/" + product.GetProperty("id").GetInt32(),
            new { title = "Same SKU", measurements = Array.Empty<string>(), firmwareDriverId = other })).EnsureSuccessStatusCode();
        Assert.Equal(other, (await Product(admin, sku)).GetProperty("firmwareDriverId").GetInt32());
    }

    [Fact]
    public async Task Concurrent_imports_and_deprecation_preserve_one_sku_and_one_physical_serial()
    {
        using var admin = await Login();
        var (id, board) = await Publish(admin);
        var sku = Guid.NewGuid().ToString("N");
        var requests = Enumerable.Range(0, 2).Select(_ => admin.PostAsJsonAsync(Root + "/imports",
            new { newType = true, quantity = 1, entries = new[] { Entry(sku, id) } })).ToArray();
        var deprecation = Deprecate(admin, board);
        var responses = await Task.WhenAll(requests);
        await deprecation;
        Assert.InRange(responses.Count(x => x.IsSuccessStatusCode), 0, 1);
        Assert.All(responses.Where(x => !x.IsSuccessStatusCode), x => Assert.Contains(x.StatusCode, new[] { HttpStatusCode.BadRequest, HttpStatusCode.Conflict }));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(responses.Count(x => x.IsSuccessStatusCode), await db.Set<InventoryDeviceType>().CountAsync(x => x.Sku == sku.ToUpperInvariant()));
        Assert.Equal(responses.Count(x => x.IsSuccessStatusCode), await db.Set<InventoryDevice>().CountAsync(x => x.DeviceCode == sku.ToUpper() + "-LOT-0001"));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(Root + "/imports",
            new { quantity = 1, entries = new[] { Entry(Guid.NewGuid().ToString("N"), id) } })).StatusCode);
    }

    [Fact]
    public async Task Migration_keeps_legacy_sku_profile_and_leaves_firmware_unconfigured()
    {
        await using var historical = new ApiFactory { InitialMigration = "20261205050627_B941RentalVideoPolicyVersion" };
        await historical.InitializeAsync();
        await using var scope = historical.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO inventory_device_types ("Sku", "Title", "Active", "DeploymentRole", "DriverCode")
            VALUES ('PHASE7-OLD', 'Legacy sensor', TRUE, 'SENSOR', 'DHT11')
            """);
        await db.GetService<IMigrator>().MigrateAsync();
        var sku = await db.Set<InventoryDeviceType>().SingleAsync(x => x.Sku == "PHASE7-OLD");
        Assert.Equal("DHT11", sku.DriverCode);
        Assert.Equal("Legacy sensor", sku.Title);
        Assert.Null(sku.FirmwareDriverId);
        Assert.False(db.Database.HasPendingModelChanges());
    }
    private static EntryData Entry(string sku, int? id) => new(sku, "LOT", "Firmware sensor", Image(), id);
    private sealed record EntryData(string sku, string batchCode, string title, object image, int? firmwareDriverId, string? sensorBoardCode = null,
        string? driverCode = "DHT11");
    private async Task<HttpClient> Login()
    {
        var client = factory.CreateApiClient();
        var login = await Data(await client.PostAsJsonAsync("/api/auth/login", new { email = "admin@example.com", password = "Test-password-123!" }));
        client.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("accessToken").GetString()); return client;
    }
    private static async Task<(int, string)> Publish(HttpClient admin)
    {
        var board = "TEST_" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures/esp8266-driver-manifest.json")))!.AsObject();
        manifest["boardType"] = board;
        foreach (var driver in manifest["drivers"]!.AsArray()) driver!["supportedBoardTypes"] = new JsonArray(board);
        await Data(await admin.PostAsJsonAsync(Catalog + "/manifests", new { manifest, source = "Inventory test artifact" }));
        var rows = await Data(await admin.GetAsync(Catalog + "/DHT11?pageSize=100"));
        return (rows.EnumerateArray().Single(x => x.GetProperty("boardType").GetString() == board).GetProperty("id").GetInt32(), board);
    }
    private static async Task Deprecate(HttpClient admin, string board) => await Data(await admin.PatchAsJsonAsync(Catalog + "/DHT11/status",
        new { boardType = board, firmwareVersion = "1.1.0", expectedRevision = 1, status = "DEPRECATED", reason = "Inventory lifecycle test" }));
    private static async Task<JsonElement> Product(HttpClient admin, string sku) => (await Data(await admin.GetAsync(Root + "/products")))
        .EnumerateArray().Single(x => x.GetProperty("sku").GetString() == sku.ToUpperInvariant());
    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(); Assert.True(response.IsSuccessStatusCode, text);
        return JsonDocument.Parse(text).RootElement.GetProperty("data").Clone();
    }
}
