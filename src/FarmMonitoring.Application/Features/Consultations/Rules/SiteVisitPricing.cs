using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Consultations;

// Validate the wire precision before the JSON decimal parser can round a value onto a tier boundary.
public sealed class SiteVisitDistanceConverter : JsonConverter<decimal>
{
    public override decimal Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.Number || (reader.HasValueSequence ? reader.ValueSequence.Length : reader.ValueSpan.Length) > 11)
            throw new JsonException("Khoảng cách phải là số thập phân với tối đa ba chữ số sau dấu phẩy.");
        var token = reader.HasValueSequence ? reader.ValueSequence.ToArray().AsSpan() : reader.ValueSpan;
        var point = token.IndexOf((byte)'.');
        if (token.IndexOfAny((byte)'E', (byte)'e') >= 0 || (point >= 0 && token.Length - point - 1 > 3))
            throw new JsonException("Nhập khoảng cách ở dạng thập phân thường với tối đa ba chữ số sau dấu phẩy.");
        return reader.GetDecimal();
    }

    public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
}

public sealed class SiteVisitPricingSettings
{
    public Dictionary<string, string> Offices { get; set; } = [];
}

public sealed record SiteVisitOffice(string Code, string Label, string? MapsUrl = null, SiteVisitCoordinates? Coordinates = null, int? Id = null);
public sealed record SiteVisitFeePreview(string OfficeCode, string OfficeLabel, decimal DistanceKm,
    string Status, long? AmountVnd, string? PricingVersion, string? OfficeMapsUrl = null,
    decimal? RouteDistanceMeters = null, decimal? DrivingDurationSeconds = null,
    string? LeadTimePolicyVersion = null, SiteVisitRouteSnapshot? Route = null, Guid? QuoteId = null,
    string? RouteError = null, SiteVisitTariff? Tariff = null, DateTimeOffset? CalculatedAt = null)
{
    public SiteVisitFeeBreakdown? Breakdown => Status == "CALCULATED" && AmountVnd is long amount
        ? SiteVisitPricing.ExplainFee(Route?.AppliedDistanceMeters ?? RouteDistanceMeters ?? DistanceKm * 1000m, amount, tariff: Tariff)
        : null;
}

public sealed record SiteVisitFeeBreakdown(decimal DistanceMeters, long BaseFeeVnd, decimal ExcessMeters,
    decimal RoundedExcessKm, long ExtraFeeVnd, long TotalVnd);

public sealed record SiteVisitTariff(string Version, decimal FreeBelowKm, decimal FirstTierThroughKm, decimal BaseThroughKm,
    long FirstTierVnd, long BaseVnd, long ExtraVndPerKm);

public sealed class SiteVisitPricing(SiteVisitPricingSettings settings)
{
    public const string LegacyRoadTariffVersion = "ROAD-40-65-100-v1";
    public const string TruncatedRoadTariffVersion = "ROAD-40-65-100-v2";
    public const string RoadTariffVersion = "ROAD-40-65-100-v3";

    public const decimal MaximumDistanceKm = 9_999_999.99m;
    public const long MaximumAmountVnd = 9_007_199_254_740_991;

    public static long CalculateRoadFee(decimal meters) => CalculateRoadFee(meters, Tariff);

    public static long CalculateRoadFee(decimal meters, SiteVisitTariff tariff)
    {
        var amount = UnboundedFee(meters, tariff);
        if (amount > MaximumAmountVnd)
            throw new ValidationException([new FluentValidation.Results.ValidationFailure("distanceKm", "Phí di chuyển vượt giới hạn số tiền hỗ trợ.")]);
        return (long)amount;
    }

    internal static decimal UnboundedFee(decimal meters, SiteVisitTariff tariff) =>
        meters < tariff.FreeBelowKm * 1000m ? 0 :
        meters <= tariff.FirstTierThroughKm * 1000m ? tariff.FirstTierVnd :
        tariff.BaseVnd + ExcessFee(ExcessKilometers(meters, tariff), tariff);

    private static decimal ExcessKilometers(decimal meters, SiteVisitTariff tariff) =>
        Math.Max(0, meters - tariff.BaseThroughKm * 1000m) / 1000m;

    private static decimal ExcessFee(decimal kilometers, SiteVisitTariff tariff) =>
        Math.Round(kilometers * tariff.ExtraVndPerKm, 0, MidpointRounding.AwayFromZero);

    public static SiteVisitFeeBreakdown? ExplainFee(decimal meters, long storedAmount, string version = RoadTariffVersion,
        SiteVisitTariff? tariff = null)
    {
        if (tariff is null && version is not (RoadTariffVersion or LegacyRoadTariffVersion or TruncatedRoadTariffVersion))
            return null;
        tariff ??= Tariff;
        var excessKm = ExcessKilometers(meters, tariff);
        var billedKm = version switch
        {
            LegacyRoadTariffVersion => Math.Ceiling(excessKm),
            TruncatedRoadTariffVersion => Math.Truncate(excessKm),
            _ => excessKm
        };
        var extra = ExcessFee(billedKm, tariff);
        var expected = excessKm == 0 ? UnboundedFee(meters, tariff) : tariff.BaseVnd + extra;
        if (expected != storedAmount) return null;
        return new(meters, storedAmount - (long)extra, excessKm * 1000m, billedKm, (long)extra, storedAmount);
    }

    public IReadOnlyList<SiteVisitOffice> Offices { get; } = settings.Offices
        .OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new SiteVisitOffice(x.Key, x.Value)).ToArray();

    public static SiteVisitTariff Tariff { get; } = new(RoadTariffVersion, 40, 65, 100, 100_000, 200_000, 3_000);

    public static SiteVisitTariff? HistoricalTariff(string? version) =>
        version is RoadTariffVersion or LegacyRoadTariffVersion or TruncatedRoadTariffVersion
            ? Tariff with { Version = version } : null;

    public SiteVisitFeePreview Preview(string? officeCode, decimal distanceKm, IReadOnlyList<SiteVisitOffice>? configuredOffices = null, SiteVisitTariff? tariff = null)
    {
        var offices = configuredOffices ?? Offices;
        tariff ??= Tariff;
        ValidateDistance(distanceKm);
        bool validOffices = offices.Count > 0 && offices.All(x =>
            !string.IsNullOrWhiteSpace(x.Code) && x.Code.Length <= 32 && !string.IsNullOrWhiteSpace(x.Label) && x.Label.Length <= 120);
        if (string.IsNullOrWhiteSpace(officeCode) || officeCode.Length > 32) throw new ValidationException("Mã trụ sở không hợp lệ.");
        if (!validOffices) return new(officeCode, "", distanceKm, "PRICING_NOT_CONFIGURED", null, null);
        var office = offices.SingleOrDefault(x => x.Code == officeCode);
        if (office is null) throw new ValidationException("Không tìm thấy trụ sở công tác theo mã đã chọn.");
        var version = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            tariff.Version, Office = office, distanceKm
        })));
        return new(office.Code, office.Label, distanceKm, "CALCULATED", CalculateRoadFee(distanceKm * 1000m, tariff), version, office.MapsUrl, Tariff: tariff);
    }

    public static void ValidateDistance(decimal distanceKm)
    {
        if (distanceKm <= 0 || distanceKm > MaximumDistanceKm || decimal.Round(distanceKm, 3) != distanceKm)
            throw new ValidationException("Khoảng cách phải lớn hơn 0 và có tối đa ba chữ số thập phân.");
    }

    public static string ValidateMapsUrl(string? mapsUrl)
    {
        if (mapsUrl is not { Length: > 0 and <= 2048 } || mapsUrl.Any(char.IsWhiteSpace) || mapsUrl.Any(char.IsControl)
            || mapsUrl.Contains('\\') || !Uri.TryCreate(mapsUrl, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0)
            throw new ValidationException("Liên kết Google Maps phải hợp lệ và sử dụng HTTPS.");
        var path = uri.AbsolutePath;
        var isMapPath = path == "/maps" || path.StartsWith("/maps/", StringComparison.Ordinal);
        bool allowed = uri.IdnHost switch
        {
            "maps.app.goo.gl" => path.Trim('/') is { Length: > 0 } slug && slug.All(char.IsAsciiLetterOrDigit),
            "maps.google.com" or "maps.google.com.vn" => isMapPath || path == "/",
            "google.com" or "www.google.com" or "google.com.vn" or "www.google.com.vn" => isMapPath,
            _ => false
        };
        if (!allowed) throw new ValidationException("Liên kết bản đồ phải thuộc địa chỉ Google Maps được hỗ trợ.");
        return mapsUrl;
    }
}
