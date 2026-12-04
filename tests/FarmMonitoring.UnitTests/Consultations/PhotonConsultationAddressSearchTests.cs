using System.Net;
using System.Text;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace FarmMonitoring.UnitTests;

public sealed class PhotonConsultationAddressSearchTests
{
    [Fact]
    public async Task SearchPrioritizesVietnamFormatsAddressAndCachesCanonicalQuery()
    {
        using var handler = new Probe(HttpStatusCode.OK, """
            {"features":[
              {"properties":{"name":"Other","countrycode":"FR"},"geometry":{"coordinates":[2.35,48.85]}},
              {"properties":{"name":"Ba Đình","city":"Hà Nội","country":"Việt Nam","postcode":"11120","countrycode":"VN",
                "extent":[105.82,21.05,105.85,21.02]},"geometry":{"coordinates":[105.8364,21.0395]}},
              {"properties":{"name":"Invalid","countrycode":"VN"},"geometry":{"coordinates":[900,21]}}
            ]}
            """);
        using var search = CreateSearch(handler);
        var query = "Ba Đình Hà Nội".Normalize(NormalizationForm.FormD);
        var matches = await search.SearchAsync(query, CancellationToken.None);

        Assert.Equal(new[] { "Ba Đình", "Other" }, matches.Select(place => place.Name));
        Assert.Equal("Ba Đình, Hà Nội, 11120, Việt Nam", matches[0].Address);
        Assert.Equal(new[] { 105.82, 21.05, 105.85, 21.02 }, matches[0].Extent);
        Assert.Contains("q=Ba Đình Hà Nội&limit=6", Uri.UnescapeDataString(handler.RequestUri!.Query));
        Assert.Same(matches, await search.SearchAsync(" ba  đình hà nội ", CancellationToken.None));
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "{}", AddressSearchFailure.Busy)]
    [InlineData(HttpStatusCode.ServiceUnavailable, "{}", AddressSearchFailure.Upstream)]
    [InlineData(HttpStatusCode.OK, "{}", AddressSearchFailure.Upstream)]
    public async Task SearchSurfacesProviderFailures(HttpStatusCode status, string body, AddressSearchFailure failure)
    {
        using var handler = new Probe(status, body);
        using var search = CreateSearch(handler);
        var error = await Assert.ThrowsAsync<AddressSearchException>(() => search.SearchAsync("Đà Lạt", CancellationToken.None));
        Assert.Equal(failure, error.Failure);
    }

    [Fact]
    public async Task SearchRejectsPublicNominatimForAutocomplete()
    {
        using var handler = new Probe(HttpStatusCode.OK, """{"features":[]}""");
        using var search = CreateSearch(handler, "https://nominatim.openstreetmap.org/search");
        var error = await Assert.ThrowsAsync<AddressSearchException>(() => search.SearchAsync("Cần Thơ", CancellationToken.None));
        Assert.Equal(AddressSearchFailure.Unavailable, error.Failure);
        Assert.Equal(0, handler.Calls);
    }

    private static PhotonConsultationAddressSearch CreateSearch(Probe handler, string url = "https://photon.example/api/") =>
        new(new HttpClient(handler, disposeHandler: false), url, NullLogger<PhotonConsultationAddressSearch>.Instance);

    private sealed class Probe(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public Uri? RequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            RequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}
