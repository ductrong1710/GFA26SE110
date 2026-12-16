using System.Net;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public sealed class CropFlexPolicyTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task RetiredPolicyRoutesAreNotExposed()
    {
        using var client = factory.CreateClient();
        const string path = "/api/admin/crop-flex-policies";
        var routes = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();
        Assert.DoesNotContain(routes, route => route.RoutePattern.RawText?.Contains("crop-flex", StringComparison.OrdinalIgnoreCase) == true);
        using var history = await client.GetAsync(path);
        using var current = await client.GetAsync(path + "/current");
        using var update = await client.PutAsync(path + "/current", null);
        Assert.All(new[] { history, current, update }, response =>
            Assert.Contains(response.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed }));
    }
}
