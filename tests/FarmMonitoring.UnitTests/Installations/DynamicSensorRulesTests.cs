using System.Text.Json;
using FarmMonitoring.Application.Features.Installations;
using FluentValidation;

namespace FarmMonitoring.UnitTests;

public sealed class DynamicSensorRulesTests
{
    private static JsonElement Definition => JsonSerializer.Deserialize<JsonElement>("""
      {"driverCode":"DHT11","requiredPins":["data"],"pinConstraints":{"data":[4,5]},
      "measurements":[{"measurementCode":"TEMPERATURE"},{"measurementCode":"HUMIDITY"}],
      "configurationSchema":{"type":"object","additionalProperties":false,"properties":{
      "pin":{"type":"integer","enum":[4,5]},"enabled":{"type":"boolean"}},"required":["pin","enabled"]}}
      """);
    private static DynamicSensorInput Sensor(string pin = "GPIO4", string configuration = "{\"pin\":4,\"enabled\":true}") =>
        new(1, new() { ["data"] = pin }, new() { ["TEMPERATURE"] = "temperature", ["HUMIDITY"] = "humidity" }, 60000,
            JsonSerializer.Deserialize<JsonElement>(configuration));

    [Fact]
    public void Multi_channel_sensor_uses_one_pin_and_validated_configuration()
    {
        var pins = new HashSet<string>(); var channels = new HashSet<string>();
        DynamicSensorRules.Validate(Sensor(), Definition, pins, channels);
        Assert.Equal(["4"], pins); Assert.Equal(2, channels.Count);
    }
    [Theory]
    [InlineData("D2")]
    [InlineData("GPIO0")]
    [InlineData("A0")]
    [InlineData("17")]
    public void Invalid_or_incompatible_pins_are_rejected(string pin) =>
        Assert.Throws<ValidationException>(() => DynamicSensorRules.Validate(Sensor(pin), Definition, new HashSet<string>(), new HashSet<string>()));

    [Theory]
    [InlineData("{\"pin\":4,\"enabled\":\"true\"}")]
    [InlineData("{\"pin\":4}")]
    [InlineData("{\"pin\":4,\"enabled\":true,\"extra\":0}")]
    [InlineData("{\"pin\":5,\"enabled\":true}")]
    [InlineData("{\"pin\":4,\"pin\":5,\"enabled\":true}")]
    public void Schema_and_pin_consistency_are_checked(string config) =>
        Assert.Throws<ValidationException>(() => DynamicSensorRules.Validate(Sensor(configuration: config), Definition, new HashSet<string>(), new HashSet<string>()));

    [Fact]
    public void Aliases_cannot_claim_the_same_physical_pin_twice()
    {
        var pins = new HashSet<string>();
        DynamicSensorRules.Validate(Sensor(), Definition, pins, new HashSet<string>());
        Assert.Throws<ValidationException>(() => DynamicSensorRules.Validate(Sensor("4"), Definition, pins, new HashSet<string>()));
    }
    [Theory]
    [InlineData(0)] [InlineData(1999)] [InlineData(86400001)]
    public void Sampling_interval_has_explicit_millisecond_bounds(int interval) =>
        Assert.Throws<ValidationException>(() => DynamicSensorRules.Validate(Sensor() with { SamplingIntervalMs = interval }, Definition, new HashSet<string>(), new HashSet<string>()));

    [Fact]
    public void Channel_duplicates_and_missing_measurements_are_rejected()
    {
        var s = Sensor(); s.Channels["HUMIDITY"] = "temperature";
        Assert.Throws<ValidationException>(() => DynamicSensorRules.Validate(s, Definition, new HashSet<string>(), new HashSet<string>()));
        s.Channels.Remove("HUMIDITY");
        Assert.Throws<ValidationException>(() => DynamicSensorRules.Validate(s, Definition, new HashSet<string>(), new HashSet<string>()));
    }
    [Fact]
    public void Canonical_hash_ignores_object_order_and_equivalent_decimal_spelling()
    {
        var a = DynamicSensorRules.Canonical(JsonSerializer.Deserialize<JsonElement>("{\"b\":2,\"a\":1.00}"));
        var b = DynamicSensorRules.Canonical(JsonSerializer.Deserialize<JsonElement>("{\"a\":1,\"b\":2}"));
        Assert.Equal(a, b); Assert.Equal(DynamicSensorRules.Hash(a), DynamicSensorRules.Hash(b));
    }
    [Fact]
    public void Channel_code_cannot_end_in_a_newline()
    {
        var sensor = Sensor() with { Channels = new() { ["TEMPERATURE"] = "temperature\n", ["HUMIDITY"] = "humidity" } };
        Assert.Throws<ValidationException>(() => DynamicSensorRules.Validate(sensor, Definition, new HashSet<string>(), new HashSet<string>()));
    }
    [Fact]
    public void Analog_A0_cannot_be_shared_and_calibration_must_be_distinct_inside_rails()
    {
        var d = JsonSerializer.Deserialize<JsonElement>("""
        {"driverCode":"SOIL_MOISTURE","requiredPins":["adc"],"pinConstraints":{"adc":["A0"]},
        "measurements":[{"measurementCode":"SOIL_MOISTURE"}],"configurationSchema":{"type":"object","properties":{
        "pin":{"type":"string","enum":["A0"]},"dryAdc":{"type":"integer","minimum":0,"maximum":1023},
        "wetAdc":{"type":"integer","minimum":0,"maximum":1023},"disconnectedLow":{"type":"integer","minimum":0,"maximum":1023},
        "disconnectedHigh":{"type":"integer","minimum":0,"maximum":1023}},"required":["pin","dryAdc","wetAdc","disconnectedLow","disconnectedHigh"]}}
        """);
        var s = new DynamicSensorInput(2, new() { ["adc"] = "A0" }, new() { ["SOIL_MOISTURE"] = "soilMoisture" }, 60000,
            JsonSerializer.Deserialize<JsonElement>("""{"pin":"A0","dryAdc":800,"wetAdc":350,"disconnectedLow":2,"disconnectedHigh":1021}"""));
        var pins = new HashSet<string>();
        var channels = new HashSet<string>();
        DynamicSensorRules.Validate(Sensor(), Definition, pins, channels);
        DynamicSensorRules.Validate(s, d, pins, channels);
        Assert.Equal(2, pins.Count); Assert.Equal(3, channels.Count);
        Assert.Throws<ValidationException>(() => DynamicSensorRules.Validate(s, d, pins, new HashSet<string>()));
        foreach (var config in new[] {
            """{"pin":"A0","dryAdc":350,"wetAdc":350,"disconnectedLow":2,"disconnectedHigh":1021}""",
            """{"pin":"A0","dryAdc":1021,"wetAdc":350,"disconnectedLow":2,"disconnectedHigh":1021}""" })
            Assert.Throws<ValidationException>(() => DynamicSensorRules.Validate(s with { Configuration = JsonSerializer.Deserialize<JsonElement>(config) }, d, new HashSet<string>(), new HashSet<string>()));
    }
}
