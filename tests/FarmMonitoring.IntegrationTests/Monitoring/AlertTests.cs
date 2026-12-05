using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public class AlertTests(ApiFactory factory)
{
    [Fact]
    public async Task Monitoring_detects_timeout_and_low_battery_once_and_ignores_inactive_sensors()
    {
        int activeNode, inactiveNode, gatewayId, uavId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var zone = new Zone { Name = "Monitoring zone", CreatedAt = DateTimeOffset.UtcNow,
                Farm = new Farm { Name = "Monitoring farm", CreatedAt = DateTimeOffset.UtcNow } };
            SensorThreshold Threshold(bool active) => new()
            {
                DataTimeoutMinutes = 1, LowBatteryPercent = 20, CreatedAt = DateTimeOffset.UtcNow.AddHours(-1),
                SensorChannel = new SensorChannel { ChannelCode = "value", CreatedAt = DateTimeOffset.UtcNow.AddHours(-1),
                    SensorType = new SensorType { Code = Guid.NewGuid().ToString("N"), Name = "Monitoring value" },
                    SensorNode = new SensorNode { DeviceCode = Guid.NewGuid().ToString("N"), Name = "Monitor sensor", Status = "OFFLINE", IsActive = active,
                        BatteryPercent = 5, CreatedAt = DateTimeOffset.UtcNow.AddHours(-1), Zone = zone } }
            };
            var active = Threshold(true); var inactive = Threshold(false);
            db.SensorThresholds.AddRange(active, inactive);
            var gateway = new Gateway { Code = Guid.NewGuid().ToString("N"), Name = "Monitoring gateway", GatewayType = GatewayTypes.Uav, Status = "ERROR",
                CreatedAt = DateTimeOffset.UtcNow.AddHours(-1), LastSeenAt = DateTimeOffset.UtcNow.AddHours(-1) };
            var uav = new Uav { Code = Guid.NewGuid().ToString("N"), Name = "Monitoring UAV", Status = "ONLINE", BatteryPercent = 5, CreatedAt = DateTimeOffset.UtcNow };
            db.Gateways.Add(gateway); db.Uavs.Add(uav);
            await db.SaveChangesAsync();
            activeNode = active.SensorChannel.SensorNodeId; inactiveNode = inactive.SensorChannel.SensorNodeId;
            gatewayId = gateway.Id; uavId = uav.Id;
        }
        await using var monitored = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Monitoring:Enabled"] = "true", ["Monitoring:IntervalSeconds"] = "1" })));
        using var client = monitored.CreateClient();
        (int Sensor, int Gateway, int Uav) observed = default;
        for (var attempt = 0; attempt < 30 && observed != (2, 2, 1); attempt++)
        {
            await Task.Delay(200);
            await using var scope = factory.Services.CreateAsyncScope();
            var alerts = scope.ServiceProvider.GetRequiredService<AppDbContext>().Alerts;
            observed = (await alerts.CountAsync(x => x.SensorNodeId == activeNode),
                await alerts.CountAsync(x => x.GatewayId == gatewayId),
                await alerts.CountAsync(x => x.UavId == uavId));
        }
        Assert.Equal((2, 2, 1), observed);
        await Task.Delay(1200);
        await using var finalScope = factory.Services.CreateAsyncScope();
        var finalDb = finalScope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(2, await finalDb.Alerts.CountAsync(x => x.SensorNodeId == activeNode));
        Assert.Equal(0, await finalDb.Alerts.CountAsync(x => x.SensorNodeId == inactiveNode));
        Assert.Equal(2, await finalDb.Alerts.CountAsync(x => x.GatewayId == gatewayId));
        Assert.Equal(1, await finalDb.Alerts.CountAsync(x => x.UavId == uavId));
    }

    [Fact]
    public async Task Notification_feed_keeps_a_stable_cursor_and_marks_unloaded_rows_only_for_the_actor()
    {
        const string email = "notification-feed@example.test";
        const string otherEmail = "other-notification-feed@example.test";
        int[] expected;
        int otherId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var passwords = scope.ServiceProvider.GetRequiredService<FarmMonitoring.Application.Interfaces.IPasswordService>();
            var role = await db.Roles.SingleAsync(x => x.Name == RoleNames.FarmOwner);
            var time = new DateTimeOffset(2026, 12, 5, 15, 31, 54, TimeSpan.Zero);
            User Account(string address)
            {
                var user = new User { Email = address, FullName = "Notification test", IsActive = true, CreatedAt = time };
                user.PasswordHash = passwords.Hash(user, "Test-password-123!");
                user.UserRoles.Add(new UserRole { RoleId = role.Id });
                return user;
            }
            var actor = Account(email);
            var other = Account(otherEmail);
            var rows = Enumerable.Range(1, 35).Select(i => new Notification
            {
                User = actor, Channel = NotificationChannel.WEB, CreatedAt = time,
                Status = i % 5 == 0 ? NotificationStatus.READ : NotificationStatus.UNREAD,
                Subject = i == 1 ? "Thanh toán thiết bị" : $"Fixture {i}",
                Message = i == 1 ? "Đặt cọc hồ sơ HĐ-592." : "Notification fixture."
            }).ToArray();
            var privateRow = new Notification { User = other, Channel = NotificationChannel.WEB, CreatedAt = time,
                Status = NotificationStatus.UNREAD, Subject = "Other account", Message = "Private fixture." };
            db.Notifications.AddRange(rows);
            db.Notifications.Add(privateRow);
            await db.SaveChangesAsync();
            expected = rows.Select(x => x.Id).OrderDescending().ToArray();
            otherId = privateRow.Id;
        }

        using var client = await Login(email);
        using var outsider = await Login(otherEmail);
        const string url = "/api/notifications?feed=true";
        async Task<JsonElement> Page(string suffix = "") =>
            (await client.GetFromJsonAsync<JsonElement>(url + suffix)).GetProperty("data");
        var first = await Page();
        Assert.Equal(28, first.GetProperty("unreadCount").GetInt32());
        var page = first;
        var observed = new List<int>();
        foreach (var count in new[] { 10, 10, 10, 5 })
        {
            var items = page.GetProperty("items").EnumerateArray().ToArray();
            Assert.Equal(count, items.Length);
            observed.AddRange(items.Select(x => x.GetProperty("id").GetInt32()));
            var cursor = page.GetProperty("nextCursor");
            if (cursor.ValueKind != JsonValueKind.Null)
            {
                if (observed.Count == 10)
                {
                    await using var scope = factory.Services.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    var actorId = await db.Users.Where(x => x.Email == email).Select(x => x.Id).SingleAsync();
                    db.Notifications.Add(new Notification { UserId = actorId, Channel = NotificationChannel.WEB,
                        Status = NotificationStatus.UNREAD, CreatedAt = DateTimeOffset.Parse("2026-12-06T00:00:00Z"),
                        Subject = "New item", Message = "New notification fixture." });
                    await db.SaveChangesAsync();
                }
                var timestamp = Uri.EscapeDataString(cursor.GetProperty("beforeCreatedAt").GetString()!);
                page = await Page($"&beforeCreatedAt={timestamp}&beforeId={cursor.GetProperty("beforeId").GetInt32()}");
            }
        }
        Assert.Equal(expected, observed);
        Assert.Equal(JsonValueKind.Null, page.GetProperty("nextCursor").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(url + "&beforeId=1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsync($"/api/notifications/{otherId}/read", null)).StatusCode);
        foreach (var term in new[] { "đặt cọc hồ sơ hđ-592", "dat coc ho so hd-592", "thanh toan thiet bi" })
        {
            var result = await Page("&unreadOnly=true&group=payment&term=" + Uri.EscapeDataString(term));
            var match = Assert.Single(result.GetProperty("items").EnumerateArray());
            Assert.Equal(expected[^1], match.GetProperty("id").GetInt32());
        }
        Assert.Empty((await Page("&group=contract&term=hd-592")).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsync($"/api/notifications/{otherId}/unread", null)).StatusCode);
        var unread = await Page("&unreadOnly=true");
        Assert.Equal(29, unread.GetProperty("unreadCount").GetInt32());
        Assert.All(unread.GetProperty("items").EnumerateArray(), x => Assert.Equal("UNREAD", x.GetProperty("status").GetString()));
        var bulk = await client.PatchAsync("/api/notifications/read", null);
        bulk.EnsureSuccessStatusCode();
        Assert.Equal(29, (await bulk.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetInt32());
        Assert.Empty((await Page("&unreadOnly=true")).GetProperty("items").EnumerateArray());
        var restored = await client.PatchAsync($"/api/notifications/{expected[^1]}/unread", null);
        restored.EnsureSuccessStatusCode();
        var nowUnread = await Page("&unreadOnly=true&group=payment");
        Assert.Equal(1, nowUnread.GetProperty("unreadCount").GetInt32());
        Assert.Equal(expected[^1], Assert.Single(nowUnread.GetProperty("items").EnumerateArray()).GetProperty("id").GetInt32());
        var privateFeed = (await outsider.GetFromJsonAsync<JsonElement>(url + "&summary=true")).GetProperty("data");
        Assert.Equal(1, privateFeed.GetProperty("unreadCount").GetInt32());
    }


    private async Task<HttpClient> Login(string email)
    {
        var client = factory.CreateApiClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        return client;
    }
    [Fact]
    public async Task Threshold_alerts_deduplicate_and_preserve_lifecycle_and_private_notifications()
    {
        int farmId, gatewayId, nodeId; string nodeCode;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var channel = new SensorChannel { ChannelCode = "temperature", CreatedAt = DateTimeOffset.UtcNow,
                SensorType = new SensorType { Code = Guid.NewGuid().ToString("N"), Name = "Temperature" },
                SensorNode = new SensorNode { DeviceCode = Guid.NewGuid().ToString("N"), Name = "Alert sensor", Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow,
                    Zone = new Zone { Name = "Alert zone", CreatedAt = DateTimeOffset.UtcNow, Farm = new Farm { Name = "Alert farm", CreatedAt = DateTimeOffset.UtcNow } } } };
            db.SensorThresholds.Add(new SensorThreshold { SensorChannel = channel, MaxValue = 30m, CreatedAt = DateTimeOffset.UtcNow });
            var gateway = new Gateway { Code = "alerts-gateway", Name = "Alert gateway", Status = "ONLINE", GatewayType = GatewayTypes.Uav, CreatedAt = DateTimeOffset.UtcNow };
            db.Gateways.Add(gateway);
            await db.SaveChangesAsync();
            await factory.AssignFarmAsync(channel.SensorNode.Zone.FarmId, "owner@example.com");
            await factory.SeedRentalAsync(channel.SensorNode.Zone.FarmId, null, gateway.Id);
            farmId = channel.SensorNode.Zone.FarmId; gatewayId = gateway.Id; nodeId = channel.SensorNodeId; nodeCode = channel.SensorNode.DeviceCode;
        }
        await factory.SeedSensorGatewayRegistrationAsync(farmId, nodeId, gatewayId);
        await factory.SeedDeviceCredentialAsync(gatewayId);
        using var device = factory.CreateApiClient();
        device.DefaultRequestHeaders.Add("X-Gateway-Code", "alerts-gateway");
        device.DefaultRequestHeaders.Add("X-Api-Key", factory.DeviceKey);
        object Batch(string key) => new { batchKey = key, records = new[] { new { sensorNodeCode = nodeCode, channelCode = "temperature", sourceRecordKey = key, value = 40m, measuredAt = DateTimeOffset.UtcNow.AddMinutes(-1), collectedAt = DateTimeOffset.UtcNow } } };
        var syncs = await Task.WhenAll(new[] { "alert-one", "alert-two" }.Select(key => device.PostAsJsonAsync($"/api/device/gateways/{gatewayId}/sync", Batch(key))));
        foreach (var response in syncs)
        {
            response.EnsureSuccessStatusCode();
            Assert.Equal(1, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accepted").GetInt32());
        }
        using var admin = await Login("admin@example.com");
        var listResponse = await admin.GetAsync($"/api/alerts?sensorNodeId={nodeId}");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var list = (await listResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Single(list.EnumerateArray());
        var id = list[0].GetProperty("id").GetInt32();
        Assert.Equal("OPEN", list[0].GetProperty("status").GetString());
        var ack = await admin.PostAsJsonAsync($"/api/alerts/{id}/acknowledge", new { note = "Investigating" });
        ack.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync($"/api/alerts/{id}/acknowledge", new { note = "Again" })).StatusCode);
        (await admin.PostAsJsonAsync($"/api/alerts/{id}/notes", new { note = "Checked sensor" })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/alerts/{id}/close", new { note = "Resolved" })).EnsureSuccessStatusCode();
        var detail = (await admin.GetFromJsonAsync<JsonElement>($"/api/alerts/{id}")).GetProperty("data");
        Assert.Equal("CLOSED", detail.GetProperty("status").GetString());
        Assert.Equal(4, detail.GetProperty("history").GetArrayLength());
        var notifications = (await admin.GetFromJsonAsync<JsonElement>($"/api/notifications?alertId={id}")).GetProperty("data");
        Assert.Single(notifications.EnumerateArray());
        var notificationId = notifications[0].GetProperty("id").GetInt32();
        using var op = await Login("owner@example.com");
        Assert.Equal(HttpStatusCode.NotFound, (await op.PatchAsJsonAsync($"/api/notifications/{notificationId}/read", new { })).StatusCode);
        (await admin.PatchAsJsonAsync($"/api/notifications/{notificationId}/read", new { })).EnsureSuccessStatusCode();
        (await device.PostAsJsonAsync($"/api/device/gateways/{gatewayId}/sync", Batch("alert-three"))).EnsureSuccessStatusCode();
        Assert.Equal(2, (await admin.GetFromJsonAsync<JsonElement>($"/api/alerts?sensorNodeId={nodeId}")).GetProperty("pagination").GetProperty("totalItems").GetInt32());
    }
}
