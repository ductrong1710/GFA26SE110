using FarmMonitoring.Application.Common;

namespace FarmMonitoring.Application.Features.Missions;

public sealed record WaypointRequest(int SequenceNo, decimal? Latitude, decimal? Longitude, decimal? LocalX,
    decimal? LocalY, decimal? AltitudeM, string? ActionType, int? PlannedHoldSeconds);
public sealed record MissionTargetRequest(int SensorNodeId, int WaypointSequenceNo, int SequenceNo);
public sealed record MissionRequest(string Name, int FarmId, int? UavId, int? GatewayId,
    DateTimeOffset? ScheduledStartAt, DateTimeOffset? ScheduledEndAt, int[]? SensorNodeIds,
    WaypointRequest[] Waypoints, string? OperatorNotes, MissionTargetRequest[]? TargetAssignments = null, string? Purpose = null, int? ZoneId = null, string ExecutionMode = "UAV_FLIGHT")
{
    // Legacy sensor-only plans remain valid drafts; scheduling requires explicit assignments.
    public int[] TargetSensorIds() => TargetAssignments?.Select(x => x.SensorNodeId).ToArray() ?? SensorNodeIds ?? [];
}
public sealed record ScheduleMissionRequest(DateTimeOffset ScheduledStartAt, DateTimeOffset ScheduledEndAt);
public sealed record MissionActionRequest(string? OperatorNotes, string? FailureReason, string? Note, string? Reason, bool ManualCompletion = false);
public sealed record MissionNoteRequest(string Note, EvidenceImageData[]? Images = null);
public sealed record MissionStatusRequest(string Status, string? Note);
public sealed class MissionQuery : PageQuery
{
    public int? FarmId { get; init; }
    public int? UavId { get; init; }
    public int? GatewayId { get; init; }
    public string? Status { get; init; }
    public DateTimeOffset? ScheduledFrom { get; init; }
    public DateTimeOffset? ScheduledTo { get; init; }
}
public sealed record MissionReference(int Id, string Name);
public sealed record WaypointResponse(int Id, int SequenceNo, decimal? Latitude, decimal? Longitude,
    decimal? LocalX, decimal? LocalY, decimal? AltitudeM, string? ActionType, int? PlannedHoldSeconds);
public sealed record TargetResponse(int Id, int SensorNodeId, string? SensorName, int? WaypointId, int? SequenceNo, string Status);
public sealed record MissionProgress(int TotalTargets, int SuccessfulTargets, int FailedTargets, int SkippedTargets, int PendingTargets);
public sealed record MissionDataTransfer(long? CollectedRecords, long SyncedRecords, DateTimeOffset? LastSyncedAt, string? SyncStatus = null);
public sealed record MissionSummary(int Id, string Name, int FarmId, int? UavId, int? GatewayId, string Status,
    DateTimeOffset? ScheduledStartAt, DateTimeOffset? ScheduledEndAt, DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt,
    int? ZoneId = null, int CreatedByUserId = 0, string ExecutionMode = "UAV_FLIGHT");
public sealed record MissionResponse(int Id, string Name, string Status, MissionReference Farm,
    MissionReference? Uav, MissionReference? Gateway, DateTimeOffset? ScheduledStartAt, DateTimeOffset? ScheduledEndAt,
    DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt, int CreatedByUserId, string? OperatorNotes,
    string? FailureReason, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt,
    IReadOnlyList<TargetResponse> Targets, IReadOnlyList<WaypointResponse> Waypoints, MissionProgress Progress, int PlanRevision = 0, string? Purpose = null, MissionReference? Zone = null, MissionDataTransfer? DataTransfer = null, string ExecutionMode = "UAV_FLIGHT");
public sealed record MissionResults(int MissionId, string Status, int TotalTargets, int SuccessfulTargets,
    int FailedTargets, int SkippedTargets, int PendingTargets, IReadOnlyList<TargetResponse> Targets, MissionDataTransfer? DataTransfer = null);
public sealed record MissionLogResponse(int Id, int MissionId, int? UserId, int? GatewayId, string LogType, string Message, DateTimeOffset CreatedAt, int ImageCount = 0);
