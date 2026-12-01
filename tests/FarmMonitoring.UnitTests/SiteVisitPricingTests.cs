using System.Globalization;
using System.Text.Json;
using FarmMonitoring.Application.Features.Consultations;
using FluentValidation;

namespace FarmMonitoring.UnitTests;

public class SiteVisitPricingTests
{
    [Fact]
    public void Travel_fee_policy_bounds_preserve_exact_nonnegative_wire_amounts()
    {
        const long max = 9_007_199_254_740_991;
        var policy = new UpdateTravelFeePolicy(1, 40, 65, 100, max, max, 0, "Boundary fixture");
        var tariff = policy.Validate();
        Assert.Equal(0, SiteVisitPricing.CalculateRoadFee(39_999m, tariff));
        Assert.Equal(max, SiteVisitPricing.CalculateRoadFee(40_000m, tariff));
        var amount = SiteVisitPricing.CalculateRoadFee(SiteVisitPricing.MaximumDistanceKm * 1000, tariff);
        Assert.Equal(max, amount);
        Assert.Equal("9007199254740991", JsonSerializer.Serialize(amount));
        Assert.Throws<ValidationException>(() => (policy with { FirstTierVnd = max + 1, BaseVnd = max + 1 }).Validate());
        Assert.Throws<ValidationException>(() => (policy with { ExtraVndPerKm = 1 }).Validate());
        Assert.Throws<ValidationException>(() => (policy with { ExtraVndPerKm = long.MaxValue }).Validate());
    }

    [Fact]
    public void Breakdown_preserves_the_raw_distance_and_stored_price()
    {
        var breakdown = SiteVisitPricing.ExplainFee(165990m, 397970);
        Assert.NotNull(breakdown);
        Assert.Equal(65990m, breakdown.ExcessMeters);
        Assert.Equal(65.99m, breakdown.RoundedExcessKm);
        Assert.Equal(197970, breakdown.ExtraFeeVnd);
        Assert.Equal(397970, breakdown.TotalVnd);
        Assert.Null(SiteVisitPricing.ExplainFee(165990m, 397999));
    }

    private static SiteVisitPricingSettings Fixture() => new()
    {
        Offices = new() { ["OFFICE_1"] = "Trụ sở 1", ["OFFICE_2"] = "Trụ sở 2" }
    };

    [Theory]
    [InlineData("39.9", 0)]
    [InlineData("39.999", 0)]
    [InlineData("40", 100000)]
    [InlineData("40.1", 100000)]
    [InlineData("65", 100000)]
    [InlineData("65.001", 200000)]
    [InlineData("100", 200000)]
    [InlineData("100.001", 200003)]
    [InlineData("100.1", 200300)]
    [InlineData("101", 203000)]
    [InlineData("101.1", 203300)]
    [InlineData("150", 350000)]
    [InlineData("200", 500000)]
    public void Rates_use_original_km_and_inclusive_upper_bound(string text, int fee)
    {
        var km = decimal.Parse(text, CultureInfo.InvariantCulture);
        var result = new SiteVisitPricing(Fixture()).Preview("OFFICE_1", km);
        Assert.Equal("CALCULATED", result.Status);
        Assert.Equal((long?)fee, result.AmountVnd);
        Assert.Equal((long)fee, SiteVisitPricing.CalculateRoadFee(km * 1000));
        Assert.NotNull(result.PricingVersion);
    }

    [Fact]
    public void Absent_configuration_never_activates_pricing()
    {
        var pricing = new SiteVisitPricing(new SiteVisitPricingSettings());
        Assert.Equal("PRICING_NOT_CONFIGURED", pricing.Preview("OFFICE_1", 20).Status);
        Assert.Equal("PRICING_NOT_CONFIGURED", pricing.Preview("OFFICE_1", 165).Status);
    }

    [Fact]
    public void Changed_distance_invalidates_old_preview()
    {
        var before = new SiteVisitPricing(Fixture()).Preview("OFFICE_1", 41);
        var after = new SiteVisitPricing(Fixture()).Preview("OFFICE_1", 39.999m);
        Assert.NotEqual(before.PricingVersion, after.PricingVersion);
        Assert.NotEqual(before.AmountVnd, after.AmountVnd);
    }

    [Theory]
    [InlineData("150.000000000000000000000000000000001")]
    [InlineData("2e1")]
    [InlineData("20.0001")]
    public void Preview_and_submit_reject_invalid_wire_precision_before_decimal_rounding(string token)
    {
        var json = "{\"DistanceKm\":" + token + "}";
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SiteVisitPreviewRequest>(json));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SiteVisitProposeRequest>(json));
        Assert.Equal(20.01m, JsonSerializer.Deserialize<SiteVisitProposeRequest>("{\"DistanceKm\":20.01}")!.DistanceKm);
    }

    [Theory]
    [InlineData("OFFICE_1", "0")]
    [InlineData("OFFICE_1", "-0.01")]
    [InlineData("OFFICE_1", "10000000")]
    [InlineData("OFFICE_2", "149.9999")]
    [InlineData("OTHER", "2")]
    public void Invalid_input_is_rejected(string office, string text) =>
        Assert.Throws<ValidationException>(() => new SiteVisitPricing(Fixture()).Preview(office, decimal.Parse(text, CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("https://maps.app.goo.gl/Foo123")]
    [InlineData("https://maps.google.com/?q=Hanoi")]
    [InlineData("https://www.google.com.vn/maps/dir/A/B")]
    [InlineData("https://www.google.com/maps?q=garden")]
    public void Maps_accepts_reference_links(string url) => Assert.Equal(url, SiteVisitPricing.ValidateMapsUrl(url));

    [Theory]
    [InlineData("http://maps.app.goo.gl/Foo123")]
    [InlineData("https://maps.app.goo.gl.evil.org/Foo123")]
    [InlineData("https://maps.app.goo.gl@evil.org/Foo123")]
    [InlineData("https://foo@maps.app.goo.gl/Foo123")]
    [InlineData("https://maps.app.goo.gl:8080/Foo123")]
    [InlineData("https://www.google.com/url?q=https://evil.org")]
    [InlineData("https://www.google.com/mapsevil")]
    [InlineData("https://maps.google.com/url?q=https://evil.org")]
    [InlineData("https://maps.app.goo.gl/")]
    [InlineData("https://maps.app.goo.gl\\evil")]
    public void Maps_rejects_non_map_or_deceptive_links(string url) =>
        Assert.Throws<ValidationException>(() => SiteVisitPricing.ValidateMapsUrl(url));
}
