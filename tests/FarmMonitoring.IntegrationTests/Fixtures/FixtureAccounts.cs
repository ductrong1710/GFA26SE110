using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Features.Auth;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

internal static class FixtureAccounts
{
    internal static async Task<HttpResponseMessage> CreateFixtureUserAsync<T>(this ApiFactory factory, HttpClient admin, T fixture)
    {
        var input = JsonSerializer.SerializeToElement(fixture, JsonSerializerOptions.Web);
        var email = input.GetProperty("email").GetString()!;
        var response = await admin.PostAsJsonAsync("/api/users",
            new { email, fullName = input.GetProperty("fullName"), roles = input.GetProperty("roles") });
        if (!response.IsSuccessStatusCode) return response;

        // Unrelated workflow tests need a signed-in user. Exercise email delivery in the account tests.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.AsNoTracking().SingleAsync(x => x.Email == email.Trim().ToLowerInvariant());
        var token = scope.ServiceProvider.GetRequiredService<IAccountSetupToken>().Create(user);
        using var reset = await admin.PostAsJsonAsync("/api/auth/reset-password",
            new { token, newPassword = input.GetProperty("password").GetString() });
        reset.EnsureSuccessStatusCode();
        return response;
    }
}
