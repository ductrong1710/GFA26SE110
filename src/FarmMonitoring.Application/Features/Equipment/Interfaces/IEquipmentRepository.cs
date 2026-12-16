using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Interfaces;

public interface IEquipmentRepository
{
    Task<PagedResult<UavResponse>> ListUavsAsync(PageQuery query, int actorId, DateTimeOffset now, CancellationToken ct);
    Task<PagedResult<GatewayResponse>> ListGatewaysAsync(GatewayQuery query, int actorId, DateTimeOffset now, CancellationToken ct);
    Task<EquipmentRental?> ReadRentalAsync(int deviceId, bool uav, int actorId, DateTimeOffset now, CancellationToken ct);
    Task<Uav?> FindUavAsync(int id, CancellationToken ct);
    Task<Gateway?> FindGatewayAsync(int id, CancellationToken ct);
    Task<PagedResult<RegistrationCandidate>> RegistrationCandidatesAsync(string role, PageQuery query, CancellationToken ct);
    Task<int> RegisterAsync(AssetHistory registration, int? inventoryDeviceId, CancellationToken ct);
    void AddHistory(AssetHistory history);
    Task<IReadOnlyList<FarmMonitoring.Application.Features.Equipment.AssetHistoryResponse>> ReadHistoryAsync(int id, string kind, CancellationToken ct);
    Task SaveAsync(CancellationToken ct);
    Task<bool> RecordHeartbeatAsync(int id, DateTimeOffset receivedAt, CancellationToken ct);
}
