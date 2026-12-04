using FarmMonitoring.Application.Features.Rentals;

namespace FarmMonitoring.UnitTests;

public sealed class RentalEntitlementTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    private static RentalEntitlementEvidence Grant(RentalEntitlementSource source = RentalEntitlementSource.Mf01,
        int farmId = 7, int ownerId = 9, int? zoneId = 11, DateTimeOffset? starts = null, DateTimeOffset? ends = null,
        DateTimeOffset? contractEnds = null,
        bool contractActive = true, bool activated = true, bool resourceActive = true, bool released = false,
        bool functional = true, bool issued = true, bool channelBound = true, bool pending = false, int? contractId = 31) =>
        new(source, farmId, ownerId, starts ?? Start, contractEnds ?? End, contractActive, activated, resourceActive,
            released, functional, issued, zoneId, starts ?? Start, ends ?? contractEnds ?? End, channelBound, pending, contractId, 41, 51);

    private static async Task<RentalEntitlementDecision> Authorize(
        RentalEntitlementRequest request,
        RentalEntitlementEvidence[] grants,
        bool mf01Claim = false,
        bool farmActive = true,
        bool ownerActive = true,
        bool ownerOfFarm = true,
        bool resourceBelongsToFarm = true,
        int? actualZoneId = null)
    {
        var facts = new RentalEntitlementFacts(farmActive, ownerActive, ownerOfFarm,
            resourceBelongsToFarm, mf01Claim, grants, actualZoneId ?? request.ZoneId);
        return await new RentalEntitlementService(new FakeRepository(facts)).AuthorizeAsync(request);
    }

    private static RentalEntitlementRequest ZoneRequest(DateTimeOffset? at = null, int zoneId = 11,
        RentalEntitlementResource resource = RentalEntitlementResource.SensorNode) =>
        new(7, 9, resource, 13, zoneId, at ?? Now);

    [Fact]
    public async Task Mf01_active_contract_and_zone_grant_access() =>
        Assert.True((await Authorize(ZoneRequest(), [Grant()])).Allowed);

    [Fact]
    public async Task Mf02_active_legacy_assignment_grants_access() =>
        Assert.Equal(RentalEntitlementSource.Mf02,
            (await Authorize(ZoneRequest(), [Grant(RentalEntitlementSource.Mf02)])).Source);

    [Fact]
    public async Task Mf01_claim_wins_when_both_sources_exist() =>
        Assert.Equal(RentalEntitlementSource.Mf01, (await Authorize(ZoneRequest(),
            [Grant(RentalEntitlementSource.Mf02), Grant()], mf01Claim: true)).Source);

    [Fact]
    public async Task Missing_rental_is_denied() =>
        Assert.False((await Authorize(ZoneRequest(), [])).Allowed);

    [Fact]
    public async Task Unactivated_rental_is_denied() =>
        Assert.False((await Authorize(ZoneRequest(), [Grant(activated: false)])).Allowed);

    [Fact]
    public async Task Expired_main_contract_is_denied() =>
        Assert.False((await Authorize(ZoneRequest(), [Grant(contractEnds: Now)])).Allowed);

    [Fact]
    public async Task Expired_zone_a_does_not_disable_zone_b() =>
        Assert.True((await Authorize(ZoneRequest(zoneId: 12),
            [Grant(zoneId: 11, ends: Now), Grant(zoneId: 12)])).Allowed);

    [Fact]
    public async Task Farm_uav_remains_available_when_its_linked_zone_expires() =>
        Assert.True((await Authorize(new(7, 9, RentalEntitlementResource.Uav, 13, null, Now),
            [Grant(zoneId: 11, ends: Now)])).Allowed);

    [Fact]
    public async Task Resource_from_another_farm_is_denied() =>
        Assert.Equal("RESOURCE_FARM_MISMATCH", (await Authorize(ZoneRequest(), [Grant()], resourceBelongsToFarm: false)).ReasonCode);

    [Fact]
    public async Task Resource_cannot_be_used_from_another_zone_in_same_farm() =>
        Assert.Equal("ZONE_MISMATCH", (await Authorize(ZoneRequest(), [Grant()], actualZoneId: 12)).ReasonCode);

    [Fact]
    public async Task Claimed_mf01_resource_without_an_effective_installation_has_specific_deny_reason() =>
        Assert.Equal("MF01_CLAIM_NOT_EFFECTIVE", (await Authorize(ZoneRequest(), [], mf01Claim: true)).ReasonCode);

    [Fact]
    public async Task Released_serial_is_denied() =>
        Assert.False((await Authorize(ZoneRequest(resource: RentalEntitlementResource.DeviceSerial), [Grant(released: true)])).Allowed);

    [Fact]
    public async Task Released_channel_binding_is_denied() =>
        Assert.False((await Authorize(ZoneRequest(resource: RentalEntitlementResource.SensorChannel), [Grant(channelBound: false)])).Allowed);

    [Fact]
    public async Task Pending_add_on_is_denied_for_its_new_resource() =>
        Assert.False((await Authorize(ZoneRequest(), [Grant(pending: true)])).Allowed);

    [Fact]
    public async Task Existing_resource_keeps_access_while_another_add_on_is_pending() =>
        Assert.True((await Authorize(ZoneRequest(), [Grant()], mf01Claim: true)).Allowed);

    [Fact]
    public async Task Legacy_assignment_cannot_bypass_mf01_zone_boundary() =>
        Assert.False((await Authorize(ZoneRequest(),
            [Grant(RentalEntitlementSource.Mf02), Grant(zoneId: 12)], mf01Claim: true)).Allowed);

    [Fact]
    public async Task Zone_expansion_does_not_extend_main_contract() =>
        Assert.False((await Authorize(ZoneRequest(at: End.AddTicks(1)), [Grant()])).Allowed);

    [Fact]
    public async Task Farm_uav_does_not_outlive_main_contract() =>
        Assert.False((await Authorize(new(7, 9, RentalEntitlementResource.UavGateway, 13, null, End),
            [Grant(zoneId: 11, ends: End.AddMonths(2), contractEnds: End)])).Allowed);

    [Fact]
    public async Task Permission_is_valid_immediately_before_end_but_not_at_or_after_end()
    {
        var end = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.True((await Authorize(ZoneRequest(end.AddTicks(-1)), [Grant(ends: end, contractEnds: end)])).Allowed);
        Assert.False((await Authorize(ZoneRequest(end), [Grant(ends: end, contractEnds: end)])).Allowed);
        Assert.False((await Authorize(ZoneRequest(end.AddTicks(1)), [Grant(ends: end, contractEnds: end)])).Allowed);
    }

    [Fact]
    public async Task Owner_membership_is_required() =>
        Assert.Equal("OWNER_NOT_AUTHORIZED", (await Authorize(ZoneRequest(), [Grant()], ownerOfFarm: false)).ReasonCode);

    private sealed class FakeRepository(RentalEntitlementFacts facts) : IRentalEntitlementRepository
    {
        public Task<RentalEntitlementFacts> ReadFactsAsync(RentalEntitlementRequest request, CancellationToken ct) => Task.FromResult(facts);
    }
}
