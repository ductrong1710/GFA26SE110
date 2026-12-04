using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Features.CropFlex;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public sealed class CropFlexPolicyTests
{
    private const string Path = "/api/admin/crop-flex-policies";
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
        var seed = await Read<CropFlexPolicy>(admin.GetAsync(Current));
        Assert.Equal("CROPFLEX-1", seed.VersionCode);
        Assert.Equal(new CropFlexPackages(new(500, 2000, 2), new(1000, 5000, 3), new(1500, 10000, 3)), seed.Packages);
        Assert.Null(seed.CreatedByUserId);
        Assert.Equal(seed, Assert.Single(await Read<CropFlexPolicy[]>(admin.GetAsync(Path))));
        var travel = await Read<JsonElement>(admin.GetAsync("/api/admin/travel-fee-policies"));
        var update = new UpdateCropFlexPolicy(1, seed.Packages.Basic with { PackageRateBps = 600 },
            seed.Packages.Standard, seed.Packages.Premium, "Điều chỉnh kiểm thử");
        var technical = await Read<JsonElement>(admin.GetAsync("/api/admin/technical-fee-policies"));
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
            update with { ChangeReason = "" }, update with { ExpectedVersion = 0 }, update with { Basic = null },
            update with { Basic = new(0, 2000, 2) }, update with { Basic = new(10001, 2000, 2) },
            update with { Basic = new(500, 0, 2) }, update with { Basic = new(500, 10001, 2) },
            update with { Basic = new(500, 2000, 0) }, update with { Basic = new(500, 2000, -1) },
            update with { Basic = new(1000, 2000, 2) }, update with { Basic = new(500, 5000, 2) },
            update with { Basic = new(500, 2000, 4) } })
            await AssertStatus(HttpStatusCode.BadRequest, admin.PutAsJsonAsync(Current, invalid));
        foreach (var basic in new object[] {
            new { packageRateBps = 500.5, supportRateBps = 2000, supportMultiplier = 2 },
            new { packageRateBps = 500, supportRateBps = 2000, supportMultiplier = 2.5 },
            new { packageRateBps = "500", supportRateBps = 2000, supportMultiplier = 2 } })
            await AssertStatus(HttpStatusCode.BadRequest, admin.PutAsJsonAsync(Current, new {
                update.ExpectedVersion, basic, update.Standard, update.Premium, update.ChangeReason }));
        Assert.Equal(seed, Assert.Single(await Read<CropFlexPolicy[]>(admin.GetAsync(Path))));
        await AssertStatus(HttpStatusCode.NotFound, admin.PutAsJsonAsync(Path + "/1", update));
        await AssertStatus(HttpStatusCode.NotFound, admin.DeleteAsync(Path + "/1"));

        await StartRace();
        var current = await Read<CropFlexPolicy>(admin.GetAsync(Current));
        Assert.Equal("CROPFLEX-2", current.VersionCode);
        Assert.NotNull(current.UpdatedByName);
        Assert.Contains(current.Packages.Basic.PackageRateBps, new[] { 600, 700 });
        Assert.Equal(seed.Packages.Standard, current.Packages.Standard);
        Assert.Equal(seed.Packages.Premium, current.Packages.Premium);
        await AssertStatus(HttpStatusCode.Conflict, admin.PutAsJsonAsync(Current, update));
        Assert.Equal(new[] { current, seed }, await Read<CropFlexPolicy[]>(admin.GetAsync(Path)));
        var same = update with { ExpectedVersion = 2, Basic = current.Packages.Basic };
        Assert.Equal(current, await Read<CropFlexPolicy>(admin.PutAsJsonAsync(Current, same)));

        await db.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION crop_flex_test_rollback() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'technical fee test rollback'; END;
            $$;
            CREATE TRIGGER crop_flex_test_rollback AFTER INSERT ON crop_flex_policy_versions
            FOR EACH ROW EXECUTE FUNCTION crop_flex_test_rollback();
            """);
        var next = same with { Basic = new(800, 2000, 2) };
        await AssertStatus(HttpStatusCode.InternalServerError, admin.PutAsJsonAsync(Current, next));
        Assert.Equal(new[] { current, seed }, await Read<CropFlexPolicy[]>(admin.GetAsync(Path)));
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER crop_flex_test_rollback ON crop_flex_policy_versions");
        var recovered = await Read<CropFlexPolicy>(admin.PutAsJsonAsync(Current, next));
        Assert.Equal("CROPFLEX-3", recovered.VersionCode);
        Assert.Equal(800, recovered.Packages.Basic.PackageRateBps);
        Assert.Equal(technical.GetRawText(), (await Read<JsonElement>(admin.GetAsync("/api/admin/technical-fee-policies"))).GetRawText());
        Assert.Equal(travel.GetRawText(), (await Read<JsonElement>(admin.GetAsync("/api/admin/travel-fee-policies"))).GetRawText());

        async Task StartRace()
        {
            var outcomes = await Task.WhenAll(admin.PutAsJsonAsync(Current, update),
                second.PutAsJsonAsync(Current, update with { Basic = new(700, 2000, 2) })).WaitAsync(TimeSpan.FromSeconds(20));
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
