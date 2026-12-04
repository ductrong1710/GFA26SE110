using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public class SensorManagementTests(ApiFactory factory)
{
    private async Task<HttpClient> Login(string email)
    {
        var client = factory.CreateApiClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        return client;
    }

    private static async Task<int> CreatedId(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt32();
    }

    [Fact]
    public async Task Administrator_registers_nodes_and_channels()
    {
        using var admin = await Login("admin@example.com");
        using var op = await Login("admin@example.com");
        var farm = await CreatedId(await admin.PostAsJsonAsync("/api/farms", new { name = "Sensor farm" }));
        await factory.AssignFarmAsync(farm, "owner@example.com");
        var zone = await CreatedId(await admin.PostAsJsonAsync($"/api/farms/{farm}/zones", new { name = "Sensor zone" }));
        var typeCode = $"temperature-{Guid.NewGuid():N}";
        var type = await CreatedId(await op.PostAsJsonAsync("/api/sensor-types", new { code = typeCode, name = "Air Temperature", unit = "C" }));
        Assert.Equal(HttpStatusCode.Conflict, (await op.PostAsJsonAsync("/api/sensor-types", new { code = typeCode, name = "Duplicate" })).StatusCode);
        var code = $"SN-{Guid.NewGuid():N}";
        var nodeRequest = new { zoneId = zone, deviceCode = code, name = "Node", status = "OFFLINE", localX = 12.5m, localY = 3m, batteryPercent = 75m };
        var node = await CreatedId(await op.PostAsJsonAsync("/api/sensor-nodes", nodeRequest));
        Assert.Equal(HttpStatusCode.Conflict, (await op.PostAsJsonAsync("/api/sensor-nodes", nodeRequest)).StatusCode);
        var channelRequest = new { sensorTypeId = type, channelCode = "temperature", name = "Temperature" };
        var channel = await CreatedId(await op.PostAsJsonAsync($"/api/sensor-nodes/{node}/channels", channelRequest));
        Assert.Equal(HttpStatusCode.Conflict, (await op.PostAsJsonAsync($"/api/sensor-nodes/{node}/channels", channelRequest)).StatusCode);
        (await op.PutAsJsonAsync($"/api/sensor-channels/{channel}", new { sensorTypeId = type, channelCode = "temperature", name = "Updated", isActive = false })).EnsureSuccessStatusCode();
        (await op.PutAsJsonAsync($"/api/sensor-nodes/{node}", new { zoneId = zone, deviceCode = code, name = "Updated node", status = "ONLINE", batteryPercent = 80m })).EnsureSuccessStatusCode();
        (await op.PatchAsJsonAsync($"/api/sensor-nodes/{node}/status", new { status = "OFFLINE", isActive = false })).EnsureSuccessStatusCode();
        var result = (await admin.GetFromJsonAsync<JsonElement>($"/api/sensor-nodes/{node}")).GetProperty("data");
        Assert.False(result.GetProperty("isActive").GetBoolean());
        Assert.Equal("Updated node", result.GetProperty("name").GetString());
        Assert.Equal(80m, result.GetProperty("batteryPercent").GetDecimal());
        var channels = await admin.GetFromJsonAsync<JsonElement>($"/api/sensor-nodes/{node}/channels");
        Assert.False(channels.GetProperty("data")[0].GetProperty("isActive").GetBoolean());
        var nodes = await admin.GetFromJsonAsync<JsonElement>($"/api/sensor-nodes?zoneId={zone}&search={code}");
        Assert.Single(nodes.GetProperty("data").EnumerateArray());
        Assert.Equal(1, nodes.GetProperty("pagination").GetProperty("totalItems").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/sensor-types")).StatusCode);
        using var engineer = await Login("engineer@example.com");
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsJsonAsync("/api/sensor-nodes", nodeRequest)).StatusCode);
    }

    [Fact]
    public async Task Sensor_transfer_and_retirement_are_audited_with_metadata()
    {
        using var admin = await Login("admin@example.com");
        var farm = await CreatedId(await admin.PostAsJsonAsync("/api/farms", new { name = "Asset history farm" }));
        var first = await CreatedId(await admin.PostAsJsonAsync($"/api/farms/{farm}/zones", new { name = "First zone" }));
        var next = await CreatedId(await admin.PostAsJsonAsync($"/api/farms/{farm}/zones", new { name = "Next zone" }));
        var code = Guid.NewGuid().ToString("N");
        var node = await CreatedId(await admin.PostAsJsonAsync("/api/sensor-nodes", new { zoneId = first, deviceCode = code, name = "Asset", status = "OFFLINE", serialNumber = "S-01", manufacturer = "Sensor maker", warrantyNotes = "One year" }));
        (await admin.PutAsJsonAsync($"/api/sensor-nodes/{node}", new { zoneId = next, deviceCode = code, name = "Asset", status = "OFFLINE", serialNumber = "S-01", manufacturer = "Sensor maker", warrantyNotes = "One year" })).EnsureSuccessStatusCode();
        (await admin.PatchAsJsonAsync($"/api/sensor-nodes/{node}/status", new { status = "OFFLINE", isActive = false })).EnsureSuccessStatusCode();
        var result = (await admin.GetFromJsonAsync<JsonElement>($"/api/sensor-nodes/{node}")).GetProperty("data");
        Assert.Equal(next, result.GetProperty("zoneId").GetInt32());
        Assert.Equal(farm, result.GetProperty("farmId").GetInt32());
        Assert.Equal("S-01", result.GetProperty("serialNumber").GetString());
        var history = (await admin.GetFromJsonAsync<JsonElement>($"/api/sensor-nodes/{node}/history")).GetProperty("data").EnumerateArray().ToArray();
        Assert.Equal(new[] { "RETIRED", "TRANSFERRED", "REGISTERED" }, history.Select(x => x.GetProperty("action").GetString()).ToArray());
        Assert.All(history, x => Assert.True(x.GetProperty("actorId").GetInt32() > 0));
    }

    [Fact]
    public async Task Sensor_validation_foreign_keys_and_authorization_are_enforced()
    {
        using var op = await Login("admin@example.com");
        Assert.Equal(HttpStatusCode.BadRequest, (await op.PostAsJsonAsync("/api/sensor-types", new { code = "", name = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await op.PostAsJsonAsync("/api/sensor-nodes", new { zoneId = 1, deviceCode = "X", name = "X", status = "ONLINE", batteryPercent = 101 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await op.PostAsJsonAsync("/api/sensor-nodes", new { zoneId = int.MaxValue, deviceCode = "X", name = "X", status = "OFFLINE" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await op.GetAsync("/api/sensor-nodes/2147483647/channels")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await op.PutAsJsonAsync("/api/sensor-channels/2147483647", new { sensorTypeId = 1, channelCode = "x", isActive = true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await op.GetAsync("/api/sensor-nodes?pageSize=101")).StatusCode);
        using var anonymous = factory.CreateApiClient();
        foreach (var path in new[] { "/api/sensor-types", "/api/sensor-nodes", "/api/sensor-nodes/1/channels" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
    }
}
