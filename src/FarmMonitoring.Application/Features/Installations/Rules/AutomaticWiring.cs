using System.Text.Json;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Installations;

public static class AutomaticWiring
{
    public static DynamicSensorInput Sensor(FieldWiring wire, JsonElement definition)
    {
        var required = definition.GetProperty("requiredPins");
        if (required.GetArrayLength() != 1)
            throw new ValidationException("Driver nhiều chân cần được bộ phận kỹ thuật cấu hình.");
        var pin = DynamicSensorRules.Pin(wire.Pin);
        var schema = definition.GetProperty("configurationSchema");
        var settings = Defaults(schema);
        if (schema.TryGetProperty("properties", out var fields) && fields.TryGetProperty("pin", out var field))
        {
            if (field.GetProperty("type").GetString() == "string") settings["pin"] = pin;
            else if (int.TryParse(pin, out var gpio)) settings["pin"] = gpio;
            else throw new ValidationException("Kiểu dữ liệu chân A0 không khớp driver.");
        }
        var channels = definition.GetProperty("measurements").EnumerateArray().ToDictionary(
            m => m.GetProperty("measurementCode").GetString()!,
            m => $"s{wire.SensorSerialId}_{m.GetProperty("defaultChannelCode").GetString()}");
        return new(wire.SensorSerialId, new() { [required[0].GetString()!] = pin }, channels, 60000,
            JsonSerializer.SerializeToElement(settings));
    }

    private static Dictionary<string, object> Defaults(JsonElement schema)
    {
        var result = new Dictionary<string, object>();
        if (!schema.TryGetProperty("properties", out var fields)) return result;
        foreach (var field in fields.EnumerateObject())
        {
            if (field.Value.TryGetProperty("default", out var value)) result[field.Name] = value;
            else if (field.Name != "pin" && schema.TryGetProperty("required", out var required) &&
                required.EnumerateArray().Any(x => x.GetString() == field.Name))
            {
                if (field.Name == "enabled" && field.Value.GetProperty("type").GetString() == "boolean") result[field.Name] = true;
                else if (field.Value.GetProperty("type").GetString() == "object") result[field.Name] = Defaults(field.Value);
                else throw new ValidationException($"Driver thiếu giá trị mặc định cho {field.Name}. Liên hệ quản trị viên.");
            }
        }
        return result;
    }

    public static bool SameIntent(DynamicSensorInput[] desired, DynamicSensorPayload payload)
    {
        var actual = payload.Sensors.OrderBy(s => s.SerialId).Select(s =>
            new DynamicSensorInput(s.SerialId, s.Pins, s.Channels, s.SamplingIntervalMs, s.Configuration));
        var expected = desired.OrderBy(s => s.SerialId).Select(s => s with
            { Pins = s.Pins.ToDictionary(p => p.Key, p => DynamicSensorRules.Pin(p.Value)) });
        return DynamicSensorRules.Canonical(JsonSerializer.SerializeToElement(actual)) ==
            DynamicSensorRules.Canonical(JsonSerializer.SerializeToElement(expected));
    }

    public static bool Matches(FieldClusterConfiguration cluster, IEnumerable<FieldWiring> wiring) =>
        cluster.Sensors.Select(s => (s.SerialId, s.SignalPin)).OrderBy(x => x.SerialId)
            .SequenceEqual(wiring.Where(w => w.GatewaySerialId == cluster.SensorGatewaySerialId)
                .Select(w => (w.SensorSerialId, (string?)w.Pin)).OrderBy(x => x.SensorSerialId));
}
