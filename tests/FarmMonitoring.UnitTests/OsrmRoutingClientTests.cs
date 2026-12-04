using System.Net;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Infrastructure;

namespace FarmMonitoring.UnitTests;

public sealed class OsrmRoutingClientTests
{
    private static readonly SiteVisitCoordinates Origin = new(10.25m, 106.75m);
    private static readonly SiteVisitCoordinates Destination = new(11.25m, 107.75m);

    [Fact]
    public async Task ConcurrentRequestsShareSuccessfulResultAndDifferentDestinationMisses()
    {
        var calls = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = new HttpClient(new StubHandler(async (request, ct) =>
        {
            Interlocked.Increment(ref calls);
            Assert.StartsWith("/route/v1/driving/106.75,10.25;", Uri.UnescapeDataString(request.RequestUri!.PathAndQuery));
            Assert.Contains("overview=simplified&geometries=geojson&alternatives=false&steps=false", request.RequestUri.Query);
            await release.Task.WaitAsync(ct);
            return new(HttpStatusCode.OK) { Content = new StringContent("""
                {"code":"Ok","routes":[{"distance":39960.25,"duration":7200,"geometry":{"type":"LineString","coordinates":[[106.75,10.25],[107.75,11.25]]}}],
                 "waypoints":[{"location":[106.75,10.25],"distance":1},{"location":[107.75,11.25],"distance":2}]}
                """) };
        }));
        using var client = new OsrmRoutingClient(http, new() { BaseUrl = "https://osrm.invalid" });
        var first = client.FindAsync(Origin, Destination, default);
        var second = client.FindAsync(Origin, Destination, default);
        release.SetResult();
        var results = await Task.WhenAll(first, second);
        Assert.All(results, route => Assert.Equal(39960.25m, route.DistanceMeters));
        Assert.All(results, route =>
        {
            Assert.Equal(7200m, route.DurationSeconds);
            Assert.Equal(106.75m, route.Geometry![0][0]);
            Assert.Equal(2m, route.Waypoints![1].SnapDistanceMeters);
        });
        Assert.Equal(1, calls);
        await client.FindAsync(Origin, Destination with { Latitude = 12 }, default);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task NoRouteNeverReturnsAZeroFeeDistanceAndIsNotCached()
    {
        var calls = 0;
        using var http = new HttpClient(new StubHandler((_, _) =>
        {
            calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("""{"code":"NoRoute"}""") });
        }));
        using var client = new OsrmRoutingClient(http, new() { BaseUrl = "https://osrm.invalid" });
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var error = await Assert.ThrowsAsync<BusinessRuleException>(() => client.FindAsync(Origin, Destination, default));
            Assert.Contains("không tìm được tuyến", error.Message);
        }
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task TimeoutProducesActionableError()
    {
        using var http = new HttpClient(new StubHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("Mock should have been cancelled.");
        }));
        using var client = new OsrmRoutingClient(http, new() { BaseUrl = "https://osrm.invalid", TimeoutSeconds = 1 });
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => client.FindAsync(Origin, Destination, default));
        Assert.Contains("quá thời gian", error.Message);
    }

    [Theory]
    [InlineData("{", "Không đọc được kết quả định tuyến")]
    [InlineData("""{"code":"Ok","routes":[{"distance":0,"duration":10}]}""", "không trả về tuyến đường hợp lệ")]
    public async Task InvalidRoutePayloadIsRejected(string payload, string message)
    {
        using var http = new HttpClient(new StubHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload) })));
        using var client = new OsrmRoutingClient(http, new() { BaseUrl = "https://osrm.invalid" });

        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => client.FindAsync(Origin, Destination, default));
        Assert.Contains(message, error.Message);
    }


    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
