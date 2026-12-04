using System.Text.Json;
using FarmMonitoring.Application.Features.TechnicalFees;

namespace FarmMonitoring.UnitTests;

public sealed class TechnicalFeeTests
{
    private static readonly TechnicalFeeRates Rates = new(15000, 30000, 25000, 50000);

    [Theory]
    [InlineData(0, 0, 0, 0, false, 0)]
    [InlineData(2, 0, 0, 0, false, 30000)]
    [InlineData(0, 3, 0, 0, false, 90000)]
    [InlineData(0, 0, 4, 0, false, 100000)]
    [InlineData(0, 0, 0, 2, false, 100000)]
    [InlineData(2, 3, 1, 1, false, 195000)]
    [InlineData(2, 3, 1, 1, true, 0)]
    public void Calculates_exact_fee(int removal, int installation, int relocation, int zone, bool initial, int total) =>
        Assert.Equal(total, TechnicalFeeCalculator.Calculate(Rates, removal, installation, relocation, zone, initial));

    [Fact]
    public void Validates_inputs_and_total()
    {
        Assert.Equal(0, TechnicalFeeCalculator.Calculate(new(0, 0, 0, 0), 2, 3, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => TechnicalFeeCalculator.Calculate(Rates, -1, 0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TechnicalFeeCalculator.Calculate(Rates with { RemovalUnitPriceVnd = -1 }, 1, 0, 0, 0));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<long>("1.5"));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<UpdateTechnicalFeePolicy>("""{"RemovalUnitPriceVnd":1.5}"""));
        Assert.Throws<OverflowException>(() => TechnicalFeeCalculator.Calculate(Rates, TechnicalFeeCalculator.MaximumAmountVnd, 0, 0, 0));
        var maximum = new TechnicalFeeRates(TechnicalFeeCalculator.MaximumAmountVnd, 1, 0, 0);
        Assert.Throws<OverflowException>(() => TechnicalFeeCalculator.Calculate(maximum, 1, 1, 0, 0));
        Assert.Throws<OverflowException>(() => TechnicalFeeCalculator.Calculate(maximum, 1024, 1024, 0, 0));
    }
}
