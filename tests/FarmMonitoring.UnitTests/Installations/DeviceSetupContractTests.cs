using System.Text.Json;
using FarmMonitoring.Application.Features.Installations;

namespace FarmMonitoring.UnitTests;

public sealed class DeviceSetupContractTests
{
    [Theory]
    [InlineData("air_temperature", "TEMPERATURE")]
    [InlineData("air_humidity", "HUMIDITY")]
    [InlineData("soil_moisture", "SOIL_MOISTURE")]
    [InlineData("CUSTOM", "CUSTOM")]
    public void Measurement_aliases_preserve_manifest_identity(string input, string expected) =>
        Assert.Equal(expected, DeviceSetupRules.Measurement(input));

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    [Fact]
    public void Existing_cluster_payload_omits_setup_intent_and_keeps_legacy_hash_input()
    {
        var legacy = new FieldClusterConfiguration(1, 2, 3, 4, "PI-4", 5, "SG-5", null, "NODE-6", 1, 2, true, [], "BOARD");
        var encoded = JsonSerializer.Serialize(legacy, Json);
        Assert.DoesNotContain("setupSensors", encoded);
        var restored = JsonSerializer.Deserialize<FieldClusterConfiguration>(encoded, Json)!;
        Assert.Null(restored.SetupSensors);
        Assert.Equal(DynamicSensorRules.Hash(encoded), DynamicSensorRules.Hash(JsonSerializer.Serialize(restored, Json)));
    }

    [Fact]
    public void Setup_intent_retains_exact_serial_pin_and_driver_parameters_across_json_restart()
    {
        var sensor = new DynamicSensorInput(19, new() { ["data"] = "5" }, new() { ["TEMPERATURE"] = "s19_temperature" },
            60000, JsonSerializer.Deserialize<JsonElement>("{\"enabled\":true,\"pin\":5}"));
        var source = new FieldClusterConfiguration(1, 2, 3, 4, "PI-4", 5, "SG-5", null, "NODE-6", 1, 2, true, [], "BOARD", [sensor]);
        var restored = JsonSerializer.Deserialize<FieldClusterConfiguration>(JsonSerializer.Serialize(source, Json), Json)!;
        Assert.Equal(19, Assert.Single(restored.SetupSensors!).SerialId);
        Assert.Equal("5", restored.SetupSensors![0].Pins["data"]);
        Assert.Equal(5, restored.SetupSensors[0].Configuration.GetProperty("pin").GetInt32());
        Assert.Equal("NODE-6", restored.NodeCode);
    }
}
