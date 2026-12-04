using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Features.TechnicalFees;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public sealed class TechnicalFeePolicyTests
{
    private const string Path = "/api/admin/technical-fee-policies";
    private const string Current = Path + "/current";
    private const string Password = "Test-password-123!";

    [Fact]
    public async Task Seed_permissions_validation_publication_conflict_and_rollback_preserve_history_and_travel()
    {
        await using var fixture = new ApiFactory();
        await fixture.InitializeAsync();
        using var admin = await Login(fixture, "admin@example.com");
        using var guest = fixture.CreateApiClient();
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var adminRole = await db.Set<Role>().SingleAsync(role => role.Name == "FarmAdministrator");
        var techRole = await db.Set<Role>().SingleAsync(role => role.Name == "Technician");
        foreach (var (email, role) in new[] { ("second@example.com", adminRole), ("tech@example.com", techRole) })
        {
            var user = new User { Email = email, FullName = email, IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
            user.PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordService>().Hash(user, Password);
            user.UserRoles.Add(new() { RoleId = role.Id });
            db.Add(user);
        }
        await db.SaveChangesAsync();
        using var second = await Login(fixture, "second@example.com");
        var seed = await Read<TechnicalFeePolicy>(admin.GetAsync(Current));
        Assert.Equal("TECH-1", seed.VersionCode);
        Assert.Equal(new TechnicalFeeRates(15000, 30000, 25000, 50000), seed.Rates);
        Assert.Null(seed.CreatedByUserId);
        Assert.Equal(seed, Assert.Single(await Read<TechnicalFeePolicy[]>(admin.GetAsync(Path))));
        var travel = await Read<JsonElement>(admin.GetAsync("/api/admin/travel-fee-policies"));
        var update = new UpdateTechnicalFeePolicy(1, 20000, 30000, 25000, 50000, "Điều chỉnh kiểm thử");
        await AssertStatus(HttpStatusCode.Unauthorized, guest.GetAsync(Path));
        await AssertStatus(HttpStatusCode.Unauthorized, guest.PutAsJsonAsync(Current, update));
        foreach (var email in new[] { "engineer@example.com", "owner@example.com", "tech@example.com" })
        {
            using var actor = await Login(fixture, email);
            await AssertStatus(HttpStatusCode.Forbidden, actor.GetAsync(Current));
            await AssertStatus(HttpStatusCode.Forbidden, actor.GetAsync(Path));
            await AssertStatus(HttpStatusCode.Forbidden, actor.PutAsJsonAsync(Current, update));
        }
        foreach (var invalid in new[] {
            update with { ChangeReason = "   " }, update with { ChangeReason = new string('x', 501) },
            update with { ExpectedVersion = 0 }, update with { RemovalUnitPriceVnd = null },
            update with { InstallationUnitPriceVnd = -1 },
            update with { ConfigurationUnitPriceVnd = TechnicalFeeCalculator.MaximumAmountVnd + 1 } })
            await AssertStatus(HttpStatusCode.BadRequest, admin.PutAsJsonAsync(Current, invalid));
        await AssertStatus(HttpStatusCode.BadRequest, admin.PutAsJsonAsync(Current, new { expectedVersion = 1, removalUnitPriceVnd = 1.5 }));
        await AssertStatus(HttpStatusCode.BadRequest, admin.PutAsJsonAsync(Current, new { expectedVersion = 1, removalUnitPriceVnd = "15000" }));
        Assert.Equal(seed, Assert.Single(await Read<TechnicalFeePolicy[]>(admin.GetAsync(Path))));
        await AssertStatus(HttpStatusCode.NotFound, admin.PutAsJsonAsync(Path + "/1", update));
        await AssertStatus(HttpStatusCode.NotFound, admin.DeleteAsync(Path + "/1"));

        await StartRace();
        var current = await Read<TechnicalFeePolicy>(admin.GetAsync(Current));
        Assert.Equal("TECH-2", current.VersionCode);
        Assert.NotNull(current.UpdatedByName);
        Assert.Contains(current.Rates.RemovalUnitPriceVnd, new long[] { 20000, 21000 });
        Assert.Equal(new[] { current, seed }, await Read<TechnicalFeePolicy[]>(admin.GetAsync(Path)));
        var same = update with { ExpectedVersion = 2, RemovalUnitPriceVnd = current.Rates.RemovalUnitPriceVnd };
        Assert.Equal(current, await Read<TechnicalFeePolicy>(admin.PutAsJsonAsync(Current, same)));

        await db.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION technical_fee_test_rollback() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'technical fee test rollback'; END;
            $$;
            CREATE TRIGGER technical_fee_test_rollback AFTER INSERT ON technical_fee_policy_versions
            FOR EACH ROW EXECUTE FUNCTION technical_fee_test_rollback();
            """);
        var next = same with { RemovalUnitPriceVnd = 0 };
        await AssertStatus(HttpStatusCode.InternalServerError, admin.PutAsJsonAsync(Current, next));
        Assert.Equal(new[] { current, seed }, await Read<TechnicalFeePolicy[]>(admin.GetAsync(Path)));
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER technical_fee_test_rollback ON technical_fee_policy_versions");
        var recovered = await Read<TechnicalFeePolicy>(admin.PutAsJsonAsync(Current, next));
        Assert.Equal("TECH-3", recovered.VersionCode);
        Assert.Equal(0, recovered.Rates.RemovalUnitPriceVnd);
        Assert.Equal(travel.GetRawText(), (await Read<JsonElement>(admin.GetAsync("/api/admin/travel-fee-policies"))).GetRawText());

        async Task StartRace()
        {
            var outcomes = await Task.WhenAll(admin.PutAsJsonAsync(Current, update),
                second.PutAsJsonAsync(Current, update with { RemovalUnitPriceVnd = 21000 })).WaitAsync(TimeSpan.FromSeconds(20));
            foreach (var response in outcomes)
            {
                Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict, await response.Content.ReadAsStringAsync());
            }
            Assert.Single(outcomes, response => response.StatusCode == HttpStatusCode.OK);
            Assert.Single(outcomes, response => response.StatusCode == HttpStatusCode.Conflict);
            foreach (var response in outcomes) response.Dispose();
        }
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
