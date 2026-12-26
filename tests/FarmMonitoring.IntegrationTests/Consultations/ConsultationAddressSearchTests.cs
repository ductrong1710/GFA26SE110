using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FarmMonitoring.IntegrationTests;

public sealed class ConsultationAddressSearchTests
{
    private const string TestScheme = "ConsultationSearchTest";
    private const string SearchPath = "/api/consultation-location/search";

    [Fact]
    public async Task SearchValidatesAccessAndReturnsTheApiEnvelope()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.SkipDriverPublication();
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Host=127.0.0.1;Port=1;Database=farm_auth_tests_search_unused;Username=auth_test",
                ["RentalExpiration:Enabled"] = "false",
                ["Jwt:Issuer"] = TestScheme, ["Jwt:Audience"] = TestScheme,
                ["Jwt:SecretKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)),
                ["ConsultationGeocoding:PhotonSearchUrl"] = "https://photon.example/api/",
                ["Monitoring:Enabled"] = "false", ["Email:WorkerEnabled"] = "false",
                ["MaintenanceScheduler:Enabled"] = "false"
            }));
            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication(TestScheme).AddScheme<AuthenticationSchemeOptions, ProbeAuthentication>(TestScheme, _ => { });
                services.AddSingleton<IAuthorizationHandler, ProbeCurrentRole>();
                services.AddHttpClient("ConsultationAddressSearch").ConfigurePrimaryHttpMessageHandler(() => new ProbePhoton());
            });
        });

        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using var anonymous = await client.GetAsync(SearchPath + "?q=Ba+Dinh");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        client.DefaultRequestHeaders.Add("X-Search-Test-Role", RoleNames.FarmOwner);
        using var owner = await client.GetAsync(SearchPath + "?q=Ba+Dinh");
        Assert.Equal(HttpStatusCode.Forbidden, owner.StatusCode);

        client.DefaultRequestHeaders.Remove("X-Search-Test-Role");
        client.DefaultRequestHeaders.Add("X-Search-Test-Role", RoleNames.FarmEngineer);
        using var invalid = await client.GetAsync(SearchPath + "?q=Ba");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var matches = await client.GetFromJsonAsync<ApiResponse<ConsultationAddressMatch[]>>(
            SearchPath + "?q=" + Uri.EscapeDataString("Ba Đình Hà Nội"));
        Assert.NotNull(matches);
        Assert.True(matches.Success);
        Assert.Equal("Ba Đình, Hà Nội, Việt Nam", Assert.Single(matches.Data!).Address);

        var empty = await client.GetFromJsonAsync<ApiResponse<ConsultationAddressMatch[]>>(SearchPath + "?q=unmatched");
        Assert.Empty(empty!.Data!);
        using var failure = await client.GetAsync(SearchPath + "?q=provider-error");
        Assert.Equal(HttpStatusCode.BadGateway, failure.StatusCode);
    }

    private sealed class ProbeAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role = Request.Headers["X-Search-Test-Role"].ToString();
            if (role.Length == 0) return Task.FromResult(AuthenticateResult.NoResult());
            var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], TestScheme));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(user, TestScheme)));
        }
    }

    private sealed class ProbeCurrentRole : AuthorizationHandler<CurrentRoleRequirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, CurrentRoleRequirement requirement)
        {
            if (context.User.Identity?.AuthenticationType == TestScheme && requirement.Roles.Any(context.User.IsInRole))
                context.Succeed(requirement);
            return Task.CompletedTask;
        }
    }

    private sealed class ProbePhoton : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var query = Uri.UnescapeDataString(request.RequestUri!.Query);
            if (query.Contains("q=provider-error&"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            var body = query.Contains("q=Ba Đình Hà Nội&")
                ? """
                  {"features":[{"properties":{"name":"Ba Đình","city":"Hà Nội","country":"Việt Nam","countrycode":"VN"},
                    "geometry":{"coordinates":[105.8364,21.0395]}}]}
                  """
                : """{"features":[]}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }
}
