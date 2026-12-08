using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Features.Sync;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class OfflineSyncTests(ApiFactory factory)
{
    [Fact]
    public async Task Report5_TC_306_Grant_proves_record_time_and_accepts_a_valid_pre_expiry_upload_after_rental_expiry()
    {
        var now = DateTimeOffset.UtcNow;
        int farmId, missionId, gatewayId, sensorNodeId, sensorChannelId, originalZoneId, ownerId;
        string gatewayCode, nodeCode;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var farm = new Farm { Name = "Offline farm", CreatedAt = now };
            var node = new SensorNode { DeviceCode = Guid.NewGuid().ToString("N"), Name = "Offline sensor", Status = "ONLINE", CreatedAt = now,
                Zone = new Zone { Name = "Offline zone", Farm = farm, CreatedAt = now } };
            var channel = new SensorChannel { SensorNode = node, ChannelCode = "temperature", CreatedAt = now,
                SensorType = new SensorType { Code = Guid.NewGuid().ToString("N"), Name = "Temperature", Unit = "C" } };
            var uav = new Uav { Code = Guid.NewGuid().ToString("N"), Name = "Offline UAV", CreatedAt = now };
            var gateway = new Gateway { Code = "offline-gateway-" + Guid.NewGuid().ToString("N"), Name = "Offline Gateway",
                GatewayType = GatewayTypes.Uav, Status = "ONLINE", Uav = uav, CreatedAt = now };
            ownerId = await db.Users.Where(x => x.Email == "owner@example.com").Select(x => x.Id).SingleAsync();
            var mission = new Mission { Name = "Offline mission", Farm = farm, Uav = uav, Gateway = gateway,
                CreatedByUserId = ownerId, Status = MissionStatus.SCHEDULED, CreatedAt = now,
                ScheduledStartAt = now.AddSeconds(-30), ScheduledEndAt = now.AddMinutes(30),
                LaunchReadyAt = now, LaunchApprovedAt = now, LaunchSession = Guid.NewGuid().ToString("N"), PlanRevision = 1,
                Targets = [new MissionTarget { SensorNode = node, SequenceNo = 1 }] };
            db.SensorChannels.Add(channel);
            db.Missions.Add(mission);
            await db.SaveChangesAsync();
            await factory.AssignFarmAsync(farm.Id, "owner@example.com");
            farmId = farm.Id; missionId = mission.Id; gatewayId = gateway.Id;
            sensorNodeId = node.Id; gatewayCode = gateway.Code; nodeCode = node.DeviceCode;
            sensorChannelId = channel.Id; originalZoneId = node.ZoneId;
        }

        await factory.SeedRentalAsync(farmId, null, gatewayId);
        await factory.SeedSensorGatewayRegistrationAsync(farmId, sensorNodeId, gatewayId);
        await factory.SeedDeviceCredentialAsync(gatewayId);
        using var device = factory.CreateApiClient();
        device.DefaultRequestHeaders.Add("X-Gateway-Code", gatewayCode);
        device.DefaultRequestHeaders.Add("X-Api-Key", factory.DeviceKey);

        var bootSessionId = Guid.NewGuid();
        var anchorResponse = await device.PostAsJsonAsync($"/api/device/gateways/{gatewayId}/time-anchor", new { bootSessionId });
        Assert.Equal(HttpStatusCode.OK, anchorResponse.StatusCode);
        var anchor = (await anchorResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var grantResponse = await device.PostAsJsonAsync($"/api/device/gateways/{gatewayId}/offline-grants",
            new { missionId, timeAnchorToken = anchor.GetProperty("anchorToken").GetString() });
        Assert.Equal(HttpStatusCode.Created, grantResponse.StatusCode);
        var grant = (await grantResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Single(grant.GetProperty("channels").EnumerateArray());
        Assert.Equal(gatewayId, grant.GetProperty("gatewayId").GetInt32());
        Assert.Equal(missionId, grant.GetProperty("missionId").GetInt32());
        var grantId = grant.GetProperty("grantId").GetGuid();
        var timeAnchorId = grant.GetProperty("timeAnchorId").GetGuid();
        var grantToken = grant.GetProperty("grantToken").GetString()!;
        var proofKey = grant.GetProperty("proofKey").GetString()!;

        // A grant is a frozen channel-scope snapshot. Adding a channel later must not
        // silently widen the old grant; the same boot session/anchor cannot replace it.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var sensorTypeId = await db.SensorChannels.Where(x => x.SensorNodeId == sensorNodeId && x.ChannelCode == "temperature")
                .Select(x => x.SensorTypeId).SingleAsync();
            db.SensorChannels.Add(new SensorChannel { SensorNodeId = sensorNodeId, SensorTypeId = sensorTypeId,
                ChannelCode = "humidity-added-after-grant", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var recoveredFrozenGrant = await device.GetFromJsonAsync<JsonElement>($"/api/device/gateways/{gatewayId}/offline-grants/{grantId}");
        var frozenChannels = recoveredFrozenGrant!.GetProperty("data").GetProperty("channels").EnumerateArray().ToArray();
        var frozenChannel = Assert.Single(frozenChannels);
        Assert.Equal("temperature", frozenChannel.GetProperty("channelCode").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await device.PostAsJsonAsync($"/api/device/gateways/{gatewayId}/offline-grants",
            new { missionId, timeAnchorToken = anchor.GetProperty("anchorToken").GetString() })).StatusCode);

        // The record is captured after the grant anchor, but sent only after the rental end.
        await Task.Delay(1200);
        var current = DateTimeOffset.UtcNow;
        var anchorUtc = grant.GetProperty("anchorUtc").GetDateTimeOffset();
        var elapsedMs = (long)(current - anchorUtc).TotalMilliseconds - 800;
        var collectedAt = new DateTimeOffset(anchorUtc.AddMilliseconds(elapsedMs).UtcTicks - anchorUtc.AddMilliseconds(elapsedMs).UtcTicks % 10, TimeSpan.Zero);
        var measuredAt = collectedAt.AddSeconds(-2);
        const string sourceRecordKey = "offline-record-1";
        const decimal value = 30.25m;
        const int observedRttMs = 500;
        var proofInput = new OfflineProofInput(grantId, gatewayId, missionId, bootSessionId, elapsedMs,
            observedRttMs, nodeCode, "temperature", sourceRecordKey, value, measuredAt);
        var crypto = factory.Services.GetRequiredService<IOfflineSyncCryptography>();
        var proof = crypto.SignProof(proofKey, proofInput);
        var record = new { sensorNodeCode = nodeCode, channelCode = "temperature", sourceRecordKey,
            value, measuredAt, collectedAt, offlineEvidence = new { bootSessionId, timeAnchorId, grantToken, elapsedMilliseconds = elapsedMs,
                observedRoundTripMilliseconds = observedRttMs, proof } };
        var batch = new { batchKey = "offline-valid-1", missionId, records = new[] { record } };

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var contract = await db.RentalContracts.SingleAsync(x => x.FarmId == farmId);
            contract.EndAt = collectedAt.AddMilliseconds(600);
            contract.Status = RentalStatus.EXPIRED;
            await db.SaveChangesAsync();

            // Simulate a registration revocation after collection but before delayed upload.
            var registrationRepository = scope.ServiceProvider.GetRequiredService<IGatewaySensorRegistrationRepository>();
            var registration = await registrationRepository.FindActiveAsync(gatewayId,
                grant.GetProperty("channels")[0].GetProperty("sensorGatewayId").GetInt32(), CancellationToken.None);
            var actor = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
            await registrationRepository.RevokeAsync(registration!, actor, collectedAt.AddMilliseconds(400), CancellationToken.None);
            await registrationRepository.SaveAsync(CancellationToken.None);

            // Transfer the physical SensorNode after collection but before delayed upload.
            // The signed grant must keep the original owner/Farm/Zone provenance.
            var newFarm = new Farm { Name = "Offline transfer destination " + Guid.NewGuid().ToString("N"), CreatedAt = DateTimeOffset.UtcNow };
            var newZone = new Zone { Farm = newFarm, Name = "Transferred Zone", CreatedAt = DateTimeOffset.UtcNow };
            db.Zones.Add(newZone);
            await db.SaveChangesAsync();
            var movedNode = await db.SensorNodes.SingleAsync(x => x.Id == sensorNodeId);
            movedNode.Zone = newZone;
            movedNode.ZoneId = newZone.Id;
            await db.SaveChangesAsync();
        }
        var syncPath = $"/api/device/gateways/{gatewayId}/sync";
        var response = await device.PostAsJsonAsync(syncPath, batch);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(1, data.GetProperty("accepted").GetInt32());
        Assert.Equal("ACCEPTED", data.GetProperty("records")[0].GetProperty("status").GetString());

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var saved = await db.SensorReadings.SingleAsync(x => x.SourceRecordKey == sourceRecordKey);
            Assert.Equal(SensorReadingPurpose.Operational, saved.Purpose);
            Assert.Equal(collectedAt, saved.CollectedAt);
            Assert.True(saved.ReceivedAt > collectedAt.AddMilliseconds(600));
            Assert.Equal(grantId, saved.OfflineGrantId);
            Assert.Equal(farmId, saved.HistoricalFarmId);
            Assert.Equal(originalZoneId, saved.HistoricalZoneId);
            Assert.Equal(ownerId, saved.HistoricalOwnerId);
            Assert.Equal(sensorNodeId, saved.HistoricalSensorNodeId);
            Assert.Equal(elapsedMs, saved.CollectionElapsedMilliseconds);
            Assert.Equal("OFFLINE_GRANT_HMAC", saved.TimeVerificationStatus);
            Assert.NotNull(saved.TimeProofHash);
            Assert.Equal(MissionStatus.RUNNING, (await db.Missions.SingleAsync(x => x.Id == missionId)).Status);
        }

        using (var owner = factory.CreateApiClient())
        {
            var login = await owner.PostAsJsonAsync("/api/auth/login", new { email = "owner@example.com", password = "Test-password-123!" });
            login.EnsureSuccessStatusCode();
            owner.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",
                (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
            var history = await owner.GetFromJsonAsync<JsonElement>($"/api/sensor-channels/{sensorChannelId}/history");
            Assert.Equal(1, history!.GetProperty("pagination").GetProperty("totalItems").GetInt32());
            Assert.Equal(value, history.GetProperty("data")[0].GetProperty("value").GetDecimal());
        }

        var retry = await device.PostAsJsonAsync(syncPath, batch);
        retry.EnsureSuccessStatusCode();
        // Completed batch replay returns the exact stored response by API contract.
        var replay = (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(data.ToString(), replay.ToString());
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.SensorReadings.CountAsync(x => x.SourceRecordKey == sourceRecordKey));
        }

        var recordRetry = await device.PostAsJsonAsync(syncPath,
            new { batchKey = "offline-valid-retry-2", missionId, records = new[] { record } });
        recordRetry.EnsureSuccessStatusCode();
        Assert.Equal("DUPLICATE", (await recordRetry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data")
            .GetProperty("records")[0].GetProperty("status").GetString());

        // NFR-06: a delayed mixed batch must expose all three per-record outcomes and
        // replay without creating another accepted sample.
        const string mixedKey = "r5-offline-mixed-valid";
        var mixedProof = crypto.SignProof(proofKey, proofInput with { SourceRecordKey = mixedKey });
        var newValid = record with
        {
            sourceRecordKey = mixedKey,
            offlineEvidence = record.offlineEvidence with { proof = mixedProof }
        };
        var invalid = record with { sourceRecordKey = "r5-offline-mixed-invalid" };
        var mixed = new { batchKey = "r5-offline-mixed", missionId, records = new[] { newValid, record, invalid } };
        var mixedResponse = await device.PostAsJsonAsync(syncPath, mixed);
        mixedResponse.EnsureSuccessStatusCode();
        var mixedResult = (await mixedResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(1, mixedResult.GetProperty("accepted").GetInt32());
        Assert.Equal(1, mixedResult.GetProperty("duplicates").GetInt32());
        Assert.Equal(1, mixedResult.GetProperty("rejected").GetInt32());
        Assert.Equal(new[] { "ACCEPTED", "DUPLICATE", "REJECTED" },
            mixedResult.GetProperty("records").EnumerateArray().Select(x => x.GetProperty("status").GetString()).ToArray());
        var mixedReplay = await device.PostAsJsonAsync(syncPath, mixed);
        mixedReplay.EnsureSuccessStatusCode();
        Assert.Equal(mixedResult.ToString(), (await mixedReplay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").ToString());
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.SensorReadings.CountAsync(x => x.SourceRecordKey == mixedKey));
            Assert.False(await db.SensorReadings.AnyAsync(x => x.SourceRecordKey == "r5-offline-mixed-invalid"));
        }

        // A record from after the recorded registration revocation is denied, even though its
        // signed grant token and proof key came from the earlier valid grant.
        const string revokedRecordKey = "offline-after-registration-revoke";
        var revokedElapsed = elapsedMs + 500;
        var revokedCollectedAt = collectedAt.AddMilliseconds(500);
        var revokedMeasuredAt = revokedCollectedAt.AddSeconds(-2);
        var revokedProofInput = new OfflineProofInput(grantId, gatewayId, missionId, bootSessionId,
            revokedElapsed, observedRttMs, nodeCode, "temperature", revokedRecordKey, value, revokedMeasuredAt);
        var revokedProof = crypto.SignProof(proofKey, revokedProofInput);
        var revokedRecord = new { sensorNodeCode = nodeCode, channelCode = "temperature", sourceRecordKey = revokedRecordKey,
            value, measuredAt = revokedMeasuredAt, collectedAt = revokedCollectedAt,
            offlineEvidence = new { bootSessionId, timeAnchorId, grantToken, elapsedMilliseconds = revokedElapsed,
                observedRoundTripMilliseconds = observedRttMs, proof = revokedProof } };
        var afterRevocation = await device.PostAsJsonAsync(syncPath,
            new { batchKey = "offline-after-registration-revoke", missionId, records = new[] { revokedRecord } });
        var afterRevocationData = (await afterRevocation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(1, afterRevocationData.GetProperty("rejected").GetInt32());
        Assert.Equal("REGISTRATION_REVOKED_BEFORE_COLLECTION",
            afterRevocationData.GetProperty("records")[0].GetProperty("error").GetString());

        var tamperedRecord = new { sensorNodeCode = nodeCode, channelCode = "temperature", sourceRecordKey = "offline-record-tampered",
            value = 31m, measuredAt, collectedAt, offlineEvidence = new { bootSessionId, timeAnchorId, grantToken, elapsedMilliseconds = elapsedMs,
                observedRoundTripMilliseconds = observedRttMs, proof } };
        var tampered = await device.PostAsJsonAsync(syncPath, new { batchKey = "offline-tampered-1", missionId, records = new[] { tamperedRecord } });
        var tamperedData = (await tampered.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(1, tamperedData.GetProperty("rejected").GetInt32());
        Assert.Equal("REJECTED", tamperedData.GetProperty("records")[0].GetProperty("status").GetString());

        var wrongSessionRecord = new { sensorNodeCode = nodeCode, channelCode = "temperature", sourceRecordKey = "offline-record-wrong-session",
            value, measuredAt, collectedAt, offlineEvidence = new { bootSessionId = Guid.NewGuid(), timeAnchorId, grantToken,
                elapsedMilliseconds = elapsedMs, observedRoundTripMilliseconds = observedRttMs, proof } };
        var wrongSession = await device.PostAsJsonAsync(syncPath,
            new { batchKey = "offline-wrong-session", missionId, records = new[] { wrongSessionRecord } });
        Assert.Equal("BOOT_SESSION_OR_ANCHOR_MISMATCH", (await wrongSession.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("data").GetProperty("records")[0].GetProperty("error").GetString());

        var recovered = await device.GetFromJsonAsync<JsonElement>($"/api/device/gateways/{gatewayId}/offline-grants/{grantId}");
        Assert.Equal(grantToken, recovered.GetProperty("data").GetProperty("grantToken").GetString());
        Assert.Single(recovered.GetProperty("data").GetProperty("scopeRevocations").EnumerateArray());
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Missions.SingleAsync(x => x.Id == missionId)).PlanRevision++;
            await db.SaveChangesAsync();
        }
        var changedPlan = await device.GetFromJsonAsync<JsonElement>($"/api/device/gateways/{gatewayId}/offline-grants/{grantId}");
        Assert.False(changedPlan.GetProperty("data").GetProperty("collectionAllowed").GetBoolean());
        Assert.Equal(grantToken, changedPlan.GetProperty("data").GetProperty("grantToken").GetString());
    }

}
