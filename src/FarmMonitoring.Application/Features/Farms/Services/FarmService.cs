using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Farms;

public sealed class FarmService(FarmAccessService access, IFarmRepository repository, TimeProvider clock, IValidator<FarmRequest> farmValidator,
    IValidator<ZoneRequest> zoneValidator, IValidator<FarmStatusRequest> statusValidator, IValidator<PageQuery> pageValidator)
{
    public async Task<PagedResult<FarmResponse>> ListFarmsAsync(PageQuery query, CancellationToken ct)
    {
        await pageValidator.ValidateAndThrowAsync(query, ct);
        return await repository.ListFarmsAsync(query, await access.GetScopeAsync(ct), ct);
    }

    public async Task<PagedResult<ZoneResponse>> ListZonesAsync(int farmId, PageQuery query, CancellationToken ct)
    {
        await pageValidator.ValidateAndThrowAsync(query, ct);
        var farm = await RequireFarmAsync(farmId, ct);
        var zones = await repository.ListZonesAsync(farmId, query, ct);
        return await HideReferenceForOwnerAsync(farm, ct)
            ? zones with { Items = zones.Items.Select(HideZoneReference).ToArray() } : zones;
    }

    public async Task<FarmResponse> GetFarmAsync(int id, CancellationToken ct)
    {
        var farm = await RequireFarmAsync(id, ct);
        var state = await repository.BoundaryPolicyAsync(id, ct);
        var response = ToResponse(farm);
        var isReference = !farm.IsActive && state.Reference;
        return isReference && !(await access.GetScopeAsync(ct)).IsAdministrator
            ? response with { Boundary = null, Latitude = null, Longitude = null }
            : response with { BoundaryReference = isReference, BoundaryReadOnly = state.Locked };
    }

    public async Task<ZoneResponse> GetZoneAsync(int id, CancellationToken ct)
    {
        var zone = await RequireZoneAsync(id, ct);
        var farm = await RequireFarmAsync(zone.FarmId, ct);
        var response = ToResponse(zone);
        return await HideReferenceForOwnerAsync(farm, ct) ? HideZoneReference(response) : response;
    }

    private async Task<bool> HideReferenceForOwnerAsync(Farm farm, CancellationToken ct) =>
        !farm.IsActive && !(await access.GetScopeAsync(ct)).IsAdministrator &&
        (await repository.BoundaryPolicyAsync(farm.Id, ct)).Reference;

    private static ZoneResponse HideZoneReference(ZoneResponse zone) =>
        zone with { Boundary = null, CenterLatitude = null, CenterLongitude = null };

    public async Task<FarmResponse> CreateFarmAsync(FarmRequest request, CancellationToken ct)
    {
        await farmValidator.ValidateAndThrowAsync(request, ct);
        var farm = new Farm { CreatedAt = clock.GetUtcNow() };
        Apply(farm, request);
        var scope = await access.GetScopeAsync(ct);
        if (!scope.IsAdministrator) farm.UserFarms.Add(new UserFarm { UserId = scope.UserId, CreatedAt = farm.CreatedAt });
        // EF commits the farm and creator assignment in the same SaveChanges transaction.
        repository.AddFarm(farm);
        await repository.SaveAsync(ct);
        return ToResponse(farm);
    }

    public async Task<FarmResponse> UpdateFarmAsync(int id, FarmRequest request, CancellationToken ct)
    {
        await farmValidator.ValidateAndThrowAsync(request, ct);
        var farm = await RequireFarmAsync(id, ct);
        var policy = await repository.BoundaryPolicyAsync(id, ct);
        GuardBoundary(policy.Locked, farm.BoundaryGeoJson, request.Boundary);
        if (policy.Locked)
        {
            farm.Name = request.Name.Trim();
            farm.Description = request.Description;
        }
        else
        {
            if (request.Boundary is not null)
                foreach (var boundary in await repository.GetZoneBoundariesAsync(id, ct))
                    BoundaryGeometry.EnsureInside(BoundaryGeometry.Deserialize(boundary), request.Boundary);
            Apply(farm, request);
        }
        farm.UpdatedAt = clock.GetUtcNow();
        await repository.SaveAsync(ct);
        return ToResponse(farm);
    }

    public async Task<FarmResponse> SetFarmStatusAsync(int id, FarmStatusRequest request, CancellationToken ct)
    {
        await statusValidator.ValidateAndThrowAsync(request, ct);
        var farm = await RequireFarmAsync(id, ct);
        if (request.IsActive == true && !farm.IsActive && (await repository.BoundaryPolicyAsync(id, ct)).Reference)
            throw new ConflictException("Trang trại chỉ được kích hoạt sau khi hoàn tất quy trình nghiệm thu và kích hoạt hợp đồng.");
        farm.IsActive = request.IsActive!.Value;
        farm.UpdatedAt = clock.GetUtcNow();
        await repository.SaveAsync(ct);
        return ToResponse(farm);
    }

    public async Task<ZoneResponse> CreateZoneAsync(int farmId, ZoneRequest request, CancellationToken ct)
    {
        await zoneValidator.ValidateAndThrowAsync(request, ct);
        var farm = await RequireFarmAsync(farmId, ct);
        BoundaryGeometry.EnsureInside(request.Boundary, BoundaryGeometry.Deserialize(farm.BoundaryGeoJson));
        var zone = new Zone { FarmId = farmId, CreatedAt = clock.GetUtcNow() };
        Apply(zone, request);
        repository.AddZone(zone);
        await repository.SaveAsync(ct);
        return ToResponse(zone);
    }

    public async Task<ZoneResponse> UpdateZoneAsync(int id, ZoneRequest request, CancellationToken ct)
    {
        await zoneValidator.ValidateAndThrowAsync(request, ct);
        var zone = await RequireZoneAsync(id, ct);
        var farm = await RequireFarmAsync(zone.FarmId, ct);
        var policy = await repository.BoundaryPolicyAsync(farm.Id, ct);
        var locked = policy.Locked || await repository.IsExpansionZoneAsync(zone.Id, ct);
        GuardBoundary(locked, zone.BoundaryGeoJson, request.Boundary);
        if (locked)
        {
            zone.Name = request.Name.Trim();
            zone.Description = request.Description;
        }
        else
        {
            BoundaryGeometry.EnsureInside(request.Boundary, BoundaryGeometry.Deserialize(farm.BoundaryGeoJson));
            Apply(zone, request);
        }
        zone.UpdatedAt = clock.GetUtcNow();
        await repository.SaveAsync(ct);
        return ToResponse(zone);
    }

    private static void GuardBoundary(bool locked, string? stored, BoundaryPolygon? requested)
    {
        if (locked && BoundaryGeometry.Serialize(BoundaryGeometry.Deserialize(stored)) != BoundaryGeometry.Serialize(requested))
            throw new ConflictException("Ranh giới thuộc quy trình lắp đặt và nghiệm thu, không thể chỉnh sửa trực tiếp.");
    }

    private async Task<Farm> RequireFarmAsync(int id, CancellationToken ct)
    {
        await access.EnsureAsync(FarmResource.Farm, id, ct);
        return await repository.FindFarmAsync(id, ct) ?? throw new NotFoundException("Không tìm thấy nông trại.");
    }
    private async Task<Zone> RequireZoneAsync(int id, CancellationToken ct)
    {
        await access.EnsureAsync(FarmResource.Zone, id, ct);
        return await repository.FindZoneAsync(id, ct) ?? throw new NotFoundException("Không tìm thấy khu vực.");
    }
    private static void Apply(Farm farm, FarmRequest request)
    {
        farm.Name = request.Name.Trim();
        farm.Description = request.Description;
        farm.Latitude = request.Latitude;
        farm.Longitude = request.Longitude;
        farm.BoundaryGeoJson = BoundaryGeometry.Serialize(request.Boundary);
        if (request.Boundary is not null) (farm.Latitude, farm.Longitude) = BoundaryGeometry.Center(request.Boundary);
    }
    private static void Apply(Zone zone, ZoneRequest request)
    {
        zone.Name = request.Name.Trim();
        zone.Description = request.Description;
        zone.CenterLatitude = request.CenterLatitude;
        zone.CenterLongitude = request.CenterLongitude;
        zone.BoundaryGeoJson = BoundaryGeometry.Serialize(request.Boundary);
        if (request.Boundary is not null) (zone.CenterLatitude, zone.CenterLongitude) = BoundaryGeometry.Center(request.Boundary);
    }
    private static FarmResponse ToResponse(Farm x) => new(x.Id, x.Name, x.Description, x.Latitude, x.Longitude, x.IsActive, x.CreatedAt, x.UpdatedAt, BoundaryGeometry.Deserialize(x.BoundaryGeoJson));
    private static ZoneResponse ToResponse(Zone x) => new(x.Id, x.FarmId, x.Name, x.Description, x.CenterLatitude, x.CenterLongitude, x.CreatedAt, x.UpdatedAt, BoundaryGeometry.Deserialize(x.BoundaryGeoJson));
}
