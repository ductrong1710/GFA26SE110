namespace FarmMonitoring.Application.Features.Rentals;

public enum RentalEntitlementResource
{
    Uav,
    UavGateway,
    SensorGateway,
    SensorNode,
    SensorChannel,
    DeviceSerial
}

public enum RentalEntitlementSource { Mf01, Mf02 }

public sealed record RentalEntitlementRequest(
    int FarmId,
    int OwnerId,
    RentalEntitlementResource Resource,
    int ResourceId,
    int? ZoneId,
    DateTimeOffset At);

public sealed record RentalEntitlementEvidence(
    RentalEntitlementSource Source,
    int FarmId,
    int OwnerId,
    DateTimeOffset ContractStartsAt,
    DateTimeOffset ContractEndsAt,
    bool ContractActive,
    bool Activated,
    bool ResourceActive,
    bool Released,
    bool Functional,
    bool SerialIssued,
    int? ZoneId = null,
    DateTimeOffset? ZoneStartsAt = null,
    DateTimeOffset? ZoneEndsAt = null,
    bool ChannelBound = true,
    bool PendingActivation = false,
    int? ContractId = null,
    int? SetupId = null,
    int? SerialId = null,
    string? SensorInstanceCode = null);

public sealed record RentalEntitlementFacts(
    bool FarmActive,
    bool OwnerActive,
    bool OwnerOfFarm,
    bool ResourceBelongsToFarm,
    bool HasMf01Claim,
    IReadOnlyList<RentalEntitlementEvidence> Evidence,
    int? ActualZoneId = null);

public sealed record RentalEntitlementDecision(
    bool Allowed,
    string ReasonCode,
    RentalEntitlementSource? Source = null,
    int? ContractId = null,
    int? ZoneId = null,
    int? SetupId = null,
    int? SerialId = null,
    DateTimeOffset? EffectiveFrom = null,
    DateTimeOffset? EffectiveUntil = null,
    string? SensorInstanceCode = null);

public interface IRentalEntitlementRepository
{
    Task<RentalEntitlementFacts> ReadFactsAsync(RentalEntitlementRequest request, CancellationToken ct);
}

public interface IRentalEntitlementService
{
    Task<RentalEntitlementDecision> AuthorizeAsync(RentalEntitlementRequest request, CancellationToken ct = default);
}

public sealed class RentalEntitlementService(IRentalEntitlementRepository repository) : IRentalEntitlementService
{
    public async Task<RentalEntitlementDecision> AuthorizeAsync(RentalEntitlementRequest request, CancellationToken ct = default)
    {
        if (request.FarmId <= 0 || request.OwnerId <= 0 || request.ResourceId <= 0 ||
            request.Resource is not (RentalEntitlementResource.Uav or RentalEntitlementResource.UavGateway) && request.ZoneId is null)
            return new(false, "INVALID_REQUEST");
        var facts = await repository.ReadFactsAsync(request, ct);
        if (!facts.FarmActive) return new(false, "FARM_INACTIVE");
        if (!facts.OwnerActive || !facts.OwnerOfFarm) return new(false, "OWNER_NOT_AUTHORIZED");
        if (!facts.ResourceBelongsToFarm) return new(false, "RESOURCE_FARM_MISMATCH");
        if (request.Resource is not (RentalEntitlementResource.Uav or RentalEntitlementResource.UavGateway) &&
            request.ZoneId is int zoneId && facts.ActualZoneId != zoneId) return new(false, "ZONE_MISMATCH");

        var farmScoped = request.Resource is RentalEntitlementResource.Uav or RentalEntitlementResource.UavGateway;
        var candidates = facts.Evidence
            .Where(x => x.FarmId == request.FarmId && x.OwnerId == request.OwnerId)
            .Where(x => x.ContractActive && x.Activated && x.ResourceActive && !x.Released && x.Functional && x.SerialIssued && !x.PendingActivation)
            .Where(x => x.ContractStartsAt <= request.At && request.At < x.ContractEndsAt)
            .Where(x => farmScoped || x.Source == RentalEntitlementSource.Mf02 ||
                x.ZoneId == request.ZoneId && x.ZoneStartsAt <= request.At && request.At < x.ZoneEndsAt)
            .Where(x => farmScoped || request.ZoneId is null || x.ZoneId == request.ZoneId)
            .Where(x => request.Resource != RentalEntitlementResource.SensorChannel || x.ChannelBound)
            .OrderBy(x => x.Source == RentalEntitlementSource.Mf01 ? 0 : 1)
            .ThenByDescending(x => x.ContractEndsAt)
            .ToArray();

        // MF01 owns a physical resource once claimed. A legacy assignment may not widen its
        // Zone, serial, installation, activation, or time boundary.
        if (facts.HasMf01Claim) candidates = candidates.Where(x => x.Source == RentalEntitlementSource.Mf01).ToArray();
        var grant = candidates.FirstOrDefault();
        if (grant is null)
        {
            var hasCandidate = facts.Evidence.Any(x => x.FarmId == request.FarmId && x.OwnerId == request.OwnerId);
            return new(false, hasCandidate ? "RENTAL_NOT_EFFECTIVE" : facts.HasMf01Claim ? "MF01_CLAIM_NOT_EFFECTIVE" : "NO_RENTAL_ENTITLEMENT");
        }

        var effectiveUntil = farmScoped ? grant.ContractEndsAt : grant.ZoneEndsAt ?? grant.ContractEndsAt;
        return new(true, "AUTHORIZED", grant.Source, grant.ContractId, farmScoped ? null : grant.ZoneId,
            grant.SetupId, grant.SerialId, farmScoped ? grant.ContractStartsAt : grant.ZoneStartsAt ?? grant.ContractStartsAt, effectiveUntil,
            grant.SensorInstanceCode);
    }
}
