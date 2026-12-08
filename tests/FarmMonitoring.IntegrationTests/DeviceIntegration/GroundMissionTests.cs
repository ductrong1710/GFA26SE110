using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public sealed partial class DeviceMissionTests
{
    private sealed class GroundClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private object GroundPlan(DateTimeOffset start) => new
    {
        name = "Ground collection", farmId, gatewayId, uavId = (int?)null,
        executionMode = "GROUND_COLLECTION", sensorNodeIds = new[] { sensorId },
        waypoints = Array.Empty<object>(), scheduledStartAt = start, scheduledEndAt = start.AddMinutes(10)
    };

    [Theory]
    [InlineData("SUCCESS", "COMPLETED")]
    [InlineData("TIMEOUT", "FAILED")]
    [InlineData("FAILED", "FAILED")]
    [InlineData("SKIPPED", "FAILED")]
    [InlineData("SUCCESS_THEN_FAILED", "FAILED")]
    [InlineData("FAILED_THEN_SUCCESS", "COMPLETED")]
    public async Task Ground_mission_syncs_actual_outcomes_and_completes_idempotently(string scenario, string expected)
    {
        var outcome = scenario.StartsWith("SUCCESS") ? "SUCCESS" : scenario.StartsWith("FAILED") ? "FAILED" : scenario;
        var clock = new GroundClock();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock)));
        using var owner = host.CreateClient();
        owner.DefaultRequestHeaders.Authorization = human.DefaultRequestHeaders.Authorization;
        using var gateway = host.CreateClient();
        gateway.DefaultRequestHeaders.Add("X-Gateway-Code", "integration-gateway");
        gateway.DefaultRequestHeaders.Add("X-Api-Key", factory.DeviceKey);
        var start = clock.Now.AddMinutes(1);
        var created = await Data(await owner.PostAsJsonAsync("/api/missions", GroundPlan(start)));
        var id = created.GetProperty("id").GetInt32();
        var revision = created.GetProperty("planRevision").GetInt32();
        var body = new { planRevision = revision };
        Assert.Equal("GROUND_COLLECTION", created.GetProperty("executionMode").GetString());
        Assert.Equal(JsonValueKind.Null, created.GetProperty("uav").ValueKind);
        Assert.Empty(created.GetProperty("waypoints").EnumerateArray());
        var downloaded = await Data(await gateway.GetAsync(Root + "/next"));
        Assert.Equal(id, downloaded.GetProperty("id").GetInt32());
        Assert.Equal("GROUND_COLLECTION", downloaded.GetProperty("executionMode").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await gateway.PostAsJsonAsync($"{Root}/{id}/ground/start", body)).StatusCode);
        await Data(await gateway.PostAsJsonAsync($"{Root}/{id}/downloaded", body));
        Assert.Equal(HttpStatusCode.Conflict, (await gateway.PostAsJsonAsync($"{Root}/{id}/ground/start", body)).StatusCode);
        clock.Now = start;
        var running = await Data(await gateway.PostAsJsonAsync($"{Root}/{id}/ground/start", body));
        Assert.Equal("RUNNING", running.GetProperty("status").GetString());
        var retryStart = await Data(await gateway.PostAsJsonAsync($"{Root}/{id}/ground/start", body));
        Assert.Equal(running.GetProperty("startedAt").GetString(), retryStart.GetProperty("startedAt").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await gateway.PostAsJsonAsync($"{Root}/{id}/complete", body)).StatusCode);
        clock.Now = outcome == "SKIPPED" ? start.AddMinutes(11) : start.AddSeconds(2);
        object[] records = outcome == "SUCCESS" ? [new
        {
            sensorNodeCode = "SENSOR-001", channelCode = "temperature", sourceRecordKey = "SENSOR-001-1",
            value = 22, measuredAt = start.AddDays(-1), collectedAt = start.AddSeconds(1), qualityStatus = "VALID"
        }] : [];
        var sync = new
        {
            batchKey = "ground-one", missionId = id, planRevision = revision, records,
            collectionResults = new[] { new { sensorNodeId = sensorId, attemptNo = 1, status = outcome,
                recordsReceived = outcome == "SUCCESS" ? 1 : 0, startedAt = outcome == "SKIPPED" ? (DateTimeOffset?)null : start, finishedAt = clock.Now,
                errorCode = outcome == "SUCCESS" ? null : outcome == "SKIPPED" ? "GROUND_WINDOW_EXPIRED" : "SENSOR_UNAVAILABLE" } }
        };
        var firstSync = await Data(await gateway.PostAsJsonAsync($"/api/device/gateways/{gatewayId}/sync", sync));
        Assert.Equal(0, firstSync.GetProperty("rejected").GetInt32());
        Assert.Equal("ACCEPTED", firstSync.GetProperty("collectionResults")[0].GetProperty("status").GetString());
        Assert.Equal(firstSync.GetRawText(), (await Data(await gateway.PostAsJsonAsync($"/api/device/gateways/{gatewayId}/sync", sync))).GetRawText());
        if (scenario.Contains("_THEN_"))
        {
            var next = scenario.Split("_THEN_")[1];
            var nextSync = new
            {
                batchKey = "ground-two", missionId = id, planRevision = revision,
                records = next == "SUCCESS" ? new object[] { new { sensorNodeCode = "SENSOR-001", channelCode = "temperature",
                    sourceRecordKey = "SENSOR-001-2", value = 24, measuredAt = start, collectedAt = clock.Now, qualityStatus = "VALID" } } : [],
                collectionResults = new[] { new { sensorNodeId = sensorId, attemptNo = 2, status = next,
                    recordsReceived = next == "SUCCESS" ? 1 : 0, startedAt = clock.Now, finishedAt = clock.Now } }
            };
            var second = await Data(await gateway.PostAsJsonAsync($"/api/device/gateways/{gatewayId}/sync", nextSync));
            Assert.Equal("ACCEPTED", second.GetProperty("collectionResults")[0].GetProperty("status").GetString());
            var olderRetry = await Data(await gateway.PostAsJsonAsync($"/api/device/gateways/{gatewayId}/sync", sync));
            Assert.Equal(firstSync.GetRawText(), olderRetry.GetRawText());
        }
        var finished = await Data(await gateway.PostAsJsonAsync($"{Root}/{id}/complete", body));
        Assert.Equal(expected, finished.GetProperty("status").GetString());
        clock.Now = start.AddDays(1);
        Assert.Equal(finished.GetRawText(), (await Data(await gateway.PostAsJsonAsync($"{Root}/{id}/complete", body))).GetRawText());
        Assert.Equal(finished.GetRawText(), (await Data(await gateway.GetAsync($"{Root}/{id}"))).GetRawText());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(scenario.Contains("SUCCESS") ? 1 : 0, await db.SensorReadings.CountAsync(x => x.MissionId == id));
        var attempts = await db.CollectionAttempts.Where(x => x.MissionId == id).OrderBy(x => x.AttemptNo).ToListAsync();
        Assert.Equal(scenario.Contains("_THEN_") ? 2 : 1, attempts.Count);
        var attempt = attempts[0];
        if (outcome == "SKIPPED") Assert.Null(attempt.StartedAt);
        else Assert.NotNull(attempt.StartedAt);
        Assert.False(await db.TelemetryRecords.AnyAsync(x => x.MissionId == id));
        Assert.False(await db.MissionLogs.AnyAsync(x => x.MissionId == id && x.LogType == "LAUNCH_CONSUMED"));
        var detail = await Data(await owner.GetAsync($"/api/missions/{id}"));
        Assert.Equal("ACKNOWLEDGED", detail.GetProperty("dataTransfer").GetProperty("syncStatus").GetString());
    }

    [Fact]
    public async Task Ground_rejects_stale_revisions_flight_routes_manual_completion_and_fake_success()
    {
        var clock = new GroundClock();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock)));
        using var owner = host.CreateClient();
        owner.DefaultRequestHeaders.Authorization = human.DefaultRequestHeaders.Authorization;
        using var gateway = host.CreateClient();
        gateway.DefaultRequestHeaders.Add("X-Gateway-Code", "integration-gateway");
        gateway.DefaultRequestHeaders.Add("X-Api-Key", factory.DeviceKey);
        var start = clock.Now.AddMinutes(1);
        var created = await Data(await owner.PostAsJsonAsync("/api/missions", GroundPlan(start)));
        var id = created.GetProperty("id").GetInt32();
        var revision = created.GetProperty("planRevision").GetInt32();
        var body = new { planRevision = revision };
        await Data(await gateway.PostAsJsonAsync($"{Root}/{id}/downloaded", body));
        clock.Now = start;
        Assert.Equal(HttpStatusCode.Forbidden, (await gateway.PostAsJsonAsync($"/api/device/gateways/{otherGatewayId}/missions/{id}/ground/start", body)).StatusCode);
        using var anonymous = host.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync($"{Root}/{id}/ground/start", body)).StatusCode);
        foreach (var route in new[] { "ground/start", "downloaded", "cancel", "fail", "complete" })
            Assert.Equal(HttpStatusCode.Conflict, (await gateway.PostAsJsonAsync($"{Root}/{id}/{route}", new { planRevision = revision - 1, failureReason = "OFFLINE" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await gateway.PostAsJsonAsync($"{Root}/{id}/start", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync($"/api/missions/{id}/start", new { })).StatusCode);
        foreach (var route in new[] { "launch/ready", "launch/consume" })
            Assert.Equal(HttpStatusCode.Conflict, (await gateway.PostAsJsonAsync($"{Root}/{id}/{route}", new { planRevision = revision, session = new string('a', 32) })).StatusCode);
        await Data(await gateway.PostAsJsonAsync($"{Root}/{id}/ground/start", body));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await gateway.PostAsJsonAsync("/api/device/telemetry",
            new { missionId = id, gatewayId, recordedAt = clock.Now, flightStatus = "FLYING" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync($"/api/missions/{id}/complete", new { manualCompletion = true, note = "No fake completion" })).StatusCode);
        var syncPath = $"/api/device/gateways/{gatewayId}/sync";
        var rejected = await Data(await gateway.PostAsJsonAsync(syncPath, new
        {
            missionId = id, planRevision = revision, batchKey = "fake-success", records = Array.Empty<object>(),
            collectionResults = new[] { new { sensorNodeId = sensorId, attemptNo = 1, status = "SUCCESS", recordsReceived = 1, startedAt = start, finishedAt = start } }
        }));
        Assert.Equal("REJECTED", rejected.GetProperty("collectionResults")[0].GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await gateway.PostAsJsonAsync($"{Root}/{id}/complete", body)).StatusCode);
        await Data(await administrator.DeleteAsync($"/api/gateways/{gatewayId}/sensor-gateways/{sensorGatewayId}"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await gateway.PostAsJsonAsync($"{Root}/{id}/ground/start", body)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await gateway.PostAsJsonAsync(syncPath,
            new { missionId = id, planRevision = revision, batchKey = "revoked", records = Array.Empty<object>() })).StatusCode);
        clock.Now = start.AddMinutes(10);
        Assert.Equal(HttpStatusCode.Conflict, (await gateway.PostAsJsonAsync($"{Root}/{id}/ground/start", body)).StatusCode);
    }

    [Fact]
    public async Task Ground_partial_batch_preserves_readings_and_blocks_completion_after_retry()
    {
        var clock = new GroundClock();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock)));
        using var owner = host.CreateClient();
        owner.DefaultRequestHeaders.Authorization = human.DefaultRequestHeaders.Authorization;
        using var gateway = host.CreateClient();
        gateway.DefaultRequestHeaders.Add("X-Gateway-Code", "integration-gateway");
        gateway.DefaultRequestHeaders.Add("X-Api-Key", factory.DeviceKey);
        var start = clock.Now.AddMinutes(1);
        var plan = GroundPlan(start);
        var created = await Data(await owner.PostAsJsonAsync("/api/missions", plan));
        var id = created.GetProperty("id").GetInt32();
        var oldRevision = created.GetProperty("planRevision").GetInt32();
        await Data(await gateway.PostAsJsonAsync($"{Root}/{id}/downloaded", new { planRevision = oldRevision }));
        var revised = await Data(await owner.PutAsJsonAsync($"/api/missions/{id}", plan));
        var revision = revised.GetProperty("planRevision").GetInt32();
        var body = new { planRevision = revision };
        Assert.True(revision > oldRevision);
        clock.Now = start;
        Assert.Equal(HttpStatusCode.Conflict, (await gateway.PostAsJsonAsync($"{Root}/{id}/ground/start", body)).StatusCode);
        await Data(await gateway.PostAsJsonAsync($"{Root}/{id}/downloaded", body));
        await Data(await gateway.PostAsJsonAsync($"{Root}/{id}/ground/start", body));
        clock.Now = start.AddSeconds(2);
        var records = new[] { new { sensorNodeCode = "SENSOR-001", channelCode = "temperature", sourceRecordKey = "SENSOR-001-1",
            value = 22, measuredAt = start.AddDays(-1), collectedAt = start.AddSeconds(1), qualityStatus = "VALID" },
            new { sensorNodeCode = "SENSOR-001", channelCode = "not-installed", sourceRecordKey = "SENSOR-001-1",
            value = 23, measuredAt = start.AddDays(-1), collectedAt = start.AddSeconds(1), qualityStatus = "VALID" } };
        var sync = new { missionId = id, planRevision = revision, batchKey = "ground-partial", records,
            collectionResults = new[] { new { sensorNodeId = sensorId, attemptNo = 1, status = "SUCCESS", recordsReceived = 1,
                startedAt = start, finishedAt = clock.Now } } };
        var path = $"/api/device/gateways/{gatewayId}/sync";
        var first = await Data(await gateway.PostAsJsonAsync(path, sync));
        Assert.Equal(1, first.GetProperty("accepted").GetInt32());
        Assert.Equal(1, first.GetProperty("rejected").GetInt32());
        Assert.Equal("ACCEPTED", first.GetProperty("collectionResults")[0].GetProperty("status").GetString());
        var retry = await Data(await gateway.PostAsJsonAsync(path, sync));
        Assert.Equal(1, retry.GetProperty("rejected").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await gateway.PostAsJsonAsync($"{Root}/{id}/complete", body)).StatusCode);
        var detail = await Data(await owner.GetAsync($"/api/missions/{id}"));
        Assert.Equal("REJECTED", detail.GetProperty("dataTransfer").GetProperty("syncStatus").GetString());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var reading = Assert.Single(await db.SensorReadings.Where(x => x.MissionId == id).ToListAsync());
        Assert.Equal(22, reading.Value);
        Assert.Equal(start.AddDays(-1).ToUnixTimeMilliseconds(), reading.MeasuredAt.ToUnixTimeMilliseconds());
        Assert.Single(await db.CollectionAttempts.Where(x => x.MissionId == id).ToListAsync());
    }
}
