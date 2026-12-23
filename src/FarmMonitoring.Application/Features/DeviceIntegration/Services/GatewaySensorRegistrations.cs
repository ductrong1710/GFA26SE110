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

public sealed record EspObservation(int SensorGatewayId, string DeviceCode, int FarmId, int ZoneId,
    DateTimeOffset SeenAt, string FirmwareVersion, string? ChipId);
public sealed record EspSensor(string Serial, string? Driver, string? Pin);
public sealed record EspRegistration(int Id, int UavGatewayId, int SensorGatewayId, string SensorGatewayCode,
    string SensorGatewayName, string? SerialNumber, int SensorNodeId, string SensorNodeCode, string FarmName, string ZoneName,
    DateTimeOffset RegisteredAt, DateTimeOffset? RevokedAt, string Status, DateTimeOffset? LastSeenAt,
    string? ChipId, string? FirmwareVersion, DateTimeOffset? LastDataAt, DateTimeOffset? LastGroundTestAt,
    EspSensor[] Sensors);

public interface IGatewaySensorRegistrationRepository
{
    Task<IReadOnlyList<EspRegistration>> ListEspAsync(int gatewayId, bool history, DateTimeOffset now, CancellationToken ct);
    Task<int> ObserveEspAsync(int gatewayId, EspObservation[] reports, CancellationToken ct);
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
    private int Actor => current.UserId ?? throw new AuthException("Vui lòng đăng nhập.");

    public Task<GatewaySensorRegistrationResponse> RegisterAsync(int uavGatewayId, RegisterSensorGatewayRequest request, CancellationToken ct) =>
        repository.InTransactionAsync(async () =>
    {
        var context = await repository.ResolveAsync(uavGatewayId, request.SensorGatewayId, request.SensorNodeId, ct)
            ?? throw new NotFoundException("Không tìm thấy bộ thu hoặc thiết bị cảm biến.");
        RequireRolesAndActive(context);
        var now = clock.GetUtcNow();
        if (!await repository.IsSensorGatewayInstalledInZoneAsync(request.SensorGatewayId, context.FarmId, context.ZoneId, ct))
            throw new BusinessRuleException("Bộ thu cảm biến phải có cấu hình lắp đặt đã duyệt và đã cấp tại khu vực của cảm biến.");
        await RequireCurrentRightsAsync(context, now, ct);
        if (await repository.FindActiveAsync(uavGatewayId, request.SensorGatewayId, ct) is not null)
            throw new ConflictException("Bộ thu cảm biến này đã đăng ký với bộ thu UAV.");
        if (await repository.HasActiveSensorGatewayRegistrationAsync(request.SensorGatewayId, ct))
            throw new ConflictException("Bộ thu cảm biến này đã đăng ký với một bộ thu UAV khác.");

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
            ?? throw new NotFoundException("Không tìm thấy đăng ký còn hiệu lực của bộ thu cảm biến.");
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

    public Task<IReadOnlyList<EspRegistration>> ListEspAsync(int gatewayId, bool history, CancellationToken ct)
        => repository.ListEspAsync(gatewayId, history, clock.GetUtcNow(), ct);

    public Task<int> ObserveEspAsync(int gatewayId, int authenticatedGateway, EspObservation[] reports, CancellationToken ct)
    {
        if (gatewayId != authenticatedGateway) throw AccessDeniedException.OutsideScope();
        var now = clock.GetUtcNow();
        if (reports.Length is < 1 or > 20 || reports.Any(x => x is null || x.SensorGatewayId <= 0 ||
            x.FarmId <= 0 || x.ZoneId <= 0 || x.DeviceCode is not { Length: > 0 and <= 64 } ||
            x.FirmwareVersion is not { Length: > 0 and <= 32 } || x.FirmwareVersion.Any(c => c < ' ' || c > '~') ||
            x.ChipId is not null && (x.ChipId.Length != 6 || !x.ChipId.All(char.IsAsciiHexDigitUpper)) ||
            x.SeenAt.Offset != TimeSpan.Zero || x.SeenAt < now.AddSeconds(-45) || x.SeenAt > now.AddSeconds(5)) ||
            reports.DistinctBy(x => x.SensorGatewayId).Count() != reports.Length)
            throw new BusinessRuleException("Báo cáo kết nối ESP8266 không hợp lệ hoặc đã quá hạn.");
        return repository.ObserveEspAsync(gatewayId, reports, ct);
    }

    public async Task<IReadOnlyList<CollectionTargetResponse>> AuthorizedTargetsAsync(int gatewayId, int authenticatedGateway, CancellationToken ct)
    {
        if (gatewayId != authenticatedGateway) throw new AccessDeniedException("Danh tính bộ thu không khớp với đường dẫn.");
        if (!await repository.IsActiveUavGatewayAsync(gatewayId, ct))
            throw new AccessDeniedException("Cần bộ thu UAV đang hoạt động.");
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
        if (!farmAuthorized) throw new AccessDeniedException("Bộ thu UAV chưa có quyền thuê hiện hành tại nông trại.");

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
            throw new BusinessRuleException("Hai bộ thu, thiết bị cảm biến và nông trại phải cùng thuộc quyền thuê đang có hiệu lực.");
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
            throw new BusinessRuleException("Đăng ký cần một bộ thu UAV và một bộ thu cảm biến đúng vai trò.");
        if (!context.UavGatewayActive || !context.SensorGatewayActive || !context.SensorNodeActive)
            throw new BusinessRuleException("Thiết bị ngừng hoạt động hoặc chưa được nghiệm thu không thể đăng ký thu thập chính thức.");
    }

    private static GatewaySensorRegistrationResponse ToResponse(GatewaySensorRegistrationContext x) => new(
        x.Id, x.UavGatewayId, x.SensorGatewayId, x.SensorGatewayCode, x.SensorNodeId, x.SensorNodeCode,
        x.FarmId, x.ZoneId, x.RegisteredAt, x.RevokedAt, x.RegisteredByUserId, x.RevokedByUserId);
}
