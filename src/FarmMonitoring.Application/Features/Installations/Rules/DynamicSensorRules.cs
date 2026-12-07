using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Installations;

public static class DynamicSensorRules
{
    public static string Pin(string value)
    {
        if (value == "A0") return value;
        var number = value.StartsWith("GPIO", StringComparison.Ordinal) ? value[4..] : value;
        if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var gpio) || gpio is < 0 or > 16)
            throw new ValidationException("Dùng GPIO số hoặc A0; không dùng nhãn D-pin.");
        return gpio.ToString(CultureInfo.InvariantCulture);
    }

    public static void Validate(DynamicSensorInput input, JsonElement definition, ISet<string> occupiedPins, ISet<string> channelCodes)
    {
        if (input.Pins is null || input.Channels is null || input.Configuration.ValueKind != JsonValueKind.Object ||
            input.SamplingIntervalMs is < 2000 or > 86400000)
            throw new ValidationException("Nhập cấu hình và chu kỳ lấy mẫu từ 2.000 đến 86.400.000 ms.");
        var requiredPins = definition.GetProperty("requiredPins").EnumerateArray().Select(x => x.GetString()!).ToArray();
        if (!requiredPins.ToHashSet(StringComparer.Ordinal).SetEquals(input.Pins.Keys))
            throw new ValidationException("Chân cấu hình phải khớp đầy đủ driver.");
        foreach (var name in requiredPins)
        {
            if (input.Pins[name] is null) throw new ValidationException("Thiếu chân cảm biến.");
            var normalized = Pin(input.Pins[name]);
            var allowed = definition.GetProperty("pinConstraints").GetProperty(name).EnumerateArray()
                .Select(x => Pin(x.ValueKind == JsonValueKind.String ? x.GetString()! : x.GetRawText()));
            if (!allowed.Contains(normalized, StringComparer.Ordinal) || !occupiedPins.Add(normalized))
                throw new ValidationException("Chân không tương thích hoặc bị trùng; ESP8266 chỉ có một A0.");
        }
        var measurements = definition.GetProperty("measurements").EnumerateArray()
            .Select(x => x.GetProperty("measurementCode").GetString()!).ToHashSet(StringComparer.Ordinal);
        if (!measurements.SetEquals(input.Channels.Keys)) throw new ValidationException("Cần đủ channel của driver.");
        foreach (var code in input.Channels.Values)
            if (code is null || !Regex.IsMatch(code, "^[A-Za-z][A-Za-z0-9_]{0,99}\\z") || !channelCodes.Add(code))
                throw new ValidationException("Channel code không hợp lệ hoặc trùng trong SensorNode.");
        ValidateValue(input.Configuration, definition.GetProperty("configurationSchema"));
        if (requiredPins.Length == 1 && input.Configuration.TryGetProperty("pin", out var settingPin) &&
            Pin(settingPin.ValueKind == JsonValueKind.String ? settingPin.GetString()! : settingPin.GetRawText()) != Pin(input.Pins[requiredPins[0]]))
            throw new ValidationException("Pin trong cấu hình phải trùng pin được phân công.");
        if (definition.GetProperty("driverCode").GetString() == "SOIL_MOISTURE")
        {
            var c = input.Configuration;
            int Adc(string key) => c.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number &&
                v.TryGetInt32(out var n) && n is >= 0 and <= 1023 ? n : throw new ValidationException("Thiếu hoặc sai điểm hiệu chuẩn ADC 0–1023.");
            var dry = Adc("dryAdc"); var wet = Adc("wetAdc");
            var low = Adc("disconnectedLow"); var high = Adc("disconnectedHigh");
            if (dry == wet || low >= Math.Min(dry, wet) || high <= Math.Max(dry, wet))
                throw new ValidationException("Hai điểm calibration phải khác nhau và nằm trong ngưỡng ADC hợp lệ.");
        }
    }

    public static void ValidateValue(JsonElement value, JsonElement schema, int depth = 0)
    {
        if (depth > 6) throw new ValidationException("Cấu hình quá sâu.");
        var type = schema.GetProperty("type").GetString();
        var valid = type switch
        {
            "object" => value.ValueKind == JsonValueKind.Object,
            "array" => value.ValueKind == JsonValueKind.Array,
            "string" => value.ValueKind == JsonValueKind.String,
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "integer" => value.TryNumber(out var n) && n == decimal.Truncate(n),
            "number" => value.TryNumber(out _), _ => false,
        };
        if (!valid) throw new ValidationException("Sai kiểu dữ liệu cấu hình driver.");
        if (schema.TryGetProperty("enum", out var choices) && !choices.EnumerateArray().Any(x => Canonical(x) == Canonical(value)))
            throw new ValidationException("Giá trị không thuộc lựa chọn của driver.");
        if (type == "object")
        {
            var fields = value.EnumerateObject().ToArray();
            if (fields.Length > 32 || fields.Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() != fields.Length)
                throw new ValidationException("Cấu hình có field trùng hoặc quá nhiều field.");
            schema.TryGetProperty("properties", out var properties);
            if (schema.TryGetProperty("required", out var required) && required.EnumerateArray().Any(x => !value.TryGetProperty(x.GetString()!, out _)))
                throw new ValidationException("Thiếu field cấu hình bắt buộc.");
            foreach (var field in fields)
            {
                if (properties.ValueKind != JsonValueKind.Object || !properties.TryGetProperty(field.Name, out var child))
                    throw new ValidationException("Field cấu hình chưa được driver công bố.");
                ValidateValue(field.Value, child, depth + 1);
            }
        }
        if (type is "number" or "integer")
        {
            value.TryNumber(out var n);
            if (schema.TryGetProperty("minimum", out var min) && n < min.GetDecimal() ||
                schema.TryGetProperty("maximum", out var max) && n > max.GetDecimal())
                throw new ValidationException("Giá trị nằm ngoài giới hạn driver.");
        }
        if (type == "string")
        {
            var text = value.GetString()!;
            if (text.Length > 1000 || text.Any(char.IsControl) ||
                schema.TryGetProperty("minLength", out var min) && text.EnumerateRunes().Count() < min.GetDecimal() ||
                schema.TryGetProperty("maxLength", out var max) && text.EnumerateRunes().Count() > max.GetDecimal())
                throw new ValidationException("Chuỗi cấu hình không hợp lệ.");
        }
        if (type == "array")
        {
            var count = value.GetArrayLength();
            if (count > 64 || schema.TryGetProperty("minItems", out var min) && count < min.GetDecimal() ||
                schema.TryGetProperty("maxItems", out var max) && count > max.GetDecimal())
                throw new ValidationException("Số phần tử cấu hình không hợp lệ.");
            if (!schema.TryGetProperty("items", out var item)) throw new ValidationException("Thiếu schema phần tử.");
            foreach (var child in value.EnumerateArray()) ValidateValue(child, item, depth + 1);
        }
    }

    private static bool TryNumber(this JsonElement value, out decimal result)
    {
        result = 0;
        return value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out result);
    }
    public static string Hash(string canonical) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    public static string Canonical(JsonElement value)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) Write(writer, value);
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    private static void Write(Utf8JsonWriter writer, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            writer.WriteStartObject();
            foreach (var field in value.EnumerateObject().OrderBy(x => x.Name, StringComparer.Ordinal))
            { writer.WritePropertyName(field.Name); Write(writer, field.Value); }
            writer.WriteEndObject();
        }
        else if (value.ValueKind == JsonValueKind.Array)
        { writer.WriteStartArray(); foreach (var item in value.EnumerateArray()) Write(writer, item); writer.WriteEndArray(); }
        else if (value.TryNumber(out var n)) writer.WriteRawValue(n.ToString("G29", CultureInfo.InvariantCulture));
        else value.WriteTo(writer);
    }
}
