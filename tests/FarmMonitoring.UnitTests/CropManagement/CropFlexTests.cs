using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.CropFlex;

namespace FarmMonitoring.UnitTests;

public sealed class CropFlexTests
{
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
        Assert.Equal(new CropFlexSupport(0, 100, 50, 50, 450), CropFlexCalculator.Support(50, 100, 60, 40, 5000, 500));
        Assert.Throws<OverflowException>(() => CropFlexCalculator.Support(VndAmount.Maximum, 0, 1, 0, 5000, 0));
    }
}
