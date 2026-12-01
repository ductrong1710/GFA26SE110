using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.CropFlex;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.UnitTests;

public sealed class RentalDepositTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-30T00:00:00Z");

    [Fact]
    public void Sums_zone_snapshots_and_collects_cropflex_in_full()
    {
        var zones = new[]
        {
            Zone(100000, 10000),
            Zone(65000, 6500),
        };
        var deposit = RentalDepositCalculator.Establish(new RentalDepositPolicyVersion { Id = 1, RateBps = 3000 }, zones, Now);
        Assert.Equal(165000, deposit.RentalVnd);
        Assert.Equal(16500, deposit.CropFlexFeeVnd);
        Assert.Equal(49500, deposit.DepositVnd);
        Assert.Equal(66000, deposit.InitialPaymentVnd);
        Assert.Equal(115500, deposit.RemainingVnd);
    }

    [Fact]
    public void No_cropflex_charges_only_rental_deposit_and_rate_edges_round_away_from_zero()
    {
        var noCrop = RentalDepositCalculator.Establish(new RentalDepositPolicyVersion { Id = 1, RateBps = 3000 }, [Zone(165000, 0)], Now);
        Assert.Equal(49500, noCrop.InitialPaymentVnd);
        Assert.Equal(0, noCrop.CropFlexFeeVnd);
        var midpoint = RentalDepositCalculator.Establish(new RentalDepositPolicyVersion { Id = 1, RateBps = 5000 }, [Zone(1, 0)], Now);
        Assert.Equal(1, midpoint.DepositVnd);
        var full = RentalDepositCalculator.Establish(new RentalDepositPolicyVersion { Id = 1, RateBps = 10000 }, [Zone(100, 0)], Now);
        Assert.Equal(100, full.DepositVnd);
        Assert.Equal(0, full.RemainingVnd);
    }

    [Fact]
    public void Rejects_invalid_rate_and_amount_overflow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RentalDepositCalculator.Establish(new() { Id = 1, RateBps = 0 }, [Zone(1, 0)], Now));
        Assert.Throws<ArgumentOutOfRangeException>(() => RentalDepositCalculator.Establish(new() { Id = 1, RateBps = 10001 }, [Zone(1, 0)], Now));
        Assert.Throws<ArgumentOutOfRangeException>(() => RentalDepositCalculator.Establish(new() { Id = 1, RateBps = 10000 },
            [Zone(9_007_199_254_740_991m, 1)], Now));
    }

    [Fact]
    public void Multiple_zones_exclude_support_from_first_payment_and_remaining_balance()
    {
        var standard = CropFlexCalculator.Enrollment(6_000_000, new(1000, 5000, 3));
        var zones = new[] { Zone(6_000_000, standard.PackageFee, standard.SupportLimit), Zone(2_000_000, 0) };
        var deposit = RentalDepositCalculator.Establish(new() { Id = 1, RateBps = 3000 }, zones, Now);
        Assert.Equal(1_800_000, standard.SupportLimit);
        Assert.Equal(8_000_000, deposit.RentalVnd);
        Assert.Equal(600_000, deposit.CropFlexFeeVnd);
        Assert.Equal(2_400_000, deposit.DepositVnd);
        Assert.Equal(3_000_000, deposit.InitialPaymentVnd);
        Assert.Equal(5_600_000, deposit.RemainingVnd);
        Assert.Equal(8_600_000, deposit.InitialPaymentVnd + deposit.RemainingVnd);
    }

    private static ApprovedRentalZone Zone(decimal rental, long cropFlex, long supportLimit = 49500) => new(Guid.NewGuid(), 1, "Zone", 1, 0, rental,
        cropFlex == 0 ? null : new ZoneCropFlexSnapshot("STANDARD", 1, "CF-1", 1000, 300, 2, 0, cropFlex, supportLimit, cropFlex), []);
}
