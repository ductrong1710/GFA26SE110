using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Interfaces;

public interface IFarmRepository
{
    Task<PagedResult<FarmResponse>> ListFarmsAsync(PageQuery query, FarmAccessScope scope, CancellationToken ct);
    Task<PagedResult<ZoneResponse>> ListZonesAsync(int farmId, PageQuery query, CancellationToken ct);
    Task<Farm?> FindFarmAsync(int id, CancellationToken ct);
    Task<Zone?> FindZoneAsync(int id, CancellationToken ct);
    Task<string?[]> GetZoneBoundariesAsync(int farmId, CancellationToken ct);
    Task<(bool Reference, bool Locked)> BoundaryPolicyAsync(int farmId, CancellationToken ct);
    void AddFarm(Farm farm);
    Task<bool> IsExpansionZoneAsync(int id, CancellationToken ct);
    void AddZone(Zone zone);
    Task SaveAsync(CancellationToken ct);
}
