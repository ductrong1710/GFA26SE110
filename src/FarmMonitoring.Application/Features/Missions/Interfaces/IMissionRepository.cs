using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Missions;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Interfaces;

public interface IMissionRepository
{
    Task<T> InTransactionAsync<T>(Func<Task<T>> action, CancellationToken ct);
    Task<Mission?> FindAsync(int id, bool forUpdate, CancellationToken ct);
    Task<Mission?> GetNextScheduledForGatewayAsync(int gatewayId, CancellationToken ct);
    Task<bool> HasDeviceLogAsync(int missionId, int gatewayId, string logType, CancellationToken ct);
    Task<Zone?> GetZoneAsync(int id, CancellationToken ct);
    Task<Farm?> GetFarmAsync(int id, CancellationToken ct);
    Task<IReadOnlyList<SensorNode>> GetSensorsAsync(int[] ids, CancellationToken ct);
    Task<Uav?> LockUavAsync(int id, CancellationToken ct);
    Task<Gateway?> LockGatewayAsync(int id, CancellationToken ct);
    Task EnsureRentalAsync(Mission mission, DateTimeOffset now, CancellationToken ct);
    Task EnsureNoServicePlanChangeAsync(int missionId, CancellationToken ct);
    Task<bool> GroundCompletionAsync(Mission mission, CancellationToken ct);
    Task<MissionDataTransfer> DataTransferAsync(int missionId, CancellationToken ct);
    Task<IReadOnlyList<string>> ReservationConflictsAsync(Mission mission, bool starting, FarmAccessScope? scope, CancellationToken ct, int? excludeServiceId = null);
    Task ReplacePlanAsync(Mission mission, IReadOnlyList<MissionTarget> targets, IReadOnlyList<MissionWaypoint> waypoints, CancellationToken ct);
    void Add(Mission mission);
    void AddLog(MissionLog log);
    Task<EvidenceImageData[]> NoteImagesAsync(int missionId, int noteId, CancellationToken ct);
    Task SaveAsync(CancellationToken ct);
    Task<PagedResult<MissionSummary>> ListAsync(MissionQuery query, FarmAccessScope scope, CancellationToken ct);
    Task<PagedResult<MissionLogResponse>> LogsAsync(int id, PageQuery query, CancellationToken ct);
}
