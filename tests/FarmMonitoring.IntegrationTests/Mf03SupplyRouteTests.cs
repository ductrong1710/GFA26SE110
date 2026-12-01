using System.Net;
using System.Net.Http.Json;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class Mf03SupplyRouteTests(ApiFactory factory)
{
    [Theory]
    [InlineData("review", HttpStatusCode.Unauthorized)]
    [InlineData("receive", HttpStatusCode.Unauthorized)]
    [InlineData("return", HttpStatusCode.Unauthorized)]
    [InlineData("unsupported", HttpStatusCode.NotFound)]
    public async Task Supply_route_starts_and_only_matches_supported_operations(string operation, HttpStatusCode expected)
    {
        using var client = factory.CreateApiClient();
        using var response = await client.PostAsJsonAsync(
            $"/api/service-jobs/1/supply-requests/1/{operation}",
            new { expectedRevision = 1, approve = true, note = "Route regression" });
        Assert.Equal(expected, response.StatusCode);
    }
}
