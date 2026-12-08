using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Report 5")]
public sealed class Report5SeasonAndScopeTests(ApiFactory factory)
{
    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }
    private async Task<HttpClient> Login(string email)
    {
        var client = factory.CreateApiClient();
        var response = await Data(await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", response.GetProperty("accessToken").GetString()); return client;
    }
    private async Task<Farm> FarmForOwner(AppDbContext db)
    {
        var farm = new Farm { Name = "R5 scope " + Guid.NewGuid().ToString("N"), CreatedAt = DateTimeOffset.UtcNow };
        db.Farms.Add(farm); await db.SaveChangesAsync(); await factory.AssignFarmAsync(farm.Id, "owner@example.com");
        return farm;
    }
    [Fact]
    public async Task TC_219_missing_season_outcome_stays_unknown()
    {
        using var owner = await Login("owner@example.com"); using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>(); var farm = await FarmForOwner(db);
        var row = await Data(await owner.PostAsJsonAsync("/api/crop-seasons", new { farmId = farm.Id, crop = "Rice", name = "R5 unknown results" }));
        var path = "/api/crop-seasons/" + row.GetProperty("id").GetInt32();
        var outcome = await Data(await owner.PostAsJsonAsync(path + "/complete", new { expectedRevision = 1 }));
        Assert.Equal("COMPLETED", outcome.GetProperty("status").GetString());
        foreach (var field in new[] { "yieldKg", "totalCostVnd", "revenueVnd", "endDate" })
            Assert.Equal(JsonValueKind.Null, outcome.GetProperty(field).ValueKind);
        var actual = await Data(await owner.GetAsync(path));
        Assert.Equal(JsonValueKind.Null, actual.GetProperty("yieldKg").ValueKind);
    }

    [Fact]
    public async Task TC_220_case_reuses_scoped_season_and_optional_context()
    {
        using var owner = await Login("owner@example.com"); using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>(); var farm = await FarmForOwner(db);
        var season = await Data(await owner.PostAsJsonAsync("/api/crop-seasons", new { farmId = farm.Id, crop = "Rice", name = "R5 existing season" }));
        var seasonId = season.GetProperty("id").GetInt32();
        var row = await Data(await owner.PostAsJsonAsync("/api/crop-condition-reports", new { farmId = farm.Id, cropSeasonId = seasonId, crop = "Rice", description = "Fixture observed leaf spots" }));
        Assert.Equal(seasonId, row.GetProperty("linkedSeason").GetProperty("id").GetInt32());
        var second = await Data(await owner.PostAsJsonAsync("/api/crop-condition-reports", new { farmId = farm.Id, crop = "Rice", description = "Fixture unlinked observation" }));
        Assert.Equal("NEW", second.GetProperty("status").GetString());
    }

    [Fact]
    public async Task TC_222_invalid_journal_inputs_do_not_write()
    {
        using var owner = await Login("owner@example.com"); using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>(); var farm = await FarmForOwner(db);
        var season = await Data(await owner.PostAsJsonAsync("/api/crop-seasons", new { farmId = farm.Id, crop = "Rice", name = "R5 journal" }));
        var id = season.GetProperty("id").GetInt32(); var path = $"/api/crop-seasons/{id}/activities";
        var request = new { expectedRevision = 1, date = "2026-11-02", type = "HARVEST_ESTIMATE", description = "Fixture unsupported type", costVnd = 0m };
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync(path, request)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync(path, request with { type = "WATERING", costVnd = -1m })).StatusCode);
        Assert.False(await db.CultivationActivities.AnyAsync(x => x.SeasonId == id));
        Assert.Equal(1, (await Data(await owner.GetAsync($"/api/crop-seasons/{id}"))).GetProperty("revision").GetInt32());
    }

    [Fact]
    public async Task TC_223_unrelated_owner_cannot_write_journal()
    {
        using var owner = await Login("owner@example.com"); using var admin = await Login("admin@example.com"); using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>(); var farm = await FarmForOwner(db);
        var season = await Data(await owner.PostAsJsonAsync("/api/crop-seasons", new { farmId = farm.Id, crop = "Rice", name = "R5 private season" }));
        var id = season.GetProperty("id").GetInt32(); var path = $"/api/crop-seasons/{id}/activities";
        var email = $"r5-stranger-{Guid.NewGuid():N}@example.com";
        (await factory.CreateFixtureUserAsync(admin, new { email, fullName = "Fixture outsider", password = "Test-password-123!", roles = new[] { "FarmOwner" } })).EnsureSuccessStatusCode();
        using var stranger = await Login(email);
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.PostAsJsonAsync(path, new { expectedRevision = 1, date = "2026-11-02", type = "WATERING", description = "Unauthorized journal" })).StatusCode);
        Assert.False(await db.CultivationActivities.AnyAsync(x => x.SeasonId == id));
    }

    [Fact]
    public async Task TC_244_authenticated_wrong_scope_is_denied()
    {
        using var owner = await Login("owner@example.com"); using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var privateFarm = new Farm { Name = "R5 private", CreatedAt = DateTimeOffset.UtcNow };
        db.Farms.Add(privateFarm); await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/farms/{privateFarm.Id}")).StatusCode);
        var list = await Data(await owner.GetAsync("/api/farms"));
        Assert.DoesNotContain(list.EnumerateArray(), f => f.GetProperty("id").GetInt32() == privateFarm.Id);
    }

    [Fact]
    public async Task TC_245_valid_role_does_not_override_revoked_membership()
    {
        using var owner = await Login("owner@example.com"); using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>(); var farm = await FarmForOwner(db);
        (await owner.GetAsync($"/api/farms/{farm.Id}")).EnsureSuccessStatusCode();
        await db.UserFarms.Where(x => x.FarmId == farm.Id).ExecuteDeleteAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/farms/{farm.Id}")).StatusCode);
        (await owner.GetAsync("/api/auth/me")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task TC_253_other_notification_is_not_read_or_changed()
    {
        using var owner = await Login("owner@example.com"); using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = await db.Users.Where(u => u.Email == "admin@example.com").Select(u => u.Id).SingleAsync();
        var row = new Notification { UserId = userId, Channel = NotificationChannel.WEB, CreatedAt = DateTimeOffset.UtcNow, Status = NotificationStatus.UNREAD, Subject = "Fixture private", Message = "Private fixture" };
        db.Notifications.Add(row); await db.SaveChangesAsync();
        var feed = await Data(await owner.GetAsync("/api/notifications?feed=true"));
        Assert.DoesNotContain(feed.GetProperty("items").EnumerateArray(), x => x.GetProperty("id").GetInt32() == row.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PatchAsync($"/api/notifications/{row.Id}/read", null)).StatusCode);
        Assert.Equal(NotificationStatus.UNREAD, (await db.Notifications.AsNoTracking().SingleAsync(n => n.Id == row.Id)).Status);
    }
}
