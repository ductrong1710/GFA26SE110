using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FarmMonitoring.Application.Interfaces;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace FarmMonitoring.Infrastructure;

public sealed class PhotonConsultationAddressSearch(
    HttpClient client, string? endpointUrl, ILogger<PhotonConsultationAddressSearch> logger) : IConsultationAddressSearch, IDisposable
{
    private const int Limit = 6;
    private static readonly TimeSpan MinimumInterval = TimeSpan.FromMilliseconds(1050);
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 256 });
    private readonly SemaphoreSlim gate = new(1, 1);
    private long? lastRequest;

    public async Task<IReadOnlyList<ConsultationAddressMatch>> SearchAsync(string query, CancellationToken ct)
    {
        if (!Uri.TryCreate(endpointUrl, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme is not ("http" or "https") || endpoint.UserInfo.Length != 0 ||
            endpoint.IdnHost.TrimEnd('.').Equals("nominatim.openstreetmap.org", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Consultation address search has no valid Photon endpoint configured.");
            throw new AddressSearchException(AddressSearchFailure.Unavailable);
        }

        var normalized = string.Join(' ', query.Normalize(NormalizationForm.FormC)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var key = normalized.ToLowerInvariant();
        if (cache.TryGetValue(key, out ConsultationAddressMatch[]? cached)) return cached!;

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(6));
        try
        {
            if (!await gate.WaitAsync(TimeSpan.FromSeconds(3), budget.Token))
                throw new AddressSearchException(AddressSearchFailure.Busy);
            try
            {
                if (cache.TryGetValue(key, out cached)) return cached!;
                if (lastRequest is { } start)
                {
                    var delay = MinimumInterval - Stopwatch.GetElapsedTime(start);
                    if (delay > TimeSpan.Zero) await Task.Delay(delay, budget.Token);
                }

                var url = new UriBuilder(endpoint)
                {
                    Query = $"q={Uri.EscapeDataString(normalized)}&limit={Limit}&lat=16&lon=106&zoom=5&location_bias_scale=0.4"
                }.Uri;
                lastRequest = Stopwatch.GetTimestamp();
                using var response = await client.GetAsync(url, budget.Token);
                if (!response.IsSuccessStatusCode)
                {
                    logger.LogWarning("Photon consultation address search returned HTTP {StatusCode}.", (int)response.StatusCode);
                    throw new AddressSearchException((int)response.StatusCode == 429 ? AddressSearchFailure.Busy : AddressSearchFailure.Upstream);
                }

                await using var stream = await response.Content.ReadAsStreamAsync(budget.Token);
                var payload = await JsonSerializer.DeserializeAsync<PhotonResponse>(stream, cancellationToken: budget.Token);
                var features = payload?.Features ?? throw new JsonException("Missing Photon features.");
                var matches = features.OrderByDescending(feature => feature.Properties?.CountryCode == "VN")
                    .Select(ToMatch).OfType<ConsultationAddressMatch>().DistinctBy(match => (match.Address, match.Latitude, match.Longitude))
                    .Take(Limit).ToArray();
                cache.Set(key, matches, new MemoryCacheEntryOptions
                {
                    Size = 1, AbsoluteExpirationRelativeToNow = matches.Length > 0 ? TimeSpan.FromMinutes(30) : TimeSpan.FromMinutes(2)
                });
                return matches;
            }
            finally { gate.Release(); }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Photon consultation address search timed out.");
            throw new AddressSearchException(AddressSearchFailure.Timeout);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException)
        {
            logger.LogWarning("Photon consultation address search failed ({ErrorType}, {NetworkError}).",
                ex.GetType().Name, (ex as HttpRequestException)?.HttpRequestError);
            throw new AddressSearchException(AddressSearchFailure.Upstream);
        }
    }

    private static ConsultationAddressMatch? ToMatch(PhotonFeature feature)
    {
        if (feature.Geometry?.Coordinates is not [var longitude, var latitude] ||
            latitude is < -90 or > 90 || longitude is < -180 or > 180 || feature.Properties is not { } place)
            return null;

        var streetAddress = string.Join(' ', new[] { place.HouseNumber, place.Street }.Where(HasText));
        var name = new[] { place.Name, streetAddress, place.Locality, place.District, place.City, place.County, place.State }
            .FirstOrDefault(HasText);
        if (name is null) return null;
        var address = string.Join(", ", new[] { name, streetAddress, place.Locality, place.District, place.City,
            place.County, place.State, place.Postcode, place.Country }.Where(HasText).Distinct(StringComparer.OrdinalIgnoreCase));
        return new(name, address, latitude, longitude, place.Extent);
    }

    private static bool HasText(string? value) => !string.IsNullOrWhiteSpace(value);

    public void Dispose()
    {
        client.Dispose();
        gate.Dispose();
        cache.Dispose();
    }

    private sealed record PhotonResponse([property: JsonPropertyName("features")] PhotonFeature[]? Features);
    private sealed record PhotonFeature(
        [property: JsonPropertyName("properties")] PhotonPlace? Properties,
        [property: JsonPropertyName("geometry")] PhotonGeometry? Geometry);
    private sealed record PhotonGeometry([property: JsonPropertyName("coordinates")] double[]? Coordinates);
    private sealed record PhotonPlace(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("housenumber")] string? HouseNumber,
        [property: JsonPropertyName("street")] string? Street,
        [property: JsonPropertyName("locality")] string? Locality,
        [property: JsonPropertyName("district")] string? District,
        [property: JsonPropertyName("city")] string? City,
        [property: JsonPropertyName("county")] string? County,
        [property: JsonPropertyName("state")] string? State,
        [property: JsonPropertyName("postcode")] string? Postcode,
        [property: JsonPropertyName("country")] string? Country,
        [property: JsonPropertyName("countrycode")] string? CountryCode,
        [property: JsonPropertyName("extent")] double[]? Extent);
}
