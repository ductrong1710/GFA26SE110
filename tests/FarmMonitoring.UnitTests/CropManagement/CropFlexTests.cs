using FarmMonitoring.Application.Features.CropFlex;

namespace FarmMonitoring.UnitTests;

public sealed class CropFlexTests
{
    [Theory]
    [InlineData(6000000, 500, 2, 300000, 600000, 6300000)]
    [InlineData(6000000, 1000, 3, 600000, 1800000, 6600000)]
    [InlineData(6000000, 1500, 3, 900000, 2700000, 6900000)]
    [InlineData(0, 500, 2, 0, 0, 0)]
    [InlineData(10, 500, 2, 1, 2, 11)]
    [InlineData(10000, 512, 2, 512, 1024, 10512)]
    [InlineData(8000000, 512, 2, 409600, 819200, 8409600)]
    public void Computes_enrollment(long rental, int rate, int multiplier, long fee, long limit, long total) =>
        Assert.Equal(new CropFlexEnrollment(fee, limit, total), CropFlexCalculator.Enrollment(rental, new(rate, 2000, multiplier)));

    [Theory]
    [InlineData(1800000, 450000, 450000, 1350000)]
    [InlineData(200000, 200000, 700000, 0)]
    [InlineData(0, 0, 900000, 0)]
    public void Limits_support(long remaining, long support, long payable, long updated) =>
        Assert.Equal(new CropFlexSupport(600000, 900000, support, payable, updated),
            CropFlexCalculator.Support(1200000, 600000, 100000, 200000, 5000, remaining));

    [Fact]
    public void Rejects_invalid_amounts_and_never_refunds_negative_rental_difference()
    {
        var terms = new CropFlexTerms(500, 2000, 2);
        Assert.Equal(new CropFlexSupport(0, 100, 50, 50, 450), CropFlexCalculator.Support(50, 100, 60, 40, 5000, 500));
        Assert.Throws<ArgumentOutOfRangeException>(() => CropFlexCalculator.Enrollment(-1, terms));
        Assert.Throws<ArgumentOutOfRangeException>(() => CropFlexCalculator.Enrollment(1, terms with { PackageRateBps = 0 }));
        Assert.Throws<OverflowException>(() => CropFlexCalculator.Enrollment(CropFlexCalculator.MaximumAmountVnd, terms));
        Assert.Throws<OverflowException>(() => CropFlexCalculator.Enrollment(60000000, terms with { PackageRateBps = 10000, SupportMultiplier = int.MaxValue }));
        Assert.Throws<OverflowException>(() => CropFlexCalculator.Support(CropFlexCalculator.MaximumAmountVnd, 0, 1, 0, 5000, 0));
    }
}
