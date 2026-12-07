using System.Text.Json;
using System.Text.Json.Nodes;
using FarmMonitoring.Application.Features.DeviceIntegration.DriverCatalog;
using FluentValidation;

namespace FarmMonitoring.UnitTests;

public sealed class DriverCatalogTests
{
    private const string Manifest = """
    {"schemaVersion":1,"boardType":"ESP8266","firmwareVersion":"1.1.0","drivers":[
      {"driverCode":"DHT11","driverVersion":"1.0.0","displayName":"DHT11","interfaceType":"DIGITAL",
       "supportedBoardTypes":["ESP8266"],"measurements":[{"measurementCode":"TEMPERATURE","defaultChannelCode":"temperature","unit":"°C"}],
       "requiredPins":["data"],"pinConstraints":{"data":[4,5]},
       "configurationSchema":{"type":"object","additionalProperties":false,"properties":{"pin":{"type":"integer","enum":[4,5],"default":4}},"required":["pin"]}}
    ]}
    """;
    [Fact]
    public void Hash_ignores_health_and_json_property_order_but_detects_capability_changes()
    {
        var one = DriverManifestRules.Parse(JsonDocument.Parse(Manifest).RootElement);
        var dynamic = Manifest.Replace("\"driverCode\":\"DHT11\"", "\"health\":{\"status\":\"READY\",\"errorCode\":null},\"configured\":true,\"driverCode\":\"DHT11\"");
        Assert.Equal(one.Hash, DriverManifestRules.Parse(JsonDocument.Parse(dynamic).RootElement).Hash);
        var reordered = Manifest.Replace("\"schemaVersion\":1,\"boardType\":\"ESP8266\"", "\"boardType\":\"ESP8266\",\"schemaVersion\":1");
        Assert.Equal(one.Hash, DriverManifestRules.Parse(JsonDocument.Parse(reordered).RootElement).Hash);
        Assert.NotEqual(one.Hash, DriverManifestRules.Parse(JsonDocument.Parse(Manifest.Replace("°C", "C")).RootElement).Hash);
        Assert.Equal(64, one.Hash.Length);
    }
    [Theory]
    [InlineData("\"schemaVersion\":1", "\"schemaVersion\":2")]
    [InlineData("\"firmwareVersion\":\"1.1.0\"", "\"firmwareVersion\":\"01.1.0\"")]
    [InlineData("\"boardType\":\"ESP8266\"", "\"boardType\":\"OTHER\"")]
    [InlineData("\"interfaceType\":\"DIGITAL\"", "\"interfaceType\":\"\"")]
    [InlineData("\"required\":[\"pin\"]", "\"required\":[\"missing\"]")]
    [InlineData("\"type\":\"integer\"", "\"type\":\"executable\"")]
    [InlineData("\"default\":4", "\"$ref\":\"https://example.com/schema\"")]
    [InlineData("\"default\":4", "\"default\":\"four\"")]
    [InlineData("\"default\":4", "\"default\":6")]
    [InlineData("\"schemaVersion\":1", "\"schemaVersion\":\"1\"")]
    public void Invalid_metadata_or_unsafe_schema_is_rejected(string from, string to) =>
        Assert.Throws<ValidationException>(() => DriverManifestRules.Parse(JsonDocument.Parse(Manifest.Replace(from, to)).RootElement));
    [Fact]
    public void Duplicate_properties_and_driver_codes_are_rejected()
    {
        Assert.Throws<ValidationException>(() => DriverManifestRules.Parse(JsonDocument.Parse(Manifest.Replace("\"schemaVersion\":1", "\"schemaVersion\":1,\"schemaVersion\":1")).RootElement));
        var root = JsonDocument.Parse(Manifest).RootElement;
        var driver = root.GetProperty("drivers")[0].GetRawText();
        Assert.Throws<ValidationException>(() => DriverManifestRules.Parse(JsonDocument.Parse(Manifest.Replace(driver, driver + "," + driver)).RootElement));
    }
    [Fact]
    public void Versions_compare_numerically_and_reject_unbounded_inputs()
    {
        Assert.True(DriverManifestRules.Version("1.10.0") > DriverManifestRules.Version("1.9.0"));
        Assert.Throws<ValidationException>(() => DriverManifestRules.Version("1.0.0-beta"));
        Assert.Throws<ValidationException>(() => DriverManifestRules.Parse(JsonDocument.Parse(Manifest.Replace("DHT11", new string('X', 70000))).RootElement));
    }
    [Theory]
    [InlineData("{\"type\":\"object\",\"properties\":{\"pin\":{\"type\":\"string\",\"minLength\":3,\"default\":\"x\"}}}")]
    [InlineData("{\"type\":\"object\",\"properties\":{\"pin\":{\"type\":\"integer\"}},\"required\":[\"pin\"],\"default\":{}}")]
    [InlineData("{\"type\":\"object\",\"properties\":{\"pins\":{\"type\":\"array\",\"minItems\":2,\"items\":{\"type\":\"integer\"},\"default\":[4]}}}")]
    [InlineData("{\"type\":\"object\",\"properties\":{\"pins\":{\"type\":\"array\",\"items\":{\"type\":\"integer\"},\"default\":[\"four\"]}}}")]
    [InlineData("{\"type\":\"object\",\"additionalProperties\":false,\"default\":{\"unexpected\":4}}")]
    [InlineData("{\"type\":\"object\",\"properties\":{\"pin\":{\"type\":\"string\",\"default\":\"\\u0000\"}}}")]
    [InlineData("{\"type\":\"object\",\"properties\":{\"pin\":{\"type\":\"string\",\"enum\":[\"\\u0000\"]}}}")]
    public void Defaults_must_obey_supported_schema_and_jsonb_safe_text(string schema)
    {
        var manifest = JsonNode.Parse(Manifest)!;
        manifest["drivers"]![0]!["configurationSchema"] = JsonNode.Parse(schema);
        Assert.Throws<ValidationException>(() => DriverManifestRules.Parse(JsonSerializer.SerializeToElement(manifest)));
    }
}
