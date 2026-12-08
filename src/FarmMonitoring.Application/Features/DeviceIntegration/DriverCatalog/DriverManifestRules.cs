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
        Require(value is not null && VersionPattern.IsMatch(value), "Phiên bản phải gồm ba số ngăn cách bằng dấu chấm, mỗi số từ 0 đến 999999, không có số 0 thừa ở đầu.");
        return System.Version.Parse(value!);
    }
    public static string Code(string? value)
    {
        Require(value is not null && CodePattern.IsMatch(value), "Mã bo mạch, trình điều khiển hoặc đại lượng đo không hợp lệ.");
        return value!;
    }
    public static string Text(string? value, int max)
    {
        Require(!string.IsNullOrWhiteSpace(value) && value.Length <= max && !value.Any(char.IsControl), "Văn bản bị thiếu, quá dài hoặc không hợp lệ.");
        return value!;
    }
    public static ParsedManifest Parse(JsonElement root)
    {
        Require(root.ValueKind == JsonValueKind.Object, "Bản mô tả phải là một đối tượng.");
        Require(Encoding.UTF8.GetByteCount(root.GetRawText()) <= MaxPayloadBytes, "Bản mô tả vượt quá 64 KiB.");
        CheckTree(root, 0);
        Keys(root, "schemaVersion", "boardType", "firmwareVersion", "drivers", "demoMode", "success");
        var schemaValue = Get(root, "schemaVersion");
        Require(schemaValue.ValueKind == JsonValueKind.Number && schemaValue.TryGetInt32(out var schema) && schema == 1, "Phiên bản cấu trúc bản mô tả không được hỗ trợ.");
        var board = Code(String(root, "boardType", 64));
        var firmware = String(root, "firmwareVersion", 32); Version(firmware);
        var demo = false;
        if (root.TryGetProperty("demoMode", out var mode)) { Require(mode.ValueKind is JsonValueKind.True or JsonValueKind.False, "Trường demoMode phải mang giá trị true hoặc false."); demo = mode.GetBoolean(); }
        if (root.TryGetProperty("success", out var success)) Require(success.ValueKind == JsonValueKind.True, "Thiết bị không trả về bản mô tả thành công.");
        var input = Get(root, "drivers"); Array(input, 1, 32);
        var drivers = new List<ParsedDriver>();
        foreach (var item in input.EnumerateArray())
        {
            Keys(item, "driverCode", "driverVersion", "displayName", "interfaceType", "supportedBoardTypes", "measurements", "requiredPins", "pinConstraints", "configurationSchema", "configured", "health");
            var code = Code(String(item, "driverCode", 64));
            var version = String(item, "driverVersion", 32); Version(version);
            var name = String(item, "displayName", 150); var type = Code(String(item, "interfaceType", 32));
            var boards = Get(item, "supportedBoardTypes"); StringArray(boards, 1, 16, true);
            Require(boards.EnumerateArray().Any(x => x.GetString() == board), "Trình điều khiển không hỗ trợ loại bo mạch trong bản mô tả.");
            var measurements = Get(item, "measurements"); Array(measurements, 1, 16);
            var codes = new HashSet<string>(); var channels = new HashSet<string>();
            foreach (var measurement in measurements.EnumerateArray())
            {
                Keys(measurement, "measurementCode", "defaultChannelCode", "unit");
                Require(codes.Add(Code(String(measurement, "measurementCode", 64))), "Mã đại lượng đo bị trùng.");
                var channel = String(measurement, "defaultChannelCode", 100);
                Require(Regex.IsMatch(channel, "^[A-Za-z][A-Za-z0-9_]{0,99}$") && channels.Add(channel), "Mã kênh không hợp lệ hoặc bị trùng.");
                String(measurement, "unit", 32);
            }
            var pins = Get(item, "requiredPins"); StringArray(pins, 0, 16, false);
            var constraints = Get(item, "pinConstraints"); Require(constraints.ValueKind == JsonValueKind.Object, "Trường pinConstraints phải là một đối tượng.");
            var pinNames = pins.EnumerateArray().Select(x => x.GetString()!).ToHashSet(StringComparer.Ordinal);
            Require(constraints.EnumerateObject().Select(x => x.Name).ToHashSet(StringComparer.Ordinal).SetEquals(pinNames), "Ràng buộc chân kết nối phải khớp chính xác với các chân bắt buộc.");
            foreach (var pin in constraints.EnumerateObject())
            {
                Array(pin.Value, 1, 64);
                var unique = new HashSet<string>();
                foreach (var value in pin.Value.EnumerateArray())
                {
                    Require(value.ValueKind == JsonValueKind.String || (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number is >= 0 and <= 65535), "Ràng buộc chân kết nối không hợp lệ.");
                    if (value.ValueKind == JsonValueKind.String) Text(value.GetString(), 32);
                    Require(unique.Add(value.GetRawText()), "Danh sách chân được phép có giá trị trùng.");
                }
            }
            var config = Get(item, "configurationSchema"); ValidateSchema(config, 0);
            Require(Get(config, "type").GetString() == "object", "Gốc của cấu trúc cấu hình phải là một đối tượng.");
            if (item.TryGetProperty("configured", out var configured)) Require(configured.ValueKind is JsonValueKind.True or JsonValueKind.False, "Trường configured phải mang giá trị true hoặc false.");
            if (item.TryGetProperty("health", out var health))
            {
                Keys(health, "status", "errorCode"); String(health, "status", 64);
                if (health.TryGetProperty("errorCode", out var error) && error.ValueKind != JsonValueKind.Null) { Require(error.ValueKind == JsonValueKind.String, "Thông tin lỗi tình trạng thiết bị không hợp lệ."); Text(error.GetString(), 64); }
            }
            var definition = Canonical(item, skipRuntime: true);
            Require(drivers.All(x => x.Code != code), "Mã trình điều khiển bị trùng.");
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
        Require(depth <= 6, "Cấu trúc cấu hình lồng quá nhiều cấp.");
        Keys(schema, "type", "properties", "required", "additionalProperties", "items", "enum", "default", "description", "minimum", "maximum", "minLength", "maxLength", "minItems", "maxItems");
        var type = String(schema, "type", 16);
        Require(type is "object" or "array" or "string" or "integer" or "number" or "boolean", "Kiểu dữ liệu không được hỗ trợ.");
        if (schema.TryGetProperty("description", out var description)) { Require(description.ValueKind == JsonValueKind.String, "Nội dung mô tả không hợp lệ."); Text(description.GetString(), 1000); }
        if (schema.TryGetProperty("properties", out var properties))
        {
            Require(type == "object" && properties.ValueKind == JsonValueKind.Object && properties.EnumerateObject().Count() <= 32, "Các thuộc tính của cấu trúc không hợp lệ.");
            foreach (var property in properties.EnumerateObject()) { Text(property.Name, 64); ValidateSchema(property.Value, depth + 1); }
        }
        if (schema.TryGetProperty("required", out var required))
        {
            StringArray(required, 0, 32, false);
            Require(type == "object" && schema.TryGetProperty("properties", out var props) && required.EnumerateArray().All(x => props.TryGetProperty(x.GetString()!, out _)), "Cấu trúc thiếu thuộc tính bắt buộc.");
        }
        if (schema.TryGetProperty("additionalProperties", out var additional)) Require(type == "object" && additional.ValueKind is JsonValueKind.True or JsonValueKind.False, "Trường additionalProperties phải mang giá trị true hoặc false.");
        if (schema.TryGetProperty("items", out var items)) { Require(type == "array", "items requires array type."); ValidateSchema(items, depth + 1); }
        if (schema.TryGetProperty("enum", out var choices))
        {
            Array(choices, 1, 64);
            Require(choices.EnumerateArray().All(x => MatchesType(x, type)) && choices.EnumerateArray().Select(x => x.GetRawText()).Distinct().Count() == choices.GetArrayLength(), "Danh sách giá trị cho phép không hợp lệ.");
        }
        foreach (var key in new[] { "minimum", "maximum", "minLength", "maxLength", "minItems", "maxItems" })
            if (schema.TryGetProperty(key, out var bound)) Require(bound.ValueKind == JsonValueKind.Number && bound.TryGetDecimal(out var value) &&
                (key is "minimum" or "maximum" ? type is "integer" or "number" : value >= 0 && decimal.Truncate(value) == value && (key.EndsWith("Length", StringComparison.Ordinal) ? type == "string" : type == "array")), "Giới hạn của cấu trúc không hợp lệ.");
        foreach (var pair in new[] { ("minimum", "maximum"), ("minLength", "maxLength"), ("minItems", "maxItems") })
            if (schema.TryGetProperty(pair.Item1, out var min) && schema.TryGetProperty(pair.Item2, out var max)) Require(min.GetDecimal() <= max.GetDecimal(), "Giới hạn dưới lớn hơn giới hạn trên.");
        if (schema.TryGetProperty("default", out var fallback))
            ValidateValue(schema, fallback);
    }
    private static void ValidateValue(JsonElement schema, JsonElement value)
    {
        var type = schema.GetProperty("type").GetString()!;
        Require(MatchesType(value, type), "Giá trị mặc định không khớp kiểu dữ liệu.");
        if (schema.TryGetProperty("enum", out var allowed))
            Require(allowed.EnumerateArray().Any(x => JsonElement.DeepEquals(x, value)), "Giá trị mặc định nằm ngoài danh sách cho phép.");
        if (type is "integer" or "number")
        {
            if (schema.TryGetProperty("minimum", out var min)) Require(value.GetDecimal() >= min.GetDecimal(), "Giá trị mặc định nhỏ hơn mức tối thiểu.");
            if (schema.TryGetProperty("maximum", out var max)) Require(value.GetDecimal() <= max.GetDecimal(), "Giá trị mặc định vượt mức tối đa.");
        }
        if (type is "string" or "array")
        {
            var length = type == "string" ? value.GetString()!.EnumerateRunes().Count() : value.GetArrayLength();
            if (schema.TryGetProperty(type == "string" ? "minLength" : "minItems", out var min)) Require(length >= min.GetDecimal(), "Giá trị mặc định quá ngắn.");
            if (schema.TryGetProperty(type == "string" ? "maxLength" : "maxItems", out var max)) Require(length <= max.GetDecimal(), "Giá trị mặc định quá dài.");
        }
        if (type == "array" && schema.TryGetProperty("items", out var items))
            foreach (var item in value.EnumerateArray()) ValidateValue(items, item);
        if (type == "object")
        {
            if (schema.TryGetProperty("required", out var required))
                foreach (var key in required.EnumerateArray()) Require(value.TryGetProperty(key.GetString()!, out _), "Giá trị mặc định thiếu thuộc tính bắt buộc.");
            foreach (var property in value.EnumerateObject())
            {
                if (schema.TryGetProperty("properties", out var properties) && properties.TryGetProperty(property.Name, out var definition)) ValidateValue(definition, property.Value);
                else Require(!schema.TryGetProperty("additionalProperties", out var additional) || additional.GetBoolean(), "Giá trị mặc định chứa thuộc tính ngoài dự kiến.");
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
        Require(depth <= 16, "Bản mô tả lồng quá nhiều cấp.");
        if (item.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>();
            foreach (var p in item.EnumerateObject()) { Require(!p.Name.Contains('\0'), "Văn bản JSON không được chứa ký tự NUL."); Require(names.Add(p.Name), "Thuộc tính JSON bị trùng."); CheckTree(p.Value, depth + 1); }
        }
        if (item.ValueKind == JsonValueKind.Array) foreach (var value in item.EnumerateArray()) CheckTree(value, depth + 1);
        if (item.ValueKind == JsonValueKind.String) Require(!item.GetString()!.Contains('\0'), "Văn bản JSON không được chứa ký tự NUL.");
    }
    private static void Keys(JsonElement value, params string[] allowed)
    {
        Require(value.ValueKind == JsonValueKind.Object, "Cần một đối tượng.");
        Require(value.EnumerateObject().All(x => allowed.Contains(x.Name, StringComparer.Ordinal)), "Thuộc tính cấu trúc hoặc siêu dữ liệu không được nhận diện hoặc không an toàn.");
    }
    private static JsonElement Get(JsonElement value, string key)
    {
        Require(value.TryGetProperty(key, out var property), "Thiếu " + key + "."); return property;
    }
    private static string String(JsonElement value, string key, int max)
    {
        var property = Get(value, key); Require(property.ValueKind == JsonValueKind.String, key + " phải là văn bản."); return Text(property.GetString(), max);
    }
    private static void Array(JsonElement value, int min, int max) => Require(value.ValueKind == JsonValueKind.Array && value.GetArrayLength() >= min && value.GetArrayLength() <= max, "Kích thước danh sách không hợp lệ.");
    private static void StringArray(JsonElement value, int min, int max, bool codes)
    {
        Array(value, min, max); var seen = new HashSet<string>();
        foreach (var item in value.EnumerateArray()) { Require(item.ValueKind == JsonValueKind.String, "Cần danh sách chuỗi văn bản."); var text = Text(item.GetString(), 64); if (codes) Code(text); Require(seen.Add(text), "Danh sách có phần tử trùng."); }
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
