using System.Text.Json;
using FarmMonitoring.Application.Features.Installations;
using FluentValidation;

namespace FarmMonitoring.UnitTests;

public sealed class AutomaticWiringTests
{
    private static JsonElement Definition(string code) => JsonDocument.Parse(File.ReadAllText(Path.Combine(
        AppContext.BaseDirectory, "../../../../FarmMonitoring.IntegrationTests/Fixtures/esp8266-driver-manifest.json")))
        .RootElement.GetProperty("drivers").EnumerateArray().Single(x => x.GetProperty("driverCode").GetString() == code);

    [Theory]
    [InlineData("DHT11", "GPIO5", "5")]
    [InlineData("DHT11", "GPIO4", "4")]
    [InlineData("SOIL_MOISTURE", "A0", "A0")]
    public void Builds_deterministic_configuration_from_real_manifest(string code, string pin, string expected)
    {
        var definition = Definition(code);
        var wire = new FieldWiring(23, 42, pin);
        var input = AutomaticWiring.Sensor(wire, definition);
        DynamicSensorRules.Validate(input, definition, new HashSet<string>(), new HashSet<string>());
        Assert.Equal(expected, input.Pins.Values.Single());
        Assert.Equal(expected, input.Configuration.GetProperty("pin").ToString());
        Assert.Equal(JsonSerializer.Serialize(input), JsonSerializer.Serialize(AutomaticWiring.Sensor(wire, definition)));
        Assert.All(input.Channels.Values, channel => Assert.StartsWith("s42_", channel));
    }

    [Fact]
    public void Two_DHT11s_and_soil_use_five_distinct_channels_on_one_node()
    {
        var pins = new HashSet<string>();
        var channels = new HashSet<string>();
        foreach (var (serial, code, pin) in new[] { (11, "DHT11", "GPIO5"), (12, "DHT11", "GPIO4"), (13, "SOIL_MOISTURE", "A0") })
        {
            var definition = Definition(code);
            var input = AutomaticWiring.Sensor(new(5, serial, pin), definition);
            DynamicSensorRules.Validate(input, definition, pins, channels);
            Assert.All(input.Channels.Values, c => Assert.StartsWith($"s{serial}_", c));
        }
        Assert.Equal(3, pins.Count);
        Assert.Equal(5, channels.Count);
    }

    [Fact]
    public void Installed_gateway_requires_the_exact_set_of_serials_and_pins()
    {
        FieldClusterSensor Sensor(int id, string pin) => new(id, id, $"S{id}", null, "DHT11", 1, 2, [], pin);
        var cluster = new FieldClusterConfiguration(1, 2, 3, 4, "Pi", 5, "ESP", null, "node", 1, 2, true,
            [Sensor(11, "GPIO5"), Sensor(12, "GPIO4")]);
        FieldWiring[] rows = [new(5, 12, "GPIO4"), new(5, 11, "GPIO5"), new(6, 13, "GPIO4")];
        Assert.True(AutomaticWiring.Matches(cluster, rows));
        Assert.False(AutomaticWiring.Matches(cluster, [rows[0], new(6, 11, "GPIO5")]));
        Assert.False(AutomaticWiring.Matches(cluster, [rows[0], new(5, 11, "GPIO12")]));
        Assert.False(AutomaticWiring.Matches(cluster, [rows[0], new(5, 14, "GPIO5")]));
    }

    [Fact]
    public void Receipt_payload_must_match_the_wiring_intent()
    {
        var desired = AutomaticWiring.Sensor(new(5, 11, "GPIO5"), Definition("DHT11"));
        var sensor = new DynamicSensorSnapshot(11, 9, "S11", 7, "DHT11", "1.0.0", desired.Pins,
            desired.Channels, desired.SamplingIntervalMs, desired.Configuration);
        var payload = new DynamicSensorPayload(1, 1, 2, 8, "ESP", 9, "node", "ESP8266", "1.1.0", "manifest", [sensor], 2);
        Assert.True(AutomaticWiring.SameIntent([desired], payload));
        Assert.False(AutomaticWiring.SameIntent([desired with { SerialId = 12 }], payload));
        Assert.False(AutomaticWiring.SameIntent([desired with { Pins = new() { ["data"] = "4" } }], payload));
        Assert.False(AutomaticWiring.SameIntent([desired with { Channels = new() }], payload));
    }

    [Fact]
    public void Rejects_conflicts_and_incompatible_pins_on_the_same_gateway()
    {
        var pins = new HashSet<string>();
        var channels = new HashSet<string>();
        var def = Definition("DHT11");
        void Add(int id, string pin) => DynamicSensorRules.Validate(AutomaticWiring.Sensor(new(1, id, pin), def), def, pins, channels);
        Add(1, "GPIO5");
        Add(2, "GPIO4");
        Assert.Throws<ValidationException>(() => Add(3, "GPIO5"));
        Assert.Throws<ValidationException>(() => Add(3, "A0"));
    }
}
