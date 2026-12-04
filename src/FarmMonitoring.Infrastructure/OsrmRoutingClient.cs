using System.Net;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using Microsoft.Extensions.Caching.Memory;

namespace FarmMonitoring.Infrastructure;

public sealed class OsrmRoutingSettings
{
    public string? BaseUrl { get; init; }
    public string RoutingVersion { get; init; } = "1";
    public int TimeoutSeconds { get; init; } = 5;
    public int CacheMinutes { get; init; } = 30;
    public int MaxCacheEntries { get; init; } = 1024;
    public int MaxConcurrentRequests { get; init; } = 4;
}

// One instance owns the cache and concurrency gates for the application process.
public sealed class OsrmRoutingClient : ISiteVisitRoutingClient, IDisposable
{
    private readonly HttpClient http;
    private readonly OsrmRoutingSettings settings;
    private readonly MemoryCache cache;
    private readonly SemaphoreSlim limit;
    private readonly SemaphoreSlim[] routeGates = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1)).ToArray();
    private const string Profile = "driving";

    public OsrmRoutingClient(HttpClient http, OsrmRoutingSettings settings)
    {
        this.http = http;
        this.settings = settings;
        if (settings.TimeoutSeconds <= 0 || settings.CacheMinutes <= 0 || settings.MaxCacheEntries <= 0
            || settings.MaxConcurrentRequests <= 0)
            throw new ArgumentException("Invalid OSRM timeout, cache or concurrency settings.", nameof(settings));
        cache = new MemoryCache(new MemoryCacheOptions { SizeLimit = settings.MaxCacheEntries });
        limit = new SemaphoreSlim(settings.MaxConcurrentRequests);
    }

    public async Task<SiteVisitRoute> FindAsync(SiteVisitCoordinates origin, SiteVisitCoordinates destination, CancellationToken ct)
    {
        if (!origin.IsValid || !destination.IsValid)
            throw new BusinessRuleException("Tọa độ tuyến đường không hợp lệ.");
        if (!Uri.TryCreate(settings.BaseUrl, UriKind.Absolute, out var baseUri)
            || baseUri.Scheme is not ("http" or "https") || baseUri.UserInfo.Length != 0
            || baseUri.Query.Length != 0 || baseUri.Fragment.Length != 0)
            throw new BusinessRuleException("Chưa cấu hình dịch vụ định tuyến OSRM.");

        var key = (origin, destination, Profile, settings.RoutingVersion);
        if (cache.TryGetValue<SiteVisitRoute>(key, out var cached)) return cached!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
        var gate = routeGates[(uint)key.GetHashCode() % (uint)routeGates.Length];
        try
        {
            await gate.WaitAsync(timeout.Token);
            try
            {
                if (cache.TryGetValue<SiteVisitRoute>(key, out cached)) return cached!;
                await limit.WaitAsync(timeout.Token);
                try
                {
                    var path = FormattableString.Invariant(
                        $"route/v1/{Profile}/{origin.Longitude},{origin.Latitude};{destination.Longitude},{destination.Latitude}?overview=simplified&geometries=geojson&alternatives=false&steps=false");
                    var route = await FetchRouteAsync(new Uri(baseUri.AbsoluteUri.TrimEnd('/') + "/" + path), timeout.Token);
                    cache.Set(key, route, new MemoryCacheEntryOptions
                    {
                        Size = 1,
                        AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(settings.CacheMinutes)
                    });
                    return route;
                }
                finally { limit.Release(); }
            }
            finally { gate.Release(); }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new BusinessRuleException("Dịch vụ OSRM phản hồi quá thời gian. Hãy thử lại.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException)
        {
            throw new BusinessRuleException("Không đọc được kết quả định tuyến từ OSRM. Hãy thử lại.");
        }
    }

    private async Task<SiteVisitRoute> FetchRouteAsync(Uri uri, CancellationToken ct)
    {
        using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.BadRequest)
            throw new BusinessRuleException("Dịch vụ định tuyến OSRM hiện không khả dụng. Hãy thử lại.");
        await response.Content.LoadIntoBufferAsync(262_144, ct);
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        using var result = await JsonDocument.ParseAsync(body, cancellationToken: ct);
        if (result.RootElement.ValueKind == JsonValueKind.Object
            && result.RootElement.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String)
        {
            if (code.GetString() is "NoRoute" or "NoSegment")
                throw new BusinessRuleException("OSRM không tìm được tuyến đường. Hãy kiểm tra điểm xuất phát và điểm đến.");
            if (response.IsSuccessStatusCode && code.GetString() == "Ok"
                && result.RootElement.TryGetProperty("routes", out var routes) && routes.ValueKind == JsonValueKind.Array
                && routes.GetArrayLength() > 0 && routes[0].ValueKind == JsonValueKind.Object
                && routes[0].TryGetProperty("distance", out var distance) && distance.ValueKind == JsonValueKind.Number
                && routes[0].TryGetProperty("duration", out var duration) && duration.ValueKind == JsonValueKind.Number
                && distance.TryGetDecimal(out var meters) && meters > 0
                && duration.TryGetDecimal(out var seconds) && seconds >= 0)
            {
                var geometry = ReadGeometry(routes[0]);
                return new(meters, seconds, geometry, ReadWaypoints(result.RootElement));
            }
        }
        throw new BusinessRuleException("OSRM không trả về tuyến đường hợp lệ. Hãy thử lại.");
    }

    private static decimal[][] ReadGeometry(JsonElement route)
    {
        if (!route.TryGetProperty("geometry", out var geometry) || geometry.ValueKind != JsonValueKind.Object ||
            !geometry.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String ||
            type.GetString() != "LineString" || !geometry.TryGetProperty("coordinates", out var points) ||
            points.ValueKind != JsonValueKind.Array || points.GetArrayLength() is < 2 or > 10000)
            throw new BusinessRuleException("OSRM không trả về hình dạng tuyến đường hợp lệ. Hãy thử lại.");
        return points.EnumerateArray().Select(point =>
        {
            var coordinates = ReadPoint(point);
            return new[] { coordinates.Longitude, coordinates.Latitude };
        }).ToArray();
    }

    private static SiteVisitWaypoint[]? ReadWaypoints(JsonElement body)
    {
        if (!body.TryGetProperty("waypoints", out var points) || points.ValueKind != JsonValueKind.Array ||
            points.GetArrayLength() != 2) return null;
        return points.EnumerateArray().Select(point =>
        {
            if (point.ValueKind != JsonValueKind.Object || !point.TryGetProperty("location", out var location) ||
                !point.TryGetProperty("distance", out var distance) || distance.ValueKind != JsonValueKind.Number ||
                !distance.TryGetDecimal(out var meters) || meters < 0)
                throw new BusinessRuleException("OSRM trả về điểm định tuyến không hợp lệ.");
            return new SiteVisitWaypoint(ReadPoint(location), meters);
        }).ToArray();
    }

    private static SiteVisitCoordinates ReadPoint(JsonElement point)
    {
        if (point.ValueKind != JsonValueKind.Array || point.GetArrayLength() != 2 ||
            point[0].ValueKind != JsonValueKind.Number || point[1].ValueKind != JsonValueKind.Number ||
            !point[0].TryGetDecimal(out var longitude) || !point[1].TryGetDecimal(out var latitude) ||
            longitude is < -180 or > 180 || latitude is < -90 or > 90)
            throw new BusinessRuleException("OSRM trả về tọa độ tuyến đường không hợp lệ.");
        return new(latitude, longitude);
    }

    public void Dispose()
    {
        cache.Dispose();
        limit.Dispose();
        foreach (var gate in routeGates) gate.Dispose();
    }
}
