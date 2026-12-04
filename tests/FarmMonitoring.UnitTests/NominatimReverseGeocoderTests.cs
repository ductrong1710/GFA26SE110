using System.Net;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Infrastructure;

namespace FarmMonitoring.UnitTests;

public sealed class NominatimReverseGeocoderTests
{
    private static readonly SiteVisitCoordinates Pin = new(10.25m, 106.75m);
    private const string LocalPolygon = """
        {"type":"Polygon","coordinates":[[[106.7,10.2],[106.8,10.2],[106.8,10.3],[106.7,10.3],[106.7,10.2]]]}
        """;

    [Fact]
    public async Task ResolvesAndCachesAnAddressThatContainsThePin()
    {
        var handler = new FakeNominatim($$"""
            {"category":"building","address":{"house_number":"12","road":"Đường Vườn"},"geojson":{{LocalPolygon}}}
            """);
        using var geocoder = CreateGeocoder(handler);
        Assert.Equal("12 Đường Vườn", (await geocoder.ResolveAsync(Pin, default)).Address);
        Assert.Equal("12 Đường Vườn", (await geocoder.ResolveAsync(Pin, default)).Address);
        var request = Assert.Single(handler.Requests);
        Assert.Contains("lat=10.25&lon=106.75", request.Query);
    }

    [Fact]
    public async Task RejectsNearbyAddressAndOffersContainingAdministrativeArea()
    {
        var handler = new FakeNominatim(
            """
            {"category":"building","address":{"house_number":"12","road":"Đường Vườn"},
             "geojson":{"type":"Point","coordinates":[106.76,10.26]}}
            """,
            $$"""
            {"category":"boundary","type":"administrative","address":{"village":"Xã A","province":"Tỉnh B"},
             "geojson":{{LocalPolygon}}}
            """);
        using var geocoder = CreateGeocoder(handler);
        var result = await geocoder.ResolveAsync(Pin, default);
        Assert.Null(result.Address);
        Assert.Equal("Xã A, Tỉnh B", result.ApproximateAddress);
        Assert.All(handler.Requests, request => Assert.Contains("lat=10.25&lon=106.75", request.Query));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Theory]
    [InlineData("https://nominatim.openstreetmap.org.")]
    [InlineData("")]
    public async Task ReturnsNoAddressWithoutCallingAnUnconfiguredOrPublicEndpoint(string url)
    {
        var handler = new FakeNominatim();
        using var geocoder = CreateGeocoder(handler, url);
        var result = await geocoder.ResolveAsync(Pin, default);
        Assert.Null(result.Address);
        Assert.Null(result.ApproximateAddress);
        Assert.Empty(handler.Requests);
    }

    private static NominatimReverseGeocoder CreateGeocoder(FakeNominatim handler, string url = "http://private-nominatim:8080")
        => new(new HttpClient(handler), new() { NominatimBaseUrl = url, MinimumIntervalMilliseconds = 0 });

    private sealed class FakeNominatim(params string[] responses) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responses[Requests.Count - 1])
            });
        }
    }
}
