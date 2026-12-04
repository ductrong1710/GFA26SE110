using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class HistoricalSensorDataTests(ApiFactory factory)
{
    [Fact]
    public async Task Expired_and_transferred_channel_history_stays_with_the_owner_snapshot_and_legacy_rows_stay_hidden()
    {
        var fixture = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        int channelId, nodeId, oldZoneId, newZoneId, typeId, farmAId, farmBId, ownerAId, ownerBId, alertId;
        var now = DateTimeOffset.UtcNow;
        var oldCollected = now.AddDays(-2);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var contract = await db.RentalContracts.SingleAsync(x => x.Id == fixture.ContractId);
            ownerAId = contract.OwnerId;
            farmAId = contract.FarmId;
            farmBId = fixture.OtherFarmId;
            var channel = await db.SensorChannels.Include(x => x.SensorNode).SingleAsync(x => x.SensorNodeId == fixture.ZoneANodeId);
            channelId = channel.Id;
            nodeId = channel.SensorNodeId;
            typeId = channel.SensorTypeId;
            oldZoneId = fixture.ZoneAId;
            ownerBId = await CreateOwnerAsync(db, factory.Services, "historical-owner-b-" + Guid.NewGuid().ToString("N") + "@example.com");
            db.UserFarms.Add(new UserFarm { FarmId = farmBId, UserId = ownerBId, CreatedAt = now });
            var newZone = new Zone { FarmId = farmBId, Name = "Transferred " + Guid.NewGuid().ToString("N"), CreatedAt = now };
            db.Zones.Add(newZone);
            await db.SaveChangesAsync();
            newZoneId = newZone.Id;
            channel.SensorNode.ZoneId = newZoneId;
            channel.SensorNode.Zone = newZone;

            db.SensorReadings.AddRange(
                new SensorReading
                {
                    SensorChannelId = channelId, Purpose = SensorReadingPurpose.Operational, SourceRecordKey = "historical-owner-a-" + Guid.NewGuid().ToString("N"),
                    Value = 31, MeasuredAt = oldCollected, CollectedAt = oldCollected, ReceivedAt = oldCollected,
                    HistoricalFarmId = farmAId, HistoricalZoneId = oldZoneId, HistoricalOwnerId = ownerAId,
                    HistoricalSensorNodeId = nodeId, HistoricalSensorSerial = "S001", HistoricalChannelCode = "A",
                    HistoricalContractId = fixture.ContractId, HistoricalSetupId = fixture.ZoneASetupId,
                    HistoricalSerialId = fixture.ZoneASerialId, HistoricalEntitlementSource = "Mf01",
                    HistoricalEntitlementStartsAt = now.AddMonths(-1), HistoricalEntitlementEndsAt = now.AddDays(-1)
                },
                new SensorReading
                {
                    SensorChannelId = channelId, Purpose = SensorReadingPurpose.Operational, SourceRecordKey = "historical-owner-b-" + Guid.NewGuid().ToString("N"),
                    Value = 27, MeasuredAt = now, CollectedAt = now, ReceivedAt = now,
                    HistoricalFarmId = farmBId, HistoricalZoneId = newZoneId, HistoricalOwnerId = ownerBId,
                    HistoricalSensorNodeId = nodeId, HistoricalSensorSerial = "S001", HistoricalChannelCode = "A",
                    HistoricalEntitlementSource = "Mf01", HistoricalEntitlementStartsAt = now.AddHours(-1), HistoricalEntitlementEndsAt = now.AddDays(30)
                },
                new SensorReading
                {
                    SensorChannelId = channelId, Purpose = SensorReadingPurpose.Operational, SourceRecordKey = "legacy-unproven-" + Guid.NewGuid().ToString("N"),
                    Value = 99, MeasuredAt = now.AddHours(-1), CollectedAt = now.AddHours(-1), ReceivedAt = now.AddHours(-1)
                });
            var sensorAlert = new Alert
            {
                AlertType = AlertType.SENSOR_THRESHOLD, Severity = AlertSeverity.WARNING, Status = AlertStatus.OPEN,
                SensorNodeId = nodeId, SensorChannelId = channelId, Message = "Historical threshold test",
                TriggeredValue = 31, OpenedAt = oldCollected, HistoricalFarmId = farmAId,
                HistoricalZoneId = oldZoneId, HistoricalOwnerId = ownerAId
            };
            db.Alerts.Add(sensorAlert);
            await db.SaveChangesAsync();
            alertId = sensorAlert.Id;
        }

        using var ownerA = await LoginAsync("owner@example.com");
        using var ownerBExact = await LoginByIdAsync(ownerBId);

        var aHistory = await GetJsonAsync(ownerA, $"/api/sensor-channels/{channelId}/history");
        Assert.Equal(1, aHistory.GetProperty("pagination").GetProperty("totalItems").GetInt32());
        Assert.Equal(31m, aHistory.GetProperty("data")[0].GetProperty("value").GetDecimal());
        var bHistory = await GetJsonAsync(ownerBExact, $"/api/sensor-channels/{channelId}/history");
        Assert.Equal(1, bHistory.GetProperty("pagination").GetProperty("totalItems").GetInt32());
        Assert.Equal(27m, bHistory.GetProperty("data")[0].GetProperty("value").GetDecimal());
        Assert.DoesNotContain(aHistory.GetProperty("data").EnumerateArray(), x => x.GetProperty("value").GetDecimal() == 99m);
        Assert.DoesNotContain(bHistory.GetProperty("data").EnumerateArray(), x => x.GetProperty("value").GetDecimal() == 99m);

        var aLatest = await GetJsonAsync(ownerA, $"/api/sensor-nodes/{nodeId}/latest");
        var bLatest = await GetJsonAsync(ownerBExact, $"/api/sensor-nodes/{nodeId}/latest");
        Assert.Equal(31m, Assert.Single(aLatest.GetProperty("data").EnumerateArray()).GetProperty("reading").GetProperty("value").GetDecimal());
        Assert.Equal(27m, Assert.Single(bLatest.GetProperty("data").EnumerateArray()).GetProperty("reading").GetProperty("value").GetDecimal());

        var aReadings = await GetJsonAsync(ownerA, $"/api/sensor-readings?farmId={farmAId}");
        var bReadings = await GetJsonAsync(ownerBExact, $"/api/sensor-readings?farmId={farmBId}");
        Assert.Equal(1, aReadings.GetProperty("pagination").GetProperty("totalItems").GetInt32());
        Assert.Equal(1, bReadings.GetProperty("pagination").GetProperty("totalItems").GetInt32());
        var aReport = await GetJsonAsync(ownerA, $"/api/reports/sensor-data?farmId={farmAId}");
        var bReport = await GetJsonAsync(ownerBExact, $"/api/reports/sensor-data?farmId={farmBId}");
        Assert.Equal(1, aReport.GetProperty("pagination").GetProperty("totalItems").GetInt32());
        Assert.Equal(1, bReport.GetProperty("pagination").GetProperty("totalItems").GetInt32());
        var aCompare = await GetJsonAsync(ownerA, $"/api/zones/compare?zoneIds={oldZoneId},{newZoneId}&sensorTypeId={typeId}");
        Assert.Equal(1, aCompare.GetProperty("data")[0].GetProperty("readingCount").GetInt64());
        Assert.Equal(0, aCompare.GetProperty("data")[1].GetProperty("readingCount").GetInt64());
        var bCompare = await GetJsonAsync(ownerBExact, $"/api/zones/compare?zoneIds={newZoneId}&sensorTypeId={typeId}");
        Assert.Equal(1, Assert.Single(bCompare.GetProperty("data").EnumerateArray()).GetProperty("readingCount").GetInt64());

        var aAlerts = await GetJsonAsync(ownerA, "/api/alerts");
        var bAlerts = await GetJsonAsync(ownerBExact, "/api/alerts");
        Assert.Contains(aAlerts.GetProperty("data").EnumerateArray(), x => x.GetProperty("id").GetInt32() == alertId);
        Assert.DoesNotContain(bAlerts.GetProperty("data").EnumerateArray(), x => x.GetProperty("id").GetInt32() == alertId);
        Assert.Equal(HttpStatusCode.OK, (await ownerA.GetAsync($"/api/alerts/{alertId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ownerBExact.GetAsync($"/api/alerts/{alertId}")).StatusCode);
        Assert.Equal(1, (await GetJsonAsync(ownerA, $"/api/reports/alerts?farmId={farmAId}")).GetProperty("pagination").GetProperty("totalItems").GetInt32());
        Assert.Equal(0, (await GetJsonAsync(ownerBExact, $"/api/reports/alerts?farmId={farmBId}")).GetProperty("pagination").GetProperty("totalItems").GetInt32());

        using var admin = await LoginAsync("admin@example.com");
        var adminRows = await GetJsonAsync(admin, $"/api/sensor-readings?farmId={farmBId}");
        Assert.Contains(adminRows.GetProperty("data").EnumerateArray(), x => x.GetProperty("value").GetDecimal() == 99m);
    }

    private static async Task<int> CreateOwnerAsync(AppDbContext db, IServiceProvider services, string email)
    {
        var passwords = services.GetRequiredService<IPasswordService>();
        var user = new User { Email = email, FullName = "Historical Owner B", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        user.PasswordHash = passwords.Hash(user, "Test-password-123!");
        user.UserRoles.Add(new UserRole { RoleId = 3 });
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    private async Task<HttpClient> LoginAsync(string email)
    {
        var client = factory.CreateApiClient();
        using var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" });
        response.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        return client;
    }

    private async Task<HttpClient> LoginByIdAsync(int id)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var email = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Where(x => x.Id == id).Select(x => x.Email).SingleAsync();
        return await LoginAsync(email);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
