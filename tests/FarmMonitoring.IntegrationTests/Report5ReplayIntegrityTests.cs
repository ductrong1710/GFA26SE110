using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Report 5")]
public sealed class Report5ReplayIntegrityTests(ApiFactory factory)
{
    [Fact]
    public async Task TC_168_changed_batch_key_payload_is_rejected_without_mutation()
    {
        int farmId, missionId, gatewayId, nodeId, channelId, zoneId, typeId;
        string nodeCode;
        var gatewayCode = "r5-replay-" + Guid.NewGuid().ToString("N");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var farm = new Farm { Name = "Sync farm", CreatedAt = DateTimeOffset.UtcNow };
            var node = new SensorNode { DeviceCode = Guid.NewGuid().ToString("N"), Name = "Sync sensor", Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow,
                Zone = new Zone { Name = "Sync zone", Farm = farm, CreatedAt = DateTimeOffset.UtcNow } };
            var channel = new SensorChannel { SensorNode = node, ChannelCode = "temperature", CreatedAt = DateTimeOffset.UtcNow,
                SensorType = new SensorType { Code = Guid.NewGuid().ToString("N"), Name = "Temperature", Unit = "C" } };
            var gateway = new Gateway { Code = gatewayCode, Name = "Sync gateway", GatewayType = GatewayTypes.Uav, Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow };
            var mission = new Mission { Name = "Sync mission", Farm = farm, Gateway = gateway, CreatedAt = DateTimeOffset.UtcNow,
                CreatedByUserId = await db.Users.Where(x => x.Email == "owner@example.com").Select(x => x.Id).SingleAsync(), Status = MissionStatus.RUNNING,
                Targets = [new MissionTarget { SensorNode = node, SequenceNo = 1 }] };
            db.SensorChannels.Add(channel); db.Missions.Add(mission);
            await db.SaveChangesAsync();
            await factory.AssignFarmAsync(farm.Id, "owner@example.com");
            farmId = farm.Id;
            missionId = mission.Id; gatewayId = gateway.Id; nodeId = node.Id; channelId = channel.Id; nodeCode = node.DeviceCode;
            zoneId = node.ZoneId; typeId = channel.SensorTypeId;
        }
        await factory.SeedRentalAsync(farmId, null, gatewayId);
        await using (var rentalScope = factory.Services.CreateAsyncScope())
        {
            var db = rentalScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var contract = await db.RentalContracts.SingleAsync(x => x.FarmId == farmId);
            contract.StartAt = DateTimeOffset.UtcNow.AddMinutes(-3);
            await db.SaveChangesAsync();
        }
        var sensorGatewayId = await factory.SeedSensorGatewayRegistrationAsync(farmId, nodeId, gatewayId);
        await factory.SeedDeviceCredentialAsync(gatewayId);
        using var device = factory.CreateApiClient();
        device.DefaultRequestHeaders.Add("X-Gateway-Code", gatewayCode);
        device.DefaultRequestHeaders.Add("X-Api-Key", factory.DeviceKey);
        var measuredAt = DateTimeOffset.UtcNow.AddMinutes(-2);
        object Record(string key, string code, object value) => new { sensorNodeCode = code, channelCode = "temperature", sourceRecordKey = key, value, measuredAt, collectedAt = measuredAt.AddSeconds(1) };
        var batch = new { batchKey = "partial-1", missionId, records = new[] { Record("r1", nodeCode, 31.5m), Record("r2", "unknown", 22m), Record("r3", nodeCode, "bad-value") },
            collectionResults = new[] { new { sensorNodeId = nodeId, status = "TIMEOUT", attemptNo = 1, recordsReceived = 0 } } };
        var path = $"/api/device/gateways/{gatewayId}/sync";
        var response = await device.PostAsJsonAsync(path, batch);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var first = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.True(1 == first.GetProperty("accepted").GetInt32(), first.ToString());
        Assert.Equal(2, first.GetProperty("rejected").GetInt32());
        var retry = await device.PostAsJsonAsync(path, batch);
        retry.EnsureSuccessStatusCode();
        Assert.Equal(first.ToString(), (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").ToString());
        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var before = await verifyDb.SensorReadings.AsNoTracking().Where(x => x.SensorChannelId == channelId).CountAsync();
        Assert.Equal(1, before);
        var conflicting = await device.PostAsJsonAsync(path, new { batchKey = "partial-1", missionId, records = new[] { Record("r1", nodeCode, 99m) } });
        Assert.Equal(HttpStatusCode.Conflict, conflicting.StatusCode);
        var stored = await verifyDb.SensorReadings.AsNoTracking().Where(x => x.SensorChannelId == channelId).ToArrayAsync();
        Assert.Single(stored);
        Assert.Equal(31.5m, stored[0].Value);
        var replay = await device.PostAsJsonAsync(path, batch);
        replay.EnsureSuccessStatusCode();
        Assert.Equal(first.ToString(), (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").ToString());
    }
}
