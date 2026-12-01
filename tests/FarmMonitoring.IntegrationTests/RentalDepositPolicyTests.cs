using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public sealed class RentalDepositPolicyTests
{
    private const string Path = "/api/admin/rental-deposit-policies";
    private const string Password = "Test-password-123!";

    [Fact]
    public async Task Schema75_upgrade_seeds_default_policy()
    {
        await using var fixture = new ApiFactory { InitialMigration = "20261130063753_RentalStockHolds" };
        await fixture.InitializeAsync();
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(75, (await db.Database.GetAppliedMigrationsAsync()).Count());
            await db.GetService<IMigrator>().MigrateAsync();
            var policy = await db.Set<RentalDepositPolicyVersion>().SingleAsync();
            Assert.Equal(1, policy.Id);
            Assert.Equal(3000, policy.RateBps);
            Assert.Null(policy.CreatedByUserId);
        }
        using var admin = await Login(fixture, "admin@example.com");
        Assert.Equal(3000, (await Read<RentalDepositPolicy>(admin.GetAsync(Path + "/current"))).RateBps);
    }

    [Fact]
    public async Task Seeds_thirty_percent_and_restricts_validated_versioned_updates_to_admin()
    {
        await using var fixture = new ApiFactory();
        await fixture.InitializeAsync();
        using var admin = await Login(fixture, "admin@example.com");
        using var guest = fixture.CreateApiClient();
        var seed = await Read<RentalDepositPolicy>(admin.GetAsync(Path + "/current"));
        Assert.Equal(1, seed.Id);
        Assert.Equal("DEPOSIT-1", seed.VersionCode);
        Assert.Equal(3000, seed.RateBps);
        Assert.Equal(seed, Assert.Single(await Read<RentalDepositPolicy[]>(admin.GetAsync(Path))));

        var next = new UpdateRentalDepositPolicy(seed.Id, 4500, "Điều chỉnh tỷ lệ");
        await AssertStatus(HttpStatusCode.Unauthorized, guest.PutAsJsonAsync(Path + "/current", next));
        using (var engineer = await Login(fixture, "engineer@example.com"))
            await AssertStatus(HttpStatusCode.Forbidden, engineer.PutAsJsonAsync(Path + "/current", next));
        foreach (var invalid in new[] { next with { RateBps = 0 }, next with { RateBps = 10001 },
                     next with { ExpectedVersion = 0 }, next with { ChangeReason = " " } })
            await AssertStatus(HttpStatusCode.BadRequest, admin.PutAsJsonAsync(Path + "/current", invalid));

        var updated = await Read<RentalDepositPolicy>(admin.PutAsJsonAsync(Path + "/current", next));
        Assert.Equal(2, updated.Id);
        Assert.Equal(4500, updated.RateBps);
        Assert.Equal(new[] { updated, seed }, await Read<RentalDepositPolicy[]>(admin.GetAsync(Path)));
        await AssertStatus(HttpStatusCode.Conflict, admin.PutAsJsonAsync(Path + "/current", next));
    }

    private static async Task<HttpClient> Login(ApiFactory fixture, string email)
    {
        var client = fixture.CreateApiClient();
        var session = await Read<JsonElement>(client.PostAsJsonAsync("/api/auth/login", new { email, password = Password }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("accessToken").GetString());
        return client;
    }

    private static async Task<T> Read<T>(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("data").Deserialize<T>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    private static async Task AssertStatus(HttpStatusCode expected, Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.True(response.StatusCode == expected, $"Expected {expected}, got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }
}
