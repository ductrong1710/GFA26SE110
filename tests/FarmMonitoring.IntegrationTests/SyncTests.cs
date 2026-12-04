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

[Collection("PostgreSQL Auth")]
public class SyncTests(ApiFactory factory)
{
    [Fact]
    public async Task Sync_retries_partial_results_and_collection_attempts_preserve_data()
    {
        int farmId, missionId, gatewayId, nodeId, channelId, zoneId, typeId;
        string nodeCode;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var farm = new Farm { Name = "Sync farm", CreatedAt = DateTimeOffset.UtcNow };
            var node = new SensorNode { DeviceCode = Guid.NewGuid().ToString("N"), Name = "Sync sensor", Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow,
                Zone = new Zone { Name = "Sync zone", Farm = farm, CreatedAt = DateTimeOffset.UtcNow } };
            var channel = new SensorChannel { SensorNode = node, ChannelCode = "temperature", CreatedAt = DateTimeOffset.UtcNow,
                SensorType = new SensorType { Code = Guid.NewGuid().ToString("N"), Name = "Temperature", Unit = "C" } };
            var gateway = new Gateway { Code = "sync-gateway", Name = "Sync gateway", GatewayType = GatewayTypes.Uav, Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow };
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
        device.DefaultRequestHeaders.Add("X-Gateway-Code", "sync-gateway");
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
        Assert.Equal(HttpStatusCode.Conflict, (await device.PostAsJsonAsync(path, new { batchKey = "partial-1", missionId, records = new[] { Record("r1", nodeCode, 99m) } })).StatusCode);
        var next = new { batchKey = "success-2", missionId, records = new[] { Record("r1", nodeCode, 31.5m), Record("r4", nodeCode, 30m) },
            collectionResults = new[] { new { sensorNodeId = nodeId, status = "SUCCESS", attemptNo = 2, recordsReceived = 1 } } };
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => device.PostAsJsonAsync(path, next)));
        foreach (var outcome in outcomes)
        {
            outcome.EnsureSuccessStatusCode();
            var data = (await outcome.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
            Assert.Equal(1, data.GetProperty("accepted").GetInt32());
            Assert.Equal(1, data.GetProperty("duplicates").GetInt32());
        }
        await using (var provenanceScope = factory.Services.CreateAsyncScope())
        {
            var db = provenanceScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var reading = await db.SensorReadings.SingleAsync(x => x.SourceRecordKey == "r4");
            var expectedOwnerId = await db.RentalContracts.Where(x => x.FarmId == farmId).Select(x => x.OwnerId).SingleAsync();
            Assert.Equal(farmId, reading.HistoricalFarmId);
            Assert.Equal(zoneId, reading.HistoricalZoneId);
            Assert.Equal(expectedOwnerId, reading.HistoricalOwnerId);
            Assert.Equal(nodeId, reading.HistoricalSensorNodeId);
            Assert.Equal("temperature", reading.HistoricalChannelCode);
            Assert.NotNull(reading.HistoricalEntitlementStartsAt);
            Assert.NotNull(reading.HistoricalEntitlementEndsAt);
        }
        using var human = factory.CreateApiClient();
        var login = await human.PostAsJsonAsync("/api/auth/login", new { email = "owner@example.com", password = "Test-password-123!" });
        human.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        var history = await human.GetFromJsonAsync<JsonElement>($"/api/sensor-channels/{channelId}/history");
        Assert.Equal(2, history.GetProperty("pagination").GetProperty("totalItems").GetInt32());
        var latest = (await human.GetFromJsonAsync<JsonElement>($"/api/sensor-nodes/{nodeId}/latest")).GetProperty("data");
        Assert.Equal(30m, latest[0].GetProperty("reading").GetProperty("value").GetDecimal());
        var comparison = (await human.GetFromJsonAsync<JsonElement>($"/api/zones/compare?zoneIds={zoneId}&sensorTypeId={typeId}")).GetProperty("data")[0];
        Assert.Equal(2, comparison.GetProperty("readingCount").GetInt64());
        Assert.Equal(30.75m, comparison.GetProperty("average").GetDecimal());
        var attempts = await human.GetFromJsonAsync<JsonElement>($"/api/missions/{missionId}/collection-attempts");
        Assert.Equal(2, attempts.GetProperty("pagination").GetProperty("totalItems").GetInt32());
        var result = (await human.GetFromJsonAsync<JsonElement>($"/api/missions/{missionId}/results")).GetProperty("data");
        Assert.Equal(1, result.GetProperty("successfulTargets").GetInt32());
        var transfer = result.GetProperty("dataTransfer");
        Assert.Equal(1, transfer.GetProperty("collectedRecords").GetInt64());
        Assert.Equal(2, transfer.GetProperty("syncedRecords").GetInt64());
        Assert.True(transfer.GetProperty("lastSyncedAt").GetDateTimeOffset() >= measuredAt);
        var detail = (await human.GetFromJsonAsync<JsonElement>($"/api/missions/{missionId}")).GetProperty("data");
        Assert.Equal(transfer.ToString(), detail.GetProperty("dataTransfer").ToString());
        (await human.PostAsJsonAsync($"/api/missions/{missionId}/complete", new { })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await human.PostAsJsonAsync(path, batch)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await device.PostAsJsonAsync($"/api/device/gateways/{gatewayId + 100}/sync", batch)).StatusCode);
        var edgeCases = await device.PostAsJsonAsync(path, new { batchKey = "edge-cases", missionId, records = new object?[]
        {
            null, new { sensorNodeCode = nodeCode, channelCode = "temperature", sourceRecordKey = "missing-value", measuredAt, collectedAt = measuredAt },
            Record("r5", nodeCode, 20m), Record("r5", nodeCode, 20m), Record("r1", nodeCode, 999m)
        } });
        edgeCases.EnsureSuccessStatusCode();
        var edge = (await edgeCases.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(1, edge.GetProperty("accepted").GetInt32());
        Assert.Equal(1, edge.GetProperty("duplicates").GetInt32());
        Assert.Equal(3, edge.GetProperty("rejected").GetInt32());

        int secondGateway;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var gateway = new Gateway { Code = "sync-gateway-2", Name = "Second sync gateway", GatewayType = GatewayTypes.Uav, Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow };
            db.Gateways.Add(gateway);
            await db.SaveChangesAsync();
            secondGateway = gateway.Id;
        }
        await factory.SeedDeviceCredentialAsync(secondGateway);
        using var secondDevice = factory.CreateApiClient();
        secondDevice.DefaultRequestHeaders.Add("X-Gateway-Code", "sync-gateway-2");
        secondDevice.DefaultRequestHeaders.Add("X-Api-Key", factory.DeviceKey);
        foreach (var (client, id) in new[] { (device, gatewayId), (secondDevice, secondGateway) })
            (await client.PostAsync($"/api/device/gateways/{id}/heartbeat", null)).EnsureSuccessStatusCode();

        // Device credential without a Farm rental is denied before per-record processing.
        var unresolved = new { sensorNodeCode = nodeCode, sourceRecordKey = nodeCode + "-7",
            payload = new { deviceCode = nodeCode, recordId = nodeCode + "-7", sequence = 7 } };
        var scopedBatch = new { batchKey = "assignment-retry", records = new[] { Record("permission-test", nodeCode, 20m) }, unresolvedRecords = new[] { unresolved } };
        var sensorPath = $"/api/device/gateways/{secondGateway}/sync";
        async Task<JsonElement> SendScopedBatch() =>
            (await (await secondDevice.PostAsJsonAsync(sensorPath, scopedBatch)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(HttpStatusCode.Forbidden, (await secondDevice.PostAsJsonAsync(sensorPath, scopedBatch)).StatusCode);
        await factory.SeedRentalAsync(farmId, null, secondGateway);
        var permitted = await SendScopedBatch();
        Assert.Equal(1, permitted.GetProperty("rejected").GetInt32());
        Assert.Equal("REJECTED", permitted.GetProperty("unresolvedRecords")[0].GetProperty("status").GetString());
        // A valid rental on farm A must never authorize farm B.
        string foreignCode = Guid.NewGuid().ToString("N");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var foreign = new SensorNode { DeviceCode = foreignCode, Name = "Other farm sensor", CreatedAt = measuredAt,
                Zone = new Zone { Name = "Other zone", CreatedAt = measuredAt, Farm = new Farm { Name = "Other farm", CreatedAt = measuredAt } } };
            db.SensorChannels.Add(new SensorChannel { SensorNode = foreign, SensorTypeId = typeId, ChannelCode = "temperature", CreatedAt = measuredAt });
            await db.SaveChangesAsync();
        }
        var foreignReading = await secondDevice.PostAsJsonAsync(sensorPath, new { batchKey = "cross-farm", records = new[] { Record("forbidden", foreignCode, 25m) },
            unresolvedRecords = new[] { new { sensorNodeCode = foreignCode, sourceRecordKey = foreignCode + "-1",
                payload = new { deviceCode = foreignCode, recordId = foreignCode + "-1", sequence = 1 } } } });
        var unavailable = (await foreignReading.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(1, unavailable.GetProperty("rejected").GetInt32());
        Assert.Equal("REJECTED", unavailable.GetProperty("unresolvedRecords")[0].GetProperty("status").GetString());
        var concurrent = new { batchKey = "cross-gateway", records = new[] { Record("cross-key", nodeCode, 25m) } };
        var crossResponses = await Task.WhenAll(device.PostAsJsonAsync(path, concurrent), secondDevice.PostAsJsonAsync($"/api/device/gateways/{secondGateway}/sync", concurrent));
        var accepted = 0; var duplicates = 0;
        foreach (var crossResponse in crossResponses)
        {
            crossResponse.EnsureSuccessStatusCode();
            var data = (await crossResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
            accepted += data.GetProperty("accepted").GetInt32(); duplicates += data.GetProperty("duplicates").GetInt32();
        }
        Assert.Equal(1, accepted); Assert.Equal(0, duplicates);

        int installationJobId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            installationJobId = await db.RentalContracts.Where(x => x.FarmId == farmId &&
                x.Devices.Any(d => d.GatewayId == gatewayId)).Select(x => x.InstallationJobId).SingleAsync();
            db.SensorReadings.Add(new SensorReading { SensorChannelId = channelId, GatewayId = gatewayId,
                MissionId = missionId, InstallationJobId = installationJobId, Purpose = SensorReadingPurpose.InstallationTest,
                SourceRecordKey = "test-only-key", Value = 30m, MeasuredAt = measuredAt, CollectedAt = measuredAt.AddSeconds(1),
                ReceivedAt = DateTimeOffset.UtcNow, QualityStatus = "VALID" });
            db.SensorReadings.Add(new SensorReading { SensorChannelId = channelId, GatewayId = gatewayId,
                SourceRecordKey = "legacy-unknown-purpose", Value = 88m, MeasuredAt = measuredAt, CollectedAt = measuredAt.AddSeconds(1),
                ReceivedAt = DateTimeOffset.UtcNow, QualityStatus = "VALID" });
            await db.SaveChangesAsync();
        }
        var replayOfTest = await device.PostAsJsonAsync(path, new { batchKey = "cannot-reclassify-test",
            missionId, records = new[] { Record("test-only-key", nodeCode, 30m) } });
        replayOfTest.EnsureSuccessStatusCode();
        Assert.Equal(1, (await replayOfTest.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("rejected").GetInt32());
        var isolatedHistory = await human.GetFromJsonAsync<JsonElement>($"/api/sensor-channels/{channelId}/history");
        Assert.Equal(4, isolatedHistory.GetProperty("pagination").GetProperty("totalItems").GetInt32());
        var isolatedLatest = (await human.GetFromJsonAsync<JsonElement>($"/api/sensor-nodes/{nodeId}/latest")).GetProperty("data");
        Assert.Equal(25m, isolatedLatest[0].GetProperty("reading").GetProperty("value").GetDecimal());
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(SensorReadingPurpose.InstallationTest,
                (await db.SensorReadings.SingleAsync(x => x.SourceRecordKey == "test-only-key")).Purpose);
            var legacy = await db.SensorReadings.AsNoTracking().SingleAsync(x => x.SourceRecordKey == "legacy-unknown-purpose");
            Assert.Null(legacy.Purpose);
            Assert.Equal(88m, legacy.Value);
            // PostgreSQL timestamptz stores microseconds; the fixture clock may have 100 ns ticks.
            Assert.InRange(Math.Abs((legacy.MeasuredAt - measuredAt).Ticks), 0, 9);
            Assert.InRange(Math.Abs((legacy.CollectedAt - measuredAt.AddSeconds(1)).Ticks), 0, 9);
        }
        var selfDeclaredTest = await device.PostAsJsonAsync(path, new { batchKey = "client-cannot-select-test-purpose",
            missionId, purpose = "InstallationTest", installationJobId,
            records = new[] { Record("client-declared-test", nodeCode, 24m) } });
        selfDeclaredTest.EnsureSuccessStatusCode();
        Assert.Equal(1, (await selfDeclaredTest.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("data").GetProperty("accepted").GetInt32());
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var saved = await db.SensorReadings.SingleAsync(x => x.SourceRecordKey == "client-declared-test");
            Assert.Equal(SensorReadingPurpose.Operational, saved.Purpose);
            Assert.Null(saved.InstallationJobId);
        }

        var malformedText = await device.PostAsJsonAsync(path, new { batchKey = "malformed-text", missionId, records = new object[]
        {
            Record("safe", nodeCode, 21m), Record("bad\0key", nodeCode, 20m), Record("bad-node", "bad\0node", 20m),
            new { sensorNodeCode = nodeCode, channelCode = "temperature", sourceRecordKey = "bad-quality", value = 20m, measuredAt, collectedAt = measuredAt, qualityStatus = "bad\0quality" }
        }, collectionResults = new[] { new { sensorNodeId = nodeId, attemptNo = 3, status = "FAILED", recordsReceived = 0, errorMessage = "bad\0message" } } });
        malformedText.EnsureSuccessStatusCode();
        var malformed = (await malformedText.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(1, malformed.GetProperty("accepted").GetInt32());
        Assert.Equal(3, malformed.GetProperty("rejected").GetInt32());
        Assert.Equal("REJECTED", malformed.GetProperty("collectionResults")[0].GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.OK, (await human.GetAsync($"/api/zones/compare?zoneIds={zoneId}&sensorTypeId={typeId}&to=0001-01-01T00:00:00Z")).StatusCode);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var registration = await db.GatewaySensorRegistrations.SingleAsync(x =>
                x.UavGatewayId == gatewayId && x.SensorGatewayId == sensorGatewayId && x.SensorNodeId == nodeId);
            registration.RevokedAt = DateTimeOffset.UtcNow;
            registration.RevokedByUserId = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
            await db.SaveChangesAsync();
        }
        var afterRevocation = await device.PostAsJsonAsync(path, new { batchKey = "after-registration-revoke", missionId,
            records = new[] { Record("revoked-registration", nodeCode, 26m) } });
        afterRevocation.EnsureSuccessStatusCode();
        Assert.Equal(1, (await afterRevocation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("rejected").GetInt32());
    }
}
