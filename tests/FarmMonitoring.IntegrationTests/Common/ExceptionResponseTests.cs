using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public class ExceptionResponseTests(ApiFactory factory)
{
    [Fact]
    public async Task Infrastructure_failure_returns_generic_error_without_internal_details()
    {
        await using var failing = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAuthRepository>();
            services.AddScoped<IAuthRepository, FailingRepository>();
        }));
        using var client = failing.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email = "admin@example.com", password = "test" });
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var content = await response.Content.ReadAsStringAsync();
        var body = JsonSerializer.Deserialize<JsonElement>(content);
        Assert.False(body.GetProperty("success").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("traceId").GetString()));
        Assert.DoesNotContain("internal-database-detail", content);
        Assert.False(body.TryGetProperty("stackTrace", out _));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Access_check_only_ignores_cancellation_for_disconnected_requests(bool disconnected)
    {
        var options = factory.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);
        var scheme = new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler));
        using var services = new ServiceCollection().AddSingleton<IAuthRepository, FailingRepository>().BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services, RequestAborted = new CancellationToken(disconnected) };
        var context = new TokenValidatedContext(http, scheme, options)
        {
            Principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "1")], scheme.Name))
        };

        if (disconnected)
        {
            await options.Events.TokenValidated(context);
            Assert.True(context.Result?.None);
        }
        else
        {
            await Assert.ThrowsAsync<OperationCanceledException>(() => options.Events.TokenValidated(context));
        }
        Assert.Empty(http.Items);
    }

    private sealed class FailingRepository : IAuthRepository
    {
        public Task<User?> GetUserByEmailAsync(string email, CancellationToken ct) => throw new InvalidOperationException("internal-database-detail");
        public Task<AccountAccess?> GetAccessAsync(int id, CancellationToken ct) => throw new OperationCanceledException(ct);
        public Task<User?> GetUserByIdAsync(int id, CancellationToken ct) => throw new NotSupportedException();
        public Task SaveLoginAsync(RefreshToken token, CancellationToken ct) => throw new NotSupportedException();
        public Task<User?> RotateAsync(string hash, RefreshToken replacement, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> RevokeAsync(int id, string hash, CancellationToken ct) => throw new NotSupportedException();
    }
}
