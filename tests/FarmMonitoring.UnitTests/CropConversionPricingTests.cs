using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Features.TechnicalFees;

namespace FarmMonitoring.UnitTests;

public sealed class CropConversionPricingTests
{
    private static readonly DateOnly Start = new(2028, 1, 31);
    private static readonly DateOnly End = new(2028, 2, 29);

    [Theory]
    [InlineData("BASIC", 2000, 1350000, 119400)]
    [InlineData("STANDARD", 5000, 1350000, 298500)]
    [InlineData("PREMIUM", 10000, 1350000, 597000)]
    [InlineData("STANDARD", 5000, 100000, 100000)]
    [InlineData("PREMIUM", 10000, 0, 0)]
    [InlineData(null, 0, 0, 0)]
    public void Calculates_net_rental_and_uses_purchased_support(string? package, int rate, long available, long support)
    {
        var enrollment = package == null ? null : new ZoneCropFlexSnapshot(package, 1, "fixture", 1000, rate, 3,
            4500000, 450000, 1350000, 4950000);
        var price = CropConversionPricing.Calculate(Start, End,
            [new(1, 720000, CropConversionAction.Replace, 960000, 1)],
            new(100000, 200000, 0, 0), 57000, false, enrollment, available);
        Assert.Equal(720000, price.OldRentalVnd);
        Assert.Equal(960000, price.NewRentalVnd);
        Assert.Equal(240000, price.Cost.RentalDifference);
        Assert.Equal(597000, price.Cost.EligibleCost);
        Assert.Equal(support, price.Cost.SupportAmount);
        Assert.Equal(597000 - support, price.Cost.CustomerPayable);
        Assert.Equal(available - support, price.Cost.RemainingSupportLimit);
    }

    [Theory]
    [InlineData(60000, 0)]
    [InlineData(100000, 0)]
    [InlineData(140000, 40000)]
    public void Nets_costs_across_all_lines_and_charges_relocation_only(int addition, long difference)
    {
        var price = CropConversionPricing.Calculate(Start, End,
            [new(1, 100000, CropConversionAction.Remove, null, 0),
             new(2, 80000, CropConversionAction.Relocate, null, 0),
             new(null, null, CropConversionAction.Add, addition, 1)],
            new(13000, 17000, 5000, 23000), 0, true, null, 0);
        Assert.Equal(difference, price.Cost.RentalDifference);
        Assert.Equal(58000, price.TechnicalFeeVnd);
    }

    [Fact]
    public void Preserves_price_for_keep_and_rejects_duplicate_serial()
    {
        CropConversionPriceLine kept = new(1, 29000, CropConversionAction.Keep, null, 0);
        var price = CropConversionPricing.Calculate(Start, new DateOnly(2028, 3, 1), [kept], new(1, 1, 1, 1),
            0, false, null, 0);
        Assert.Equal(29935, price.OldRentalVnd);
        Assert.Equal(price.OldRentalVnd, price.NewRentalVnd);
        Assert.Equal(0, price.Cost.CustomerPayable);
        Assert.Throws<BusinessRuleException>(() => CropConversionPricing.Calculate(Start, End, [kept, kept],
            new(0, 0, 0, 0), 0, false, null, 0));
    }
}
