using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Missions;
using FarmMonitoring.Application.Features.Sync;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.UnitTests;

public sealed class GroundMissionRulesTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2030-01-01T03:00:00Z");
    private static Mission Ground() => new()
    {
        ExecutionMode = MissionExecutionMode.GROUND_COLLECTION, PlanRevision = 4, DownloadedPlanRevision = 4,
        Status = MissionStatus.SCHEDULED, ScheduledStartAt = Start, ScheduledEndAt = Start.AddMinutes(10)
    };

    [Fact]
    public void Ground_plan_requires_targets_and_gateway_but_no_aircraft_or_waypoints()
    {
        var request = new MissionRequest("Ground", 1, null, 2, Start, Start.AddMinutes(10), [3], [], null,
            ExecutionMode: "GROUND_COLLECTION");
        var validator = new MissionValidator();
        Assert.True(validator.Validate(request).IsValid);
        Assert.False(validator.Validate(request with { UavId = 1 }).IsValid);
        Assert.False(validator.Validate(request with { GatewayId = null }).IsValid);
        Assert.False(validator.Validate(request with { SensorNodeIds = [] }).IsValid);
        Assert.False(validator.Validate(request with { ExecutionMode = "UNKNOWN" }).IsValid);
        Assert.False(validator.Validate(request with { Waypoints = [new(1, null, null, 0, 0, 1, "COLLECT", 1)] }).IsValid);
        Assert.Equal("UAV_FLIGHT", new MissionRequest("Legacy", 1, 1, 2, null, null, [3], [], null).ExecutionMode);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(599, true)]
    [InlineData(600, false)]
    public void Ground_start_obeys_half_open_schedule(int seconds, bool allowed)
    {
        var mission = Ground();
        if (allowed) GroundMissionRules.ValidateStart(mission, 4, Start.AddSeconds(seconds));
        else Assert.Throws<ConflictException>(() => GroundMissionRules.ValidateStart(mission, 4, Start.AddSeconds(seconds)));
    }

    [Fact]
    public void Ground_start_requires_downloaded_revision_and_never_restarts_terminal_mission()
    {
        var mission = Ground();
        Assert.Throws<ConflictException>(() => GroundMissionRules.ValidateStart(mission, null, Start));
        Assert.Throws<ConflictException>(() => GroundMissionRules.ValidateStart(mission, 3, Start));
        mission.DownloadedPlanRevision = 3;
        Assert.Throws<ConflictException>(() => GroundMissionRules.ValidateStart(mission, 4, Start));
        mission.DownloadedPlanRevision = 4;
        mission.Status = MissionStatus.RUNNING;
        GroundMissionRules.ValidateStart(mission, 4, Start);
        mission.Status = MissionStatus.COMPLETED;
        Assert.Throws<ConflictException>(() => GroundMissionRules.ValidateStart(mission, 4, Start));
        mission.Status = MissionStatus.SCHEDULED;
        mission.ExecutionMode = MissionExecutionMode.UAV_FLIGHT;
        Assert.Throws<ConflictException>(() => GroundMissionRules.ValidateStart(mission, 4, Start));
    }

    [Fact]
    public void Ground_has_no_flight_confirmation_and_collection_cannot_extend_past_cancellation()
    {
        var mission = Ground();
        mission.Uav = new Uav { Model = "DJI Tello" };
        Assert.False(TelloMissionRules.Applies(mission));
        Assert.False(MissionLaunchRules.RequiresGatewayConfirmation(mission));
        Assert.Equal("UNAVAILABLE", MissionLaunchRules.State(mission, Start));
        mission.StartedAt = Start;
        mission.CompletedAt = Start.AddMinutes(1);
        Assert.True(GroundMissionRules.CanAcceptCollection(mission, Start.AddSeconds(30)));
        Assert.False(GroundMissionRules.CanAcceptCollection(mission, Start.AddSeconds(-1)));
        Assert.False(GroundMissionRules.CanAcceptCollection(mission, Start.AddMinutes(2)));
        mission.ExecutionMode = MissionExecutionMode.UAV_FLIGHT;
        Assert.True(TelloMissionRules.Applies(mission));
        Assert.True(MissionLaunchRules.RequiresGatewayConfirmation(mission));
    }

    [Fact]
    public void Optional_ground_sync_fields_do_not_change_legacy_batch_hash_shape()
    {
        var payload = new SyncRequest("legacy", null, [], null, [new("node", "node-1", JsonSerializer.SerializeToElement(new { sequence = 1 }))]);
        var json = JsonSerializer.Serialize(payload);
        Assert.Equal("{\"BatchKey\":\"legacy\",\"MissionId\":null,\"Records\":[],\"CollectionResults\":null,\"UnresolvedRecords\":[{\"SensorNodeCode\":\"node\",\"SourceRecordKey\":\"node-1\",\"Payload\":{\"sequence\":1}}]}", json);
        Assert.Contains("\"PlanRevision\":4", JsonSerializer.Serialize(payload with { PlanRevision = 4 }));
    }
}
