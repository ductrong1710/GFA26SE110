using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Features.Equipment;

public sealed record RegisterSensorGatewayRequest(int SensorGatewayId, int SensorNodeId);
public sealed record GatewaySensorRegistrationResponse(int Id, int UavGatewayId, int SensorGatewayId, string SensorGatewayCode,
    int SensorNodeId, string SensorNodeCode, int FarmId, int ZoneId, DateTimeOffset RegisteredAt,
    DateTimeOffset? RevokedAt, int RegisteredByUserId, int? RevokedByUserId);
public sealed record CollectionTargetResponse(int SensorGatewayId, string SensorGatewayCode,
    int SensorNodeId, string SensorNodeCode, int FarmId, int ZoneId, decimal? Latitude = null, decimal? Longitude = null,
    IReadOnlyList<CollectionChannelResponse>? Channels = null);
public sealed record CollectionChannelResponse(int SensorChannelId, string ChannelCode, string? SensorInstanceCode = null);

public sealed record GatewaySensorRegistrationContext(int Id, int UavGatewayId, string UavGatewayType, bool UavGatewayActive,
    int SensorGatewayId, string SensorGatewayCode, string SensorGatewayType, bool SensorGatewayActive,
    int SensorNodeId, string SensorNodeCode, bool SensorNodeActive, int FarmId, int ZoneId,
    DateTimeOffset RegisteredAt, DateTimeOffset? RevokedAt, int RegisteredByUserId, int? RevokedByUserId,
    decimal? NodeLatitude = null, decimal? NodeLongitude = null, IReadOnlyList<CollectionChannelResponse>? Channels = null);

public interface IGatewaySensorRegistrationRepository
{
    Task<T> InTransactionAsync<T>(Func<Task<T>> action, CancellationToken ct);
    Task<GatewaySensorRegistrationContext?> ResolveAsync(int uavGatewayId, int sensorGatewayId, int sensorNodeId, CancellationToken ct);
    Task<GatewaySensorRegistrationContext?> FindActiveAsync(int uavGatewayId, int sensorGatewayId, CancellationToken ct);
    Task<bool> HasActiveSensorGatewayRegistrationAsync(int sensorGatewayId, CancellationToken ct);
    Task<bool> IsSensorGatewayInstalledInZoneAsync(int sensorGatewayId, int farmId, int zoneId, CancellationToken ct);
    Task<IReadOnlyList<GatewaySensorRegistrationContext>> ListForGatewayAsync(int uavGatewayId, bool activeOnly, CancellationToken ct);
    Task<bool> IsActiveUavGatewayAsync(int gatewayId, CancellationToken ct);
    Task<int[]> UavGatewayFarmIdsAsync(int gatewayId, CancellationToken ct);
    Task<int[]> FarmOwnerIdsAsync(int farmId, CancellationToken ct);
    Task AddAsync(GatewaySensorRegistration registration, CancellationToken ct);
    Task RevokeAsync(GatewaySensorRegistrationContext registration, int actorId, DateTimeOffset at, CancellationToken ct);
    Task SaveAsync(CancellationToken ct);
}

public sealed class GatewaySensorRegistrationService(IGatewaySensorRegistrationRepository repository,
    IRentalEntitlementService entitlements, ICurrentUser current, TimeProvider clock)
{
    private int Actor => current.UserId ?? throw new AuthException("Authentication required.");

    public Task<GatewaySensorRegistrationResponse> RegisterAsync(int uavGatewayId, RegisterSensorGatewayRequest request, CancellationToken ct) =>
        repository.InTransactionAsync(async () =>
    {
        var context = await repository.ResolveAsync(uavGatewayId, request.SensorGatewayId, request.SensorNodeId, ct)
            ?? throw new NotFoundException("Gateway or SensorNode not found.");
        RequireRolesAndActive(context);
        var now = clock.GetUtcNow();
        if (!await repository.IsSensorGatewayInstalledInZoneAsync(request.SensorGatewayId, context.FarmId, context.ZoneId, ct))
            throw new BusinessRuleException("Sensor Gateway must have an approved, issued installation setup in the SensorNode Zone.");
        await RequireCurrentRightsAsync(context, now, ct);
        if (await repository.FindActiveAsync(uavGatewayId, request.SensorGatewayId, ct) is not null)
            throw new ConflictException("This Sensor Gateway is already registered to the UAV Gateway.");
        if (await repository.HasActiveSensorGatewayRegistrationAsync(request.SensorGatewayId, ct))
            throw new ConflictException("This Sensor Gateway is already registered to another UAV Gateway.");

        var row = new GatewaySensorRegistration
        {
            UavGatewayId = uavGatewayId, SensorGatewayId = request.SensorGatewayId, SensorNodeId = request.SensorNodeId,
            RegisteredAt = now, RegisteredByUserId = Actor
        };
        await repository.AddAsync(row, ct);
        await repository.SaveAsync(ct);
        return ToResponse(context with { Id = row.Id, RegisteredAt = now, RegisteredByUserId = Actor });
    }, ct);

    public Task<GatewaySensorRegistrationResponse> RevokeAsync(int uavGatewayId, int sensorGatewayId, CancellationToken ct) =>
        repository.InTransactionAsync(async () =>
    {
        var currentLink = await repository.FindActiveAsync(uavGatewayId, sensorGatewayId, ct)
            ?? throw new NotFoundException("Active Sensor Gateway registration not found.");
        var actor = Actor;
        var at = clock.GetUtcNow();
        await repository.RevokeAsync(currentLink, actor, at, ct);
        await repository.SaveAsync(ct);
        return ToResponse(currentLink with { RevokedAt = at, RevokedByUserId = actor });
    }, ct);

    public async Task<IReadOnlyList<GatewaySensorRegistrationResponse>> ListAsync(int uavGatewayId, bool includeHistory, CancellationToken ct)
    {
        var links = await repository.ListForGatewayAsync(uavGatewayId, !includeHistory, ct);
        return links.Select(ToResponse).ToArray();
    }

    public async Task<IReadOnlyList<CollectionTargetResponse>> AuthorizedTargetsAsync(int gatewayId, int authenticatedGateway, CancellationToken ct)
    {
        if (gatewayId != authenticatedGateway) throw new AccessDeniedException("Gateway identity does not match the route.");
        if (!await repository.IsActiveUavGatewayAsync(gatewayId, ct))
            throw new AccessDeniedException("An active UAV Gateway is required.");
        var now = clock.GetUtcNow();
        var farmAuthorized = false;
        foreach (var farmId in await repository.UavGatewayFarmIdsAsync(gatewayId, ct))
            foreach (var ownerId in await repository.FarmOwnerIdsAsync(farmId, ct))
                if ((await entitlements.AuthorizeAsync(new(farmId, ownerId, RentalEntitlementResource.UavGateway,
                        gatewayId, null, now), ct)).Allowed)
                {
                    farmAuthorized = true;
                    break;
                }
        if (!farmAuthorized) throw new AccessDeniedException("The UAV Gateway has no current Farm rental entitlement.");

        var links = await repository.ListForGatewayAsync(gatewayId, true, ct);
        if (links.Count == 0) return [];

        var result = new List<CollectionTargetResponse>();
        foreach (var link in links)
        {
            if (link.UavGatewayType != "UAV_GATEWAY" || !link.UavGatewayActive ||
                link.SensorGatewayType != "SENSOR_GATEWAY" || !link.SensorGatewayActive || !link.SensorNodeActive) continue;
            if (await HasCurrentRightsAsync(link, now, ct))
            {
                var channels = new List<CollectionChannelResponse>();
                var owners = await repository.FarmOwnerIdsAsync(link.FarmId, ct);
                foreach (var channel in link.Channels ?? [])
                    foreach (var ownerId in owners)
                    {
                        var decision = await entitlements.AuthorizeAsync(new(link.FarmId, ownerId,
                            RentalEntitlementResource.SensorChannel, channel.SensorChannelId, link.ZoneId, now), ct);
                        if (!decision.Allowed) continue;
                        channels.Add(channel with { SensorInstanceCode = decision.SensorInstanceCode });
                        break;
                    }
                result.Add(new(link.SensorGatewayId, link.SensorGatewayCode, link.SensorNodeId, link.SensorNodeCode,
                    link.FarmId, link.ZoneId, link.NodeLatitude, link.NodeLongitude, channels));
            }
        }
        return result;
    }

    private async Task RequireCurrentRightsAsync(GatewaySensorRegistrationContext context, DateTimeOffset at, CancellationToken ct)
    {
        if (!await HasCurrentRightsAsync(context, at, ct))
            throw new BusinessRuleException("Both gateways, the SensorNode and the Farm must have an active matching rental entitlement.");
    }

    private async Task<bool> HasCurrentRightsAsync(GatewaySensorRegistrationContext context, DateTimeOffset at, CancellationToken ct)
    {
        if (context.UavGatewayType != GatewayTypes.Uav || !context.UavGatewayActive ||
            context.SensorGatewayType != GatewayTypes.Sensor || !context.SensorGatewayActive || !context.SensorNodeActive) return false;
        if (!await repository.IsSensorGatewayInstalledInZoneAsync(context.SensorGatewayId, context.FarmId, context.ZoneId, ct)) return false;

        var owners = await repository.FarmOwnerIdsAsync(context.FarmId, ct);
        foreach (var ownerId in owners)
        {
            var uav = await entitlements.AuthorizeAsync(new(context.FarmId, ownerId, RentalEntitlementResource.UavGateway,
                context.UavGatewayId, null, at), ct);
            var sensorGateway = await entitlements.AuthorizeAsync(new(context.FarmId, ownerId, RentalEntitlementResource.SensorGateway,
                context.SensorGatewayId, context.ZoneId, at), ct);
            var node = await entitlements.AuthorizeAsync(new(context.FarmId, ownerId, RentalEntitlementResource.SensorNode,
                context.SensorNodeId, context.ZoneId, at), ct);
            if (uav.Allowed && sensorGateway.Allowed && node.Allowed) return true;
        }
        return false;
    }

    private static void RequireRolesAndActive(GatewaySensorRegistrationContext context)
    {
        if (context.UavGatewayType != GatewayTypes.Uav || context.SensorGatewayType != GatewayTypes.Sensor)
            throw new BusinessRuleException("Registration requires a UAV Gateway and a Sensor Gateway with their matching roles.");
        if (!context.UavGatewayActive || !context.SensorGatewayActive || !context.SensorNodeActive)
            throw new BusinessRuleException("Inactive or unaccepted devices cannot be registered for official collection.");
    }

    private static GatewaySensorRegistrationResponse ToResponse(GatewaySensorRegistrationContext x) => new(
        x.Id, x.UavGatewayId, x.SensorGatewayId, x.SensorGatewayCode, x.SensorNodeId, x.SensorNodeCode,
        x.FarmId, x.ZoneId, x.RegisteredAt, x.RevokedAt, x.RegisteredByUserId, x.RevokedByUserId);
}
