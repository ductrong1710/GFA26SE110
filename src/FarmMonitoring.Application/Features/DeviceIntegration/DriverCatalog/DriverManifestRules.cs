using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentValidation;
using FluentValidation.Results;

namespace FarmMonitoring.Application.Features.DeviceIntegration.DriverCatalog;

public static class DriverManifestRules
{
    public const int MaxPayloadBytes = 65536;
    private static readonly Regex CodePattern = new("^[A-Z][A-Z0-9_]{0,63}$", RegexOptions.CultureInvariant);
    private static readonly Regex VersionPattern = new("^(0|[1-9][0-9]{0,5})\\.(0|[1-9][0-9]{0,5})\\.(0|[1-9][0-9]{0,5})$", RegexOptions.CultureInvariant);
    public static System.Version Version(string? value)
    {
        Require(value is not null && VersionPattern.IsMatch(value), "Version must be numeric major.minor.patch (0..999999 each), without leading zeroes.");
        return System.Version.Parse(value!);
    }
    public static string Code(string? value)
    {
        Require(value is not null && CodePattern.IsMatch(value), "Invalid board, driver or measurement code.");
        return value!;
    }
    public static string Text(string? value, int max)
    {
        Require(!string.IsNullOrWhiteSpace(value) && value.Length <= max && !value.Any(char.IsControl), "Missing, oversized or invalid text.");
        return value!;
    }
    public static ParsedManifest Parse(JsonElement root)
    {
        Require(root.ValueKind == JsonValueKind.Object, "Manifest must be an object.");
        Require(Encoding.UTF8.GetByteCount(root.GetRawText()) <= MaxPayloadBytes, "Manifest exceeds 64 KiB.");
        CheckTree(root, 0);
        Keys(root, "schemaVersion", "boardType", "firmwareVersion", "drivers", "demoMode", "success");
        var schemaValue = Get(root, "schemaVersion");
        Require(schemaValue.ValueKind == JsonValueKind.Number && schemaValue.TryGetInt32(out var schema) && schema == 1, "Unsupported manifest schemaVersion.");
        var board = Code(String(root, "boardType", 64));
        var firmware = String(root, "firmwareVersion", 32); Version(firmware);
        var demo = false;
        if (root.TryGetProperty("demoMode", out var mode)) { Require(mode.ValueKind is JsonValueKind.True or JsonValueKind.False, "demoMode must be boolean."); demo = mode.GetBoolean(); }
        if (root.TryGetProperty("success", out var success)) Require(success.ValueKind == JsonValueKind.True, "Node manifest response was not successful.");
        var input = Get(root, "drivers"); Array(input, 1, 32);
        var drivers = new List<ParsedDriver>();
        foreach (var item in input.EnumerateArray())
        {
            Keys(item, "driverCode", "driverVersion", "displayName", "interfaceType", "supportedBoardTypes", "measurements", "requiredPins", "pinConstraints", "configurationSchema", "configured", "health");
            var code = Code(String(item, "driverCode", 64));
            var version = String(item, "driverVersion", 32); Version(version);
            var name = String(item, "displayName", 150); var type = Code(String(item, "interfaceType", 32));
            var boards = Get(item, "supportedBoardTypes"); StringArray(boards, 1, 16, true);
            Require(boards.EnumerateArray().Any(x => x.GetString() == board), "Driver does not support manifest boardType.");
            var measurements = Get(item, "measurements"); Array(measurements, 1, 16);
            var codes = new HashSet<string>(); var channels = new HashSet<string>();
            foreach (var measurement in measurements.EnumerateArray())
            {
                Keys(measurement, "measurementCode", "defaultChannelCode", "unit");
                Require(codes.Add(Code(String(measurement, "measurementCode", 64))), "Duplicate measurementCode.");
                var channel = String(measurement, "defaultChannelCode", 100);
                Require(Regex.IsMatch(channel, "^[A-Za-z][A-Za-z0-9_]{0,99}$") && channels.Add(channel), "Invalid or duplicate channel code.");
                String(measurement, "unit", 32);
            }
            var pins = Get(item, "requiredPins"); StringArray(pins, 0, 16, false);
            var constraints = Get(item, "pinConstraints"); Require(constraints.ValueKind == JsonValueKind.Object, "pinConstraints must be an object.");
            var pinNames = pins.EnumerateArray().Select(x => x.GetString()!).ToHashSet(StringComparer.Ordinal);
            Require(constraints.EnumerateObject().Select(x => x.Name).ToHashSet(StringComparer.Ordinal).SetEquals(pinNames), "Pin constraints must cover exactly requiredPins.");
            foreach (var pin in constraints.EnumerateObject())
            {
                Array(pin.Value, 1, 64);
                var unique = new HashSet<string>();
                foreach (var value in pin.Value.EnumerateArray())
                {
                    Require(value.ValueKind == JsonValueKind.String || (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number is >= 0 and <= 65535), "Invalid pin constraint.");
                    if (value.ValueKind == JsonValueKind.String) Text(value.GetString(), 32);
                    Require(unique.Add(value.GetRawText()), "Duplicate allowed pin.");
                }
            }
            var config = Get(item, "configurationSchema"); ValidateSchema(config, 0);
            Require(Get(config, "type").GetString() == "object", "Configuration schema root must be object.");
            if (item.TryGetProperty("configured", out var configured)) Require(configured.ValueKind is JsonValueKind.True or JsonValueKind.False, "configured must be boolean.");
            if (item.TryGetProperty("health", out var health))
            {
                Keys(health, "status", "errorCode"); String(health, "status", 64);
                if (health.TryGetProperty("errorCode", out var error) && error.ValueKind != JsonValueKind.Null) { Require(error.ValueKind == JsonValueKind.String, "Invalid health error."); Text(error.GetString(), 64); }
            }
            var definition = Canonical(item, skipRuntime: true);
            Require(drivers.All(x => x.Code != code), "Duplicate driverCode.");
            drivers.Add(new(code, version, name, type, definition));
        }
        // Order of drivers is not a release change. Nested arrays retain meaningful order.
        var normalized = JsonSerializer.SerializeToElement(new { schemaVersion = 1, boardType = board, firmwareVersion = firmware,
            drivers = drivers.OrderBy(x => x.Code, StringComparer.Ordinal).Select(x => JsonSerializer.Deserialize<JsonElement>(x.Json)).ToArray() });
        var json = Canonical(normalized);
        return new(board, firmware, json, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant(), demo, drivers);
    }
    private static void ValidateSchema(JsonElement schema, int depth)
    {
        Require(depth <= 6, "Configuration schema nesting too deep.");
        Keys(schema, "type", "properties", "required", "additionalProperties", "items", "enum", "default", "description", "minimum", "maximum", "minLength", "maxLength", "minItems", "maxItems");
        var type = String(schema, "type", 16);
        Require(type is "object" or "array" or "string" or "integer" or "number" or "boolean", "Unsupported schema type.");
        if (schema.TryGetProperty("description", out var description)) { Require(description.ValueKind == JsonValueKind.String, "Invalid description."); Text(description.GetString(), 1000); }
        if (schema.TryGetProperty("properties", out var properties))
        {
            Require(type == "object" && properties.ValueKind == JsonValueKind.Object && properties.EnumerateObject().Count() <= 32, "Invalid schema properties.");
            foreach (var property in properties.EnumerateObject()) { Text(property.Name, 64); ValidateSchema(property.Value, depth + 1); }
        }
        if (schema.TryGetProperty("required", out var required))
        {
            StringArray(required, 0, 32, false);
            Require(type == "object" && schema.TryGetProperty("properties", out var props) && required.EnumerateArray().All(x => props.TryGetProperty(x.GetString()!, out _)), "Required property missing from schema.");
        }
        if (schema.TryGetProperty("additionalProperties", out var additional)) Require(type == "object" && additional.ValueKind is JsonValueKind.True or JsonValueKind.False, "additionalProperties must be boolean.");
        if (schema.TryGetProperty("items", out var items)) { Require(type == "array", "items requires array type."); ValidateSchema(items, depth + 1); }
        if (schema.TryGetProperty("enum", out var choices))
        {
            Array(choices, 1, 64);
            Require(choices.EnumerateArray().All(x => MatchesType(x, type)) && choices.EnumerateArray().Select(x => x.GetRawText()).Distinct().Count() == choices.GetArrayLength(), "Invalid enum.");
        }
        foreach (var key in new[] { "minimum", "maximum", "minLength", "maxLength", "minItems", "maxItems" })
            if (schema.TryGetProperty(key, out var bound)) Require(bound.ValueKind == JsonValueKind.Number && bound.TryGetDecimal(out var value) &&
                (key is "minimum" or "maximum" ? type is "integer" or "number" : value >= 0 && decimal.Truncate(value) == value && (key.EndsWith("Length", StringComparison.Ordinal) ? type == "string" : type == "array")), "Invalid schema bound.");
        foreach (var pair in new[] { ("minimum", "maximum"), ("minLength", "maxLength"), ("minItems", "maxItems") })
            if (schema.TryGetProperty(pair.Item1, out var min) && schema.TryGetProperty(pair.Item2, out var max)) Require(min.GetDecimal() <= max.GetDecimal(), "Inverted schema bounds.");
        if (schema.TryGetProperty("default", out var fallback))
            ValidateValue(schema, fallback);
    }
    private static void ValidateValue(JsonElement schema, JsonElement value)
    {
        var type = schema.GetProperty("type").GetString()!;
        Require(MatchesType(value, type), "Default does not match schema type.");
        if (schema.TryGetProperty("enum", out var allowed))
            Require(allowed.EnumerateArray().Any(x => JsonElement.DeepEquals(x, value)), "Default not in enum.");
        if (type is "integer" or "number")
        {
            if (schema.TryGetProperty("minimum", out var min)) Require(value.GetDecimal() >= min.GetDecimal(), "Default below minimum.");
            if (schema.TryGetProperty("maximum", out var max)) Require(value.GetDecimal() <= max.GetDecimal(), "Default above maximum.");
        }
        if (type is "string" or "array")
        {
            var length = type == "string" ? value.GetString()!.EnumerateRunes().Count() : value.GetArrayLength();
            if (schema.TryGetProperty(type == "string" ? "minLength" : "minItems", out var min)) Require(length >= min.GetDecimal(), "Default too short.");
            if (schema.TryGetProperty(type == "string" ? "maxLength" : "maxItems", out var max)) Require(length <= max.GetDecimal(), "Default too long.");
        }
        if (type == "array" && schema.TryGetProperty("items", out var items))
            foreach (var item in value.EnumerateArray()) ValidateValue(items, item);
        if (type == "object")
        {
            if (schema.TryGetProperty("required", out var required))
                foreach (var key in required.EnumerateArray()) Require(value.TryGetProperty(key.GetString()!, out _), "Default missing required property.");
            foreach (var property in value.EnumerateObject())
            {
                if (schema.TryGetProperty("properties", out var properties) && properties.TryGetProperty(property.Name, out var definition)) ValidateValue(definition, property.Value);
                else Require(!schema.TryGetProperty("additionalProperties", out var additional) || additional.GetBoolean(), "Unexpected property in default.");
            }
        }
    }
    private static bool MatchesType(JsonElement value, string type) => type switch
    {
        "string" => value.ValueKind == JsonValueKind.String,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var n) && decimal.Truncate(n) == n,
        "number" => value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out _),
        _ => false
    };
    private static void CheckTree(JsonElement item, int depth)
    {
        Require(depth <= 16, "Manifest nesting too deep.");
        if (item.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>();
            foreach (var p in item.EnumerateObject()) { Require(!p.Name.Contains('\0'), "NUL is not allowed in JSON text."); Require(names.Add(p.Name), "Duplicate JSON property."); CheckTree(p.Value, depth + 1); }
        }
        if (item.ValueKind == JsonValueKind.Array) foreach (var value in item.EnumerateArray()) CheckTree(value, depth + 1);
        if (item.ValueKind == JsonValueKind.String) Require(!item.GetString()!.Contains('\0'), "NUL is not allowed in JSON text.");
    }
    private static void Keys(JsonElement value, params string[] allowed)
    {
        Require(value.ValueKind == JsonValueKind.Object, "Expected object.");
        Require(value.EnumerateObject().All(x => allowed.Contains(x.Name, StringComparer.Ordinal)), "Unknown or unsafe metadata/schema property.");
    }
    private static JsonElement Get(JsonElement value, string key)
    {
        Require(value.TryGetProperty(key, out var property), "Missing " + key + "."); return property;
    }
    private static string String(JsonElement value, string key, int max)
    {
        var property = Get(value, key); Require(property.ValueKind == JsonValueKind.String, key + " must be text."); return Text(property.GetString(), max);
    }
    private static void Array(JsonElement value, int min, int max) => Require(value.ValueKind == JsonValueKind.Array && value.GetArrayLength() >= min && value.GetArrayLength() <= max, "Invalid array size.");
    private static void StringArray(JsonElement value, int min, int max, bool codes)
    {
        Array(value, min, max); var seen = new HashSet<string>();
        foreach (var item in value.EnumerateArray()) { Require(item.ValueKind == JsonValueKind.String, "Expected text array."); var text = Text(item.GetString(), 64); if (codes) Code(text); Require(seen.Add(text), "Duplicate array entry."); }
    }
    private static string Canonical(JsonElement value, bool skipRuntime = false)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) Write(writer, value, skipRuntime);
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    private static void Write(Utf8JsonWriter writer, JsonElement value, bool skipRuntime = false)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            writer.WriteStartObject();
            foreach (var property in value.EnumerateObject().OrderBy(x => x.Name, StringComparer.Ordinal))
            {
                if (skipRuntime && property.Name is "health" or "configured") continue;
                writer.WritePropertyName(property.Name); Write(writer, property.Value);
            }
            writer.WriteEndObject();
        }
        else if (value.ValueKind == JsonValueKind.Array) { writer.WriteStartArray(); foreach (var item in value.EnumerateArray()) Write(writer, item); writer.WriteEndArray(); }
        else if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number)) writer.WriteRawValue(number.ToString("G29", CultureInfo.InvariantCulture));
        else value.WriteTo(writer);
    }
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new ValidationException([new ValidationFailure("manifest", message)]);
    }
}
