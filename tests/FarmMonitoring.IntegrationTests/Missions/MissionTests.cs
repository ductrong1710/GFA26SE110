using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public class MissionTests(ApiFactory factory)
{
    private async Task<HttpClient> Login(string email = "owner@example.com")
    {
        var client = factory.CreateApiClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken").GetString());
        return client;
    }

    private async Task<(int farm, int sensor, int uav, int gateway)> Setup()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var farm = new Farm { Name = "Mission farm", CreatedAt = DateTimeOffset.UtcNow };
        var node = new SensorNode { DeviceCode = Guid.NewGuid().ToString("N"), Name = "Mission sensor", Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow,
            Zone = new Zone { Name = "Mission zone", Farm = farm, CreatedAt = DateTimeOffset.UtcNow } };
        var uav = new Uav { Code = Guid.NewGuid().ToString("N"), Name = "Mission UAV", Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow };
        var gateway = new Gateway { Code = Guid.NewGuid().ToString("N"), Name = "Mission gateway", GatewayType = GatewayTypes.Uav, Uav = uav, Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow };
        db.SensorNodes.Add(node); db.Gateways.Add(gateway);
        await db.SaveChangesAsync();
        await factory.AssignFarmAsync(farm.Id, "owner@example.com");
        await factory.SeedRentalAsync(farm.Id, uav.Id, gateway.Id);
        await factory.SeedSensorGatewayRegistrationAsync(farm.Id, node.Id, gateway.Id);
        return (farm.Id, node.Id, uav.Id, gateway.Id);
    }

    private static object Plan((int farm, int sensor, int uav, int gateway) data) => new
    {
        name = "Morning collection", farmId = data.farm, uavId = data.uav, gatewayId = data.gateway,
        sensorNodeIds = new[] { data.sensor }, targetAssignments = new[] { new { sensorNodeId = data.sensor, waypointSequenceNo = 1, sequenceNo = 1 } },
        waypoints = new[] { new { sequenceNo = 1, latitude = 10.1m, longitude = 106.2m, altitudeM = 10m } }
    };
    [Fact]
    public async Task Unmounted_receiver_cannot_download_or_schedule_a_flight()
    {
        var setup = await Setup();
        using var owner = await Login();
        var id = (await Data(await owner.PostAsJsonAsync("/api/missions", Plan(setup)))).GetProperty("id").GetInt32();
        var start = DateTimeOffset.UtcNow.AddHours(1);
        var schedule = new { scheduledStartAt = start, scheduledEndAt = start.AddHours(1) };
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var receiver = db.Gateways.Where(x => x.Id == setup.gateway);
        await receiver.ExecuteUpdateAsync(u => u.SetProperty(g => g.UavId, (int?)null));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await owner.PostAsJsonAsync($"/api/missions/{id}/schedule", schedule)).StatusCode);
        await receiver.ExecuteUpdateAsync(u => u.SetProperty(g => g.UavId, setup.uav));
        (await owner.PostAsJsonAsync($"/api/missions/{id}/schedule", schedule)).EnsureSuccessStatusCode();
        await receiver.ExecuteUpdateAsync(u => u.SetProperty(g => g.UavId, (int?)null));
        var repository = scope.ServiceProvider.GetRequiredService<FarmMonitoring.Application.Interfaces.IMissionRepository>();
        await Assert.ThrowsAsync<FarmMonitoring.Application.Common.BusinessRuleException>(() =>
            repository.GetNextScheduledForGatewayAsync(setup.gateway, default));
    }

    [Fact]
    public async Task Farm_membership_does_not_allow_a_second_owner_to_use_the_renters_equipment()
    {
        var setup = await Setup();
        using var admin = await Login("admin@example.com");
        var email = $"co-owner-{Guid.NewGuid():N}@example.com";
        (await factory.CreateFixtureUserAsync(admin, new { email, fullName = "Second owner", password = "Test-password-123!", roles = new[] { "FarmOwner" } })).EnsureSuccessStatusCode();
        await factory.AssignFarmAsync(setup.farm, email);
        using var secondOwner = await Login(email);
        (await secondOwner.GetAsync($"/api/farms/{setup.farm}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await secondOwner.PostAsJsonAsync("/api/missions", Plan(setup))).StatusCode);
        using var renter = await Login();
        var mission = await Data(await renter.PostAsJsonAsync("/api/missions", Plan(setup)));
        var id = mission.GetProperty("id").GetInt32();
        var ownList = await Data(await secondOwner.GetAsync($"/api/missions?farmId={setup.farm}"));
        Assert.Empty(ownList.EnumerateArray());
        foreach (var route in new[] { $"/api/missions/{id}", $"/api/missions/{id}/results",
            $"/api/missions/{id}/launch", $"/api/missions/{id}/telemetry", $"/api/missions/{id}/collection-attempts", $"/api/sensor-readings?missionId={id}" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await secondOwner.GetAsync(route)).StatusCode);
            (await renter.GetAsync(route)).EnsureSuccessStatusCode();
            (await admin.GetAsync(route)).EnsureSuccessStatusCode();
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await secondOwner.PutAsJsonAsync($"/api/missions/{id}", Plan(setup))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await secondOwner.PostAsJsonAsync($"/api/missions/{id}/notes", new { note = "Another owner's note" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await secondOwner.PostAsJsonAsync($"/api/missions/{id}/cancel", new { note = "Another owner's cancellation" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await secondOwner.PostAsJsonAsync($"/api/missions/{id}/launch/approve", new { planRevision = 1, session = new string('a', 32), confirmAircraftReady = true, confirmAreaClear = true })).StatusCode);
        (await renter.PutAsJsonAsync($"/api/missions/{id}", Plan(setup))).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Zone_scoped_missions_reject_another_farm_or_targets_outside_the_selected_zone()
    {
        var setup = await Setup();
        var other = await Setup();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var zoneId = await db.SensorNodes.Where(n => n.Id == setup.sensor).Select(n => n.ZoneId).SingleAsync();
        var otherFarmZone = await db.SensorNodes.Where(n => n.Id == other.sensor).Select(n => n.ZoneId).SingleAsync();
        var sibling = new Zone { FarmId = setup.farm, Name = "Neighbouring field", CreatedAt = DateTimeOffset.UtcNow };
        db.Zones.Add(sibling);
        await db.SaveChangesAsync();
        using var owner = await Login();
        var plan = JsonSerializer.SerializeToNode(Plan(setup))!.AsObject();
        foreach (var invalid in new[] { otherFarmZone, sibling.Id })
        {
            plan["zoneId"] = invalid;
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await owner.PostAsJsonAsync("/api/missions", plan)).StatusCode);
        }
        plan["zoneId"] = zoneId;
        var mission = await Data(await owner.PostAsJsonAsync("/api/missions", plan));
        var id = mission.GetProperty("id").GetInt32();
        var detail = await Data(await owner.GetAsync($"/api/missions/{id}"));
        Assert.Equal(zoneId, detail.GetProperty("zone").GetProperty("id").GetInt32());
        Assert.Equal("Mission zone", detail.GetProperty("zone").GetProperty("name").GetString());
        var summaries = await Data(await owner.GetAsync($"/api/missions?farmId={setup.farm}"));
        var summary = Assert.Single(summaries.EnumerateArray());
        Assert.Equal(zoneId, summary.GetProperty("zoneId").GetInt32());
        Assert.Equal(detail.GetProperty("createdByUserId").GetInt32(), summary.GetProperty("createdByUserId").GetInt32());
    }

    [Fact]
    public async Task Mission_purpose_survives_plan_reload_separately_from_operator_notes()
    {
        var setup = await Setup();
        using var owner = await Login();
        var plan = JsonSerializer.SerializeToNode(Plan(setup))!.AsObject();
        plan["purpose"] = "Check irrigation coverage";
        plan["operatorNotes"] = "Inspect the dock before departure";
        var created = await Data(await owner.PostAsJsonAsync("/api/missions", plan));
        var id = created.GetProperty("id").GetInt32();
        var detail = await Data(await owner.GetAsync($"/api/missions/{id}"));
        Assert.Equal("Check irrigation coverage", detail.GetProperty("purpose").GetString());
        Assert.Equal("Inspect the dock before departure", detail.GetProperty("operatorNotes").GetString());
    }

    [Fact]
    public async Task Operational_notes_append_without_changing_plan_status_or_results()
    {
        var setup = await Setup();
        using var owner = await Login();
        var before = await Data(await owner.PostAsJsonAsync("/api/missions", Plan(setup)));
        var id = before.GetProperty("id").GetInt32();
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=";
        foreach (var note in new[] { "Inspect irrigation sensor", "Bring replacement battery" })
            (await owner.PostAsJsonAsync($"/api/missions/{id}/notes", new { note, images = new[] { new { contentType = "image/png", dataBase64 = png } } })).EnsureSuccessStatusCode();
        var after = await Data(await owner.GetAsync($"/api/missions/{id}"));
        Assert.Equal(before.GetProperty("status").GetString(), after.GetProperty("status").GetString());
        Assert.Equal(before.GetProperty("operatorNotes").ToString(), after.GetProperty("operatorNotes").ToString());
        Assert.Equal(before.GetProperty("planRevision").GetInt32(), after.GetProperty("planRevision").GetInt32());
        Assert.Equal(before.GetProperty("targets").ToString(), after.GetProperty("targets").ToString());
        var logs = await Data(await owner.GetAsync($"/api/missions/{id}/logs"));
        var notes = logs.EnumerateArray().Where(x => x.GetProperty("logType").GetString() == "OPERATIONAL_NOTE").ToArray();
        Assert.Equal(2, notes.Length);
        Assert.All(notes, x => Assert.True(x.GetProperty("userId").GetInt32() > 0));
        Assert.All(notes, x => Assert.Equal(1, x.GetProperty("imageCount").GetInt32()));
        var imagesPath = $"/api/missions/{id}/notes/{notes[0].GetProperty("id").GetInt32()}/images";
        var images = await Data(await owner.GetAsync(imagesPath));
        Assert.Equal(png, Assert.Single(images.EnumerateArray()).GetProperty("dataBase64").GetString());
        var other = await Data(await owner.PostAsJsonAsync("/api/missions", Plan(setup)));
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"/api/missions/{other.GetProperty("id").GetInt32()}/notes/{notes[0].GetProperty("id").GetInt32()}/images")).StatusCode);
        using var anonymous = factory.CreateApiClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(imagesPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"/api/missions/{id}/notes/2147483647/images")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync($"/api/missions/{id}/notes", new { note = "Invalid evidence", images = new[] { new { contentType = "image/png", dataBase64 = "invalid" } } })).StatusCode);
        var unchangedLogs = await Data(await owner.GetAsync($"/api/missions/{id}/logs"));
        Assert.Equal(2, unchangedLogs.EnumerateArray().Count(x => x.GetProperty("logType").GetString() == "OPERATIONAL_NOTE"));
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync($"/api/missions/{id}/notes", new { note = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync($"/api/missions/{id}/notes", new { note = new string('x', 2001) })).StatusCode);
        (await owner.PostAsJsonAsync($"/api/missions/{id}/cancel", new { note = "Cancelled before launch" })).EnsureSuccessStatusCode();
        (await owner.PostAsJsonAsync($"/api/missions/{id}/notes", new { note = "Post-mission inspection recorded" })).EnsureSuccessStatusCode();
        Assert.Equal("CANCELLED", (await Data(await owner.GetAsync($"/api/missions/{id}"))).GetProperty("status").GetString());
        using var admin = await Login("admin@example.com");
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(imagesPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync($"/api/missions/{id}/notes", new { note = "Unauthorized" })).StatusCode);
        var ownerId = (await Data(await owner.GetAsync("/api/auth/me"))).GetProperty("id").GetInt32();
        (await admin.DeleteAsync($"/api/farms/{setup.farm}/members/{ownerId}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync($"/api/missions/{id}/notes", new { note = "No longer assigned" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(imagesPath)).StatusCode);
    }

    [Theory]
    [InlineData(RentalStatus.DRAFT)]
    [InlineData(RentalStatus.EXPIRED)]
    [InlineData(RentalStatus.ENDED)]
    public async Task Mission_rejects_equipment_without_an_active_rental(RentalStatus status)
    {
        var setup = await Setup();
        using var owner = await Login();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.RentalContracts.Where(x => x.FarmId == setup.farm).ExecuteUpdateAsync(x => x.SetProperty(r => r.Status, status));
        }
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await owner.PostAsJsonAsync("/api/missions", Plan(setup))).StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Returned_equipment_blocks_new_missions_and_scheduled_launch(bool returnUav)
    {
        var setup = await Setup();
        using var owner = await Login();
        var id = (await Data(await owner.PostAsJsonAsync("/api/missions", Plan(setup)))).GetProperty("id").GetInt32();
        var start = DateTimeOffset.UtcNow.AddHours(1);
        (await owner.PostAsJsonAsync($"/api/missions/{id}/schedule", new { scheduledStartAt = start, scheduledEndAt = start.AddHours(1) })).EnsureSuccessStatusCode();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var assignment = await db.RentalDeviceAssignments.SingleAsync(x => x.Contract.FarmId == setup.farm &&
            (returnUav ? x.UavId == setup.uav : x.GatewayId == setup.gateway));
        assignment.ReturnedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await owner.PostAsJsonAsync("/api/missions", Plan(setup))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await owner.PostAsJsonAsync($"/api/missions/{id}/start", new { })).StatusCode);
        Assert.Equal("SCHEDULED", (await Data(await owner.GetAsync($"/api/missions/{id}"))).GetProperty("status").GetString());
        Assert.Equal(1, await db.Missions.CountAsync(x => x.FarmId == setup.farm));
    }
    [Fact]
    public async Task Expired_rental_blocks_start_but_allows_cancellation_and_running_completion()
    {
        var setup = await Setup();
        using var owner = await Login();
        var id = (await Data(await owner.PostAsJsonAsync("/api/missions", Plan(setup)))).GetProperty("id").GetInt32();
        var start = DateTimeOffset.UtcNow.AddHours(1);
        (await owner.PostAsJsonAsync($"/api/missions/{id}/schedule", new { scheduledStartAt = start, scheduledEndAt = start.AddHours(1) })).EnsureSuccessStatusCode();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.RentalContracts.Where(x => x.FarmId == setup.farm).ExecuteUpdateAsync(x => x.SetProperty(r => r.EndAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await owner.PostAsJsonAsync($"/api/missions/{id}/start", new { })).StatusCode);
        (await owner.PostAsJsonAsync($"/api/missions/{id}/cancel", new { reason = "Rental expired before launch" })).EnsureSuccessStatusCode();
        await db.Missions.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(m => m.Status, MissionStatus.RUNNING));
        var rental = await db.RentalContracts.SingleAsync(x => x.FarmId == setup.farm);
        using var admin = await Login("admin@example.com");
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync($"/api/rental-contracts/{rental.Id}/end", new { expectedRevision = rental.Revision, note = "Cannot retrieve airborne equipment", devicesReturned = true })).StatusCode);
        await db.MissionTargets.Where(x => x.MissionId == id).ExecuteUpdateAsync(x => x.SetProperty(t => t.Status, MissionTargetStatus.COLLECTED));
        (await owner.PostAsJsonAsync($"/api/missions/{id}/complete", new { })).EnsureSuccessStatusCode();
    }
    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }

    [Fact]
    public async Task Manual_completion_keeps_unreported_targets_pending_and_records_the_owner_statement()
    {
        var setup = await Setup();
        using var owner = await Login();
        var created = await Data(await owner.PostAsJsonAsync("/api/missions", new {
            name = "Manual field result", farmId = setup.farm, uavId = setup.uav, gatewayId = setup.gateway,
            sensorNodeIds = new[] { setup.sensor },
            targetAssignments = new[] { new { sensorNodeId = setup.sensor, waypointSequenceNo = 1, sequenceNo = 1 } },
            waypoints = new[] { new { sequenceNo = 1, localX = 0, localY = 0 } }
        }));
        var path = $"/api/missions/{created.GetProperty("id").GetInt32()}";
        var start = DateTimeOffset.UtcNow.AddHours(1);
        (await owner.PostAsJsonAsync($"{path}/schedule", new { scheduledStartAt = start, scheduledEndAt = start.AddHours(1) })).EnsureSuccessStatusCode();
        (await owner.PostAsJsonAsync($"{path}/start", new { })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync($"{path}/complete", new { manualCompletion = true })).StatusCode);
        var result = await Data(await owner.PostAsJsonAsync($"{path}/complete", new {
            manualCompletion = true, note = "Observed landing; collection data unavailable."
        }));
        Assert.Equal("COMPLETED", result.GetProperty("status").GetString());
        var outcomes = await Data(await owner.GetAsync($"{path}/results"));
        Assert.Equal(1, outcomes.GetProperty("pendingTargets").GetInt32());
        Assert.Equal(0, outcomes.GetProperty("successfulTargets").GetInt32());
        var logs = await Data(await owner.GetAsync($"{path}/logs"));
        Assert.Contains(logs.EnumerateArray(), x => x.GetProperty("logType").GetString() == "MANUAL_COMPLETION" &&
            x.GetProperty("message").GetString() == "Observed landing; collection data unavailable." &&
            x.GetProperty("userId").ValueKind == JsonValueKind.Number);
    }

    [Fact]
    public async Task Completion_requires_all_outcomes_and_reports_collected_failed_and_skipped_targets()
    {
        var setup = await Setup();
        using var op = await Login();
        var sensorIds = new List<int> { setup.sensor };
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var sensor = await db.SensorNodes.FindAsync(setup.sensor);
            for (var i = 0; i < 2; i++)
            {
                var node = new SensorNode { ZoneId = sensor!.ZoneId, DeviceCode = Guid.NewGuid().ToString("N"), Name = "Additional target", Status = "ONLINE", CreatedAt = DateTimeOffset.UtcNow };
                db.SensorNodes.Add(node);
                await db.SaveChangesAsync();
                sensorIds.Add(node.Id);
                await factory.SeedSensorGatewayRegistrationAsync(setup.farm, node.Id, setup.gateway);
            }
        }
        var created = await Data(await op.PostAsJsonAsync("/api/missions", new
        {
            name = "Mixed outcomes", farmId = setup.farm, uavId = setup.uav, gatewayId = setup.gateway, sensorNodeIds = sensorIds,
            targetAssignments = sensorIds.Select((sensorNodeId, index) => new { sensorNodeId, waypointSequenceNo = 1, sequenceNo = index + 1 }),
            waypoints = new[] { new { sequenceNo = 1, localX = 0, localY = 0 } }
        }));
        var id = created.GetProperty("id").GetInt32();
        var start = DateTimeOffset.UtcNow.AddHours(1);
        (await op.PostAsJsonAsync($"/api/missions/{id}/schedule", new { scheduledStartAt = start, scheduledEndAt = start.AddHours(1) })).EnsureSuccessStatusCode();
        (await op.PostAsJsonAsync($"/api/missions/{id}/start", new { })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await op.PostAsJsonAsync($"/api/missions/{id}/complete", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await op.PatchAsJsonAsync($"/api/missions/{id}/status", new { status = "COMPLETED" })).StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var targets = await db.MissionTargets.Where(x => x.MissionId == id).OrderBy(x => x.SequenceNo).ToArrayAsync();
            targets[0].Status = MissionTargetStatus.COLLECTED;
            targets[1].Status = MissionTargetStatus.FAILED;
            targets[2].Status = MissionTargetStatus.SKIPPED;
            await db.SaveChangesAsync();
        }
        var completed = await Data(await op.PostAsJsonAsync($"/api/missions/{id}/complete", new { operatorNotes = "All targets processed" }));
        Assert.Equal("COMPLETED", completed.GetProperty("status").GetString());
        var result = await Data(await op.GetAsync($"/api/missions/{id}/results"));
        Assert.Equal(3, result.GetProperty("totalTargets").GetInt32());
        foreach (var count in new[] { "successfulTargets", "failedTargets", "skippedTargets" }) Assert.Equal(1, result.GetProperty(count).GetInt32());
        Assert.Equal(0, result.GetProperty("pendingTargets").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await op.PatchAsJsonAsync($"/api/missions/{id}/status", new { status = "RUNNING" })).StatusCode);
    }

    [Fact]
    public async Task Updating_a_draft_replaces_plan_and_invalid_updates_roll_back()
    {
        var setup = await Setup();
        using var op = await Login();
        var id = (await Data(await op.PostAsJsonAsync("/api/missions", Plan(setup)))).GetProperty("id").GetInt32();
        var updated = await Data(await op.PutAsJsonAsync($"/api/missions/{id}", Plan(setup)));
        Assert.Single(updated.GetProperty("targets").EnumerateArray());
        Assert.Single(updated.GetProperty("waypoints").EnumerateArray());
        var other = await Setup();
        foreach (var invalid in new[] { setup with { farm = int.MaxValue }, setup with { uav = int.MaxValue }, setup with { gateway = int.MaxValue } })
            Assert.Equal(HttpStatusCode.NotFound, (await op.PutAsJsonAsync($"/api/missions/{id}", Plan(invalid))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await op.PutAsJsonAsync($"/api/missions/{id}", Plan(setup with { sensor = other.sensor }))).StatusCode);
        var persisted = await Data(await op.GetAsync($"/api/missions/{id}"));
        Assert.Equal(setup.sensor, persisted.GetProperty("targets")[0].GetProperty("sensorNodeId").GetInt32());
        var start = DateTimeOffset.UtcNow.AddHours(1);
        (await op.PostAsJsonAsync($"/api/missions/{id}/schedule", new { scheduledStartAt = start, scheduledEndAt = start.AddHours(1) })).EnsureSuccessStatusCode();
        var pending = await Data(await op.PatchAsJsonAsync($"/api/missions/{id}/status", new { status = "PENDING", note = "Replan" }));
        Assert.Equal(JsonValueKind.Null, pending.GetProperty("scheduledEndAt").ValueKind);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await op.PatchAsJsonAsync($"/api/missions/{id}/status", new { status = "SCHEDULED" })).StatusCode);
    }

    [Fact]
    public async Task Mission_plan_schedule_start_and_failure_preserve_logs_and_terminal_state()
    {
        var setup = await Setup();
        using var op = await Login();
        var created = await op.PostAsJsonAsync("/api/missions", Plan(setup));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var mission = await Data(created);
        var id = mission.GetProperty("id").GetInt32();
        Assert.Equal("PENDING", mission.GetProperty("status").GetString());
        Assert.Single(mission.GetProperty("targets").EnumerateArray());
        Assert.Equal(HttpStatusCode.Conflict, (await op.PostAsJsonAsync($"/api/missions/{id}/start", new { })).StatusCode);
        var start = DateTimeOffset.UtcNow.AddHours(1);
        var schedule = await Data(await op.PostAsJsonAsync($"/api/missions/{id}/schedule", new { scheduledStartAt = start, scheduledEndAt = start.AddHours(1) }));
        Assert.Equal("SCHEDULED", schedule.GetProperty("status").GetString());
        Assert.Equal("RUNNING", (await Data(await op.PatchAsJsonAsync($"/api/missions/{id}/status", new { status = "RUNNING", note = "Flight observed locally" }))).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await op.PutAsJsonAsync($"/api/missions/{id}", Plan(setup))).StatusCode);
        var failed = await Data(await op.PostAsJsonAsync($"/api/missions/{id}/fail", new { failureReason = "Gateway communication lost", operatorNotes = "Landed manually" }));
        Assert.Equal("FAILED", failed.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, failed.GetProperty("completedAt").ValueKind);
        var failureAlerts = (await op.GetFromJsonAsync<JsonElement>($"/api/alerts?missionId={id}&alertType=MISSION_ERROR")).GetProperty("data");
        Assert.Single(failureAlerts.EnumerateArray());
        Assert.Equal("CRITICAL", failureAlerts[0].GetProperty("severity").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await op.PostAsJsonAsync($"/api/missions/{id}/cancel", new { note = "Too late" })).StatusCode);
        var logs = await op.GetFromJsonAsync<JsonElement>($"/api/missions/{id}/logs?pageSize=100");
        Assert.Equal(4, logs.GetProperty("data").GetArrayLength());
        var started = Assert.Single(logs.GetProperty("data").EnumerateArray(), x => x.GetProperty("logType").GetString() == "STARTED");
        Assert.Equal("Flight observed locally", started.GetProperty("message").GetString());
        Assert.True(started.GetProperty("userId").GetInt32() > 0);
        Assert.Single((await op.GetFromJsonAsync<JsonElement>($"/api/missions/{id}/waypoints")).GetProperty("data").EnumerateArray());
        Assert.Equal(1, (await Data(await op.GetAsync($"/api/missions/{id}/results"))).GetProperty("totalTargets").GetInt32());
        var list = await op.GetFromJsonAsync<JsonElement>($"/api/missions?farmId={setup.farm}&status=FAILED");
        Assert.Single(list.GetProperty("data").EnumerateArray());
    }

    [Fact]
    public async Task Concurrent_overlapping_schedules_reserve_equipment_once()
    {
        var setup = await Setup();
        using var op = await Login();
        var ids = new List<int>();
        for (var i = 0; i < 2; i++) ids.Add((await Data(await op.PostAsJsonAsync("/api/missions", Plan(setup)))).GetProperty("id").GetInt32());
        var start = DateTimeOffset.UtcNow.AddHours(2);
        var outcomes = await Task.WhenAll(ids.Select(id => op.PostAsJsonAsync($"/api/missions/{id}/schedule", new { scheduledStartAt = start, scheduledEndAt = start.AddHours(1) })));
        Assert.Single(outcomes, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(outcomes, x => x.StatusCode == HttpStatusCode.Conflict);
        var successful = await Data(outcomes.Single(x => x.StatusCode == HttpStatusCode.OK));
        var conflict = await outcomes.Single(x => x.StatusCode == HttpStatusCode.Conflict).Content.ReadFromJsonAsync<JsonElement>();
        var message = conflict.GetProperty("message").GetString()!;
        Assert.Contains($"Nhiệm vụ #{successful.GetProperty("id").GetInt32()}", message);
        Assert.Contains("Morning collection", message);
        Assert.Contains($"UAV #{setup.uav}", message);
        Assert.Contains($"Bộ thu #{setup.gateway}", message);
        Assert.Contains("SCHEDULED", message);
        Assert.Contains("UTC:", message);
        (await op.PostAsJsonAsync($"/api/missions/{successful.GetProperty("id").GetInt32()}/cancel", new { note = "Release reservation" })).EnsureSuccessStatusCode();
        var other = ids.Single(x => x != successful.GetProperty("id").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await op.PostAsJsonAsync($"/api/missions/{other}/schedule", new { scheduledStartAt = start, scheduledEndAt = start.AddHours(1) })).StatusCode);
    }

    [Fact]
    public async Task Rental_equipment_cannot_be_used_on_another_authorized_farm()
    {
        var first = await Setup();
        var second = await Setup();
        using var owner = await Login();
        var response = await owner.PostAsJsonAsync("/api/missions", Plan(second with { uav = first.uav, gateway = first.gateway }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var message = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString()!;
        Assert.DoesNotContain($"Farm #{first.farm}", message);
    }

    [Fact]
    public async Task Video_service_blocks_overlapping_missions_and_flight_tests_but_releases_when_completed()
    {
        var setup = await Setup();
        using var owner = await Login();
        var mission = await Data(await owner.PostAsJsonAsync("/api/missions", Plan(setup)));
        var id = mission.GetProperty("id").GetInt32();
        var start = DateTimeOffset.UtcNow.AddHours(2);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var service = new UavServiceRequest
        {
            FarmId = setup.farm, ZoneId = await db.SensorNodes.Where(x => x.Id == setup.sensor).Select(x => x.ZoneId).SingleAsync(),
            RequestedById = mission.GetProperty("createdByUserId").GetInt32(), Type = "VIDEO", Status = "SCHEDULED",
            FlightStatus = "SCHEDULED", UavId = setup.uav, GatewayId = setup.gateway, StartAt = start, EndAt = start.AddHours(1)
        };
        db.Set<UavServiceRequest>().Add(service);
        await db.SaveChangesAsync();
        var schedule = new { scheduledStartAt = start, scheduledEndAt = start.AddHours(1) };
        var blocked = await owner.PostAsJsonAsync($"/api/missions/{id}/schedule", schedule);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        var flights = scope.ServiceProvider.GetRequiredService<FarmMonitoring.Application.Interfaces.IFlightTestRepository>();
        Assert.True(await flights.HasConflictAsync(setup.gateway, setup.uav, 0, DateTimeOffset.UtcNow, default));
        service.FlightStatus = "COMPLETED";
        await db.SaveChangesAsync();
        Assert.False(await flights.HasConflictAsync(setup.gateway, setup.uav, 0, DateTimeOffset.UtcNow, default));
        (await owner.PostAsJsonAsync($"/api/missions/{id}/schedule", schedule)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Linked_service_does_not_conflict_with_its_mission_but_blocks_owner_plan_changes()
    {
        var setup = await Setup();
        using var owner = await Login();
        var mission = await Data(await owner.PostAsJsonAsync("/api/missions", Plan(setup)));
        var id = mission.GetProperty("id").GetInt32();
        var start = DateTimeOffset.UtcNow.AddHours(2);
        (await owner.PostAsJsonAsync($"/api/missions/{id}/schedule", new { scheduledStartAt = start, scheduledEndAt = start.AddHours(1) })).EnsureSuccessStatusCode();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Set<UavServiceRequest>().Add(new UavServiceRequest
        {
            FarmId = setup.farm, ZoneId = await db.SensorNodes.Where(x => x.Id == setup.sensor).Select(x => x.ZoneId).SingleAsync(),
            RequestedById = mission.GetProperty("createdByUserId").GetInt32(), Type = "SENSOR", Status = "SCHEDULED",
            FlightStatus = "SCHEDULED", MissionId = id, UavId = setup.uav, GatewayId = setup.gateway, StartAt = start, EndAt = start.AddHours(1)
        });
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PutAsJsonAsync($"/api/missions/{id}", Plan(setup))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync($"/api/missions/{id}/schedule", new { scheduledStartAt = start.AddHours(2), scheduledEndAt = start.AddHours(3) })).StatusCode);
        (await owner.PostAsJsonAsync($"/api/missions/{id}/start", new { note = "Observed start" })).EnsureSuccessStatusCode();
    }
    [Fact]
    public async Task Planning_requires_correct_farm_and_ready_equipment_and_authorized_user()
    {
        var setup = await Setup();
        var other = await Setup();
        using var op = await Login();
        var invalid = setup with { sensor = other.sensor };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await op.PostAsJsonAsync("/api/missions", Plan(invalid))).StatusCode);
        var draft = await Data(await op.PostAsJsonAsync("/api/missions", new { name = "Draft", farmId = setup.farm, sensorNodeIds = new[] { setup.sensor }, waypoints = Array.Empty<object>() }));
        var start = DateTimeOffset.UtcNow.AddHours(1);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await op.PostAsJsonAsync($"/api/missions/{draft.GetProperty("id").GetInt32()}/schedule", new { scheduledStartAt = start, scheduledEndAt = start.AddHours(1) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await op.PostAsJsonAsync("/api/missions", new { name = "Duplicate", farmId = setup.farm, sensorNodeIds = new[] { setup.sensor, setup.sensor }, waypoints = Array.Empty<object>() })).StatusCode);
        using var admin = await Login("admin@example.com");
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/missions")).StatusCode);
        using var engineer = await Login("engineer@example.com");
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsJsonAsync("/api/missions", Plan(setup))).StatusCode);
    }
}
