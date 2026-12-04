using System.Diagnostics;
using System.Text.Json;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using Microsoft.Extensions.Caching.Memory;
using NetTopologySuite.Geometries;

namespace FarmMonitoring.Infrastructure;

public sealed class NominatimReverseGeocoder(HttpClient client, ReverseGeocodingSettings settings) : IReverseGeocoder, IDisposable
{
    private readonly MemoryCache addresses = new(new MemoryCacheOptions { SizeLimit = 256 });
    private readonly SemaphoreSlim gate = new(1, 1);
    private long? lastRequest;
    private DateOnly quotaDay;
    private int requestsToday;

    public async Task<ConsultationAddress> ResolveAsync(SiteVisitCoordinates point, CancellationToken ct)
    {
        if (!string.Equals(settings.Provider, "Nominatim", StringComparison.OrdinalIgnoreCase) ||
            !Uri.TryCreate(settings.NominatimBaseUrl, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme is not ("http" or "https") || endpoint.UserInfo.Length != 0 ||
            endpoint.IdnHost.TrimEnd('.').Equals("nominatim.openstreetmap.org", StringComparison.OrdinalIgnoreCase))
            return new();

        var key = (endpoint, point.Latitude, point.Longitude);
        if (addresses.TryGetValue(key, out ConsultationAddress? cached)) return cached!;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await gate.WaitAsync(budget.Token);
            try
            {
                if (addresses.TryGetValue(key, out cached)) return cached!;
                using var detail = await LookupAsync(endpoint, point, 18, budget.Token);
                if (detail is null) return new();

                var result = Classify(detail.RootElement, point);
                if (result.Address is null && result.ApproximateAddress is null)
                {
                    using var area = await LookupAsync(endpoint, point, 10, budget.Token);
                    if (area is null) return result;
                    result = new(ApproximateAddress: Classify(area.RootElement, point).ApproximateAddress);
                }

                addresses.Set(key, result, new MemoryCacheEntryOptions
                {
                    Size = 1, AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(24)
                });
                return result;
            }
            finally { gate.Release(); }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException ||
            ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return new();
        }
    }

    private async Task<JsonDocument?> LookupAsync(Uri endpoint, SiteVisitCoordinates point, int zoom, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        if (quotaDay != today)
        {
            quotaDay = today;
            requestsToday = 0;
        }
        if (requestsToday >= Math.Max(0, settings.DailyLimit)) return null;

        if (lastRequest is long previous)
        {
            var delay = TimeSpan.FromMilliseconds(Math.Max(0, settings.MinimumIntervalMilliseconds)) - Stopwatch.GetElapsedTime(previous);
            if (delay > TimeSpan.Zero) await Task.Delay(delay, ct);
        }
        var url = new UriBuilder(endpoint)
        {
            Path = endpoint.AbsolutePath.TrimEnd('/') + "/reverse",
            Query = FormattableString.Invariant($"lat={point.Latitude}&lon={point.Longitude}&format=jsonv2&addressdetails=1&accept-language=vi&zoom={zoom}&layer=address&polygon_geojson=1")
        };
        lastRequest = Stopwatch.GetTimestamp();
        requestsToday++;
        using var response = await client.GetAsync(url.Uri, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return JsonDocument.Parse("{}");
        if (!response.IsSuccessStatusCode) return null;
        return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
    }

    private static ConsultationAddress Classify(JsonElement result, SiteVisitCoordinates point)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("address", out var parts) ||
            !result.TryGetProperty("geojson", out var geometry) || !Covers(geometry, point))
            return new();

        var area = Format(Read(parts, "quarter") ?? Read(parts, "suburb") ?? Read(parts, "village") ?? Read(parts, "neighbourhood"),
            Read(parts, "city_district") ?? Read(parts, "district") ?? Read(parts, "county"),
            Read(parts, "city") ?? Read(parts, "town"), Read(parts, "state") ?? Read(parts, "province"));
        if (Read(result, "category") == "boundary" && Read(result, "type") == "administrative")
            return new(ApproximateAddress: area ?? Format(Read(result, "name")));

        var street = Read(parts, "road") ?? Read(parts, "pedestrian") ?? Read(parts, "residential");
        var number = Read(parts, "house_number");
        return number is not null && street is not null
            ? new(Format(Read(result, "name"), $"{number} {street}", area))
            : new();
    }

    private static bool Covers(JsonElement geometry, SiteVisitCoordinates point)
    {
        if (geometry.ValueKind != JsonValueKind.Object || !geometry.TryGetProperty("coordinates", out var coordinates) ||
            coordinates.ValueKind != JsonValueKind.Array) return false;
        var pin = new Point((double)point.Longitude, (double)point.Latitude);
        try
        {
            return Read(geometry, "type") switch
            {
                "Polygon" => ReadPolygon(coordinates).Covers(pin),
                "MultiPolygon" => coordinates.EnumerateArray().Any(polygon => ReadPolygon(polygon).Covers(pin)),
                _ => false
            };
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException or IndexOutOfRangeException or TopologyException)
        {
            return false;
        }
    }

    private static Polygon ReadPolygon(JsonElement coordinates)
    {
        var rings = coordinates.EnumerateArray().Select(ring => new LinearRing(ring.EnumerateArray()
            .Select(position => new Coordinate(position[0].GetDouble(), position[1].GetDouble())).ToArray())).ToArray();
        return new Polygon(rings.First(), rings.Skip(1).ToArray());
    }

    private static string? Read(JsonElement node, string key) => node.ValueKind == JsonValueKind.Object &&
        node.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString()!.Trim() : null;

    private static string? Format(params string?[] parts)
    {
        var address = string.Join(", ", parts.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase));
        return address.Length == 0 ? null : address[..Math.Min(500, address.Length)];
    }

    public void Dispose()
    {
        addresses.Dispose();
        gate.Dispose();
        client.Dispose();
    }
}

public sealed class ReverseGeocodingSettings
{
    public string Provider { get; set; } = "Nominatim";
    public string? NominatimBaseUrl { get; set; }
    public int DailyLimit { get; set; } = 200;
    public int MinimumIntervalMilliseconds { get; set; } = 1050;
}
