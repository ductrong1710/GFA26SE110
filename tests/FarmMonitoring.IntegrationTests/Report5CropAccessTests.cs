using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;
[Collection("PostgreSQL Report 5")]
public sealed class Report5CropAccessTests(ApiFactory factory)
{
    private async Task<HttpClient> Login(string email)
    {
        var client = factory.CreateApiClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" }); response.EnsureSuccessStatusCode();
        var data = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", data.GetProperty("accessToken").GetString()); return client;
    }
    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }
    private async Task<(int FarmId, string Path, int SeasonId)> CreateCase(HttpClient owner, bool withSeason = false)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var farm = new Farm { Name = "R5 crop fixture " + Guid.NewGuid().ToString("N"), CreatedAt = DateTimeOffset.UtcNow };
        db.Farms.Add(farm); await db.SaveChangesAsync();
        await factory.AssignFarmAsync(farm.Id, "owner@example.com");
        int? seasonId = null;
        if (withSeason)
            seasonId = (await Data(await owner.PostAsJsonAsync("/api/crop-seasons", new { farmId = farm.Id, name = "Fixture season", crop = "Rice" }))).GetProperty("id").GetInt32();
        var row = await Data(await owner.PostAsJsonAsync("/api/crop-condition-reports", new { farmId = farm.Id, cropSeasonId = seasonId, crop = "Rice", description = "Yellow leaves", observedAt = DateTimeOffset.UtcNow.AddHours(-1).ToString("O") }));
        return (farm.Id, "/api/crop-condition-reports/" + row.GetProperty("id").GetInt32(), seasonId ?? 0);
    }
    private static object Note(int revision, string content = "Manual engineer review") => new { expectedRevision = revision, content };
    private async Task<HttpClient> OtherEngineer(HttpClient admin)
    {
        var email = $"r5-other-engineer-{Guid.NewGuid():N}@example.com";
        (await factory.CreateFixtureUserAsync(admin, new { email, fullName = "Fixture engineer", password = "Test-password-123!", roles = new[] { "FarmEngineer" } })).EnsureSuccessStatusCode();
        return await Login(email);
    }

    [Fact]
    public async Task TC_069_invalid_evidence_cannot_create_case()
    {
        using var owner = await Login("owner@example.com");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var farm = new Farm { Name = "R5 crop intake" }; db.Farms.Add(farm); await db.SaveChangesAsync();
        await factory.AssignFarmAsync(farm.Id, "owner@example.com");
        var count = await db.CropConditionReports.CountAsync(x => x.FarmId == farm.Id);
        var result = await owner.PostAsJsonAsync("/api/crop-condition-reports", new { farmId = farm.Id, crop = "Rice", description = "Yellow leaves", observedAt = DateTimeOffset.UtcNow.AddHours(-1).ToString("O"), sensorChannelIds = new[] { int.MaxValue } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, result.StatusCode);
        Assert.Equal(count, await db.CropConditionReports.CountAsync(x => x.FarmId == farm.Id));
    }

    [Fact]
    public async Task TC_072_only_assigned_engineer_may_recommend()
    {
        using var owner = await Login("owner@example.com"); using var engineer = await Login("engineer@example.com"); using var admin = await Login("admin@example.com");
        using var outsider = await OtherEngineer(admin);
        var (_, path, _) = await CreateCase(owner);
        await Data(await engineer.PostAsync(path + "/claim", null));
        await Data(await engineer.GetAsync(path));
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PostAsJsonAsync(path + "/recommend", Note(2))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(path + "/recommend", Note(2))).StatusCode);
        var prior = await Data(await owner.GetAsync(path)); Assert.Equal(2, prior.GetProperty("revision").GetInt32());
        await Data(await engineer.PostAsJsonAsync(path + "/recommend", Note(2)));
        var detail = await Data(await owner.GetAsync(path));
        Assert.Equal(3, detail.GetProperty("revision").GetInt32());
        Assert.Equal("RECOMMENDED", detail.GetProperty("updates").EnumerateArray().Last().GetProperty("action").GetString());
    }

    [Fact]
    public async Task TC_074_followup_and_reopen_preserve_history()
    {
        using var owner = await Login("owner@example.com"); using var engineer = await Login("engineer@example.com");
        var (_, path, _) = await CreateCase(owner);
        await Data(await engineer.PostAsync(path + "/claim", null));
        await Data(await engineer.PostAsJsonAsync(path + "/recommend", Note(2)));
        await Data(await engineer.PostAsJsonAsync(path + "/resolve", Note(3)));
        await Data(await owner.PostAsJsonAsync(path + "/follow-ups", new { expectedRevision = 4, type = "NOT_IMPROVED", content = "Still yellow" }));
        var before = await Data(await owner.GetAsync(path));
        Assert.Equal("RESOLVED", before.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(path + "/reopen", Note(5))).StatusCode);
        await Data(await engineer.PostAsJsonAsync(path + "/reopen", Note(5)));
        var after = await Data(await owner.GetAsync(path));
        Assert.Equal("IN_REVIEW", after.GetProperty("status").GetString());
        Assert.Equal(before.GetProperty("updates").GetArrayLength() + 1, after.GetProperty("updates").GetArrayLength());
        Assert.Equal(before.GetProperty("updates").EnumerateArray().Select(x => x.ToString()).ToArray(), after.GetProperty("updates").EnumerateArray().Take(before.GetProperty("updates").GetArrayLength()).Select(x => x.ToString()).ToArray());
    }

    [Fact]
    public async Task TC_075_resolving_case_leaves_season_active()
    {
        using var owner = await Login("owner@example.com"); using var engineer = await Login("engineer@example.com");
        var (_, path, season) = await CreateCase(owner, true);
        var before = await Data(await owner.GetAsync("/api/crop-seasons/" + season));
        await Data(await engineer.PostAsync(path + "/claim", null));
        await Data(await engineer.PostAsJsonAsync(path + "/recommend", Note(2)));
        await Data(await engineer.PostAsJsonAsync(path + "/resolve", Note(3)));
        var after = await Data(await owner.GetAsync("/api/crop-seasons/" + season));
        Assert.Equal("ACTIVE", after.GetProperty("status").GetString());
        Assert.Equal(before.GetProperty("revision").GetInt32(), after.GetProperty("revision").GetInt32());
    }

    [Fact]
    public async Task TC_092_only_assigned_engineer_requests_and_reopens()
    {
        using var owner = await Login("owner@example.com"); using var engineer = await Login("engineer@example.com"); using var admin = await Login("admin@example.com");
        using var outsider = await OtherEngineer(admin);
        var (_, path, _) = await CreateCase(owner);
        await Data(await engineer.PostAsync(path + "/claim", null));
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PostAsJsonAsync(path + "/request-information", Note(2))).StatusCode);
        await Data(await engineer.PostAsJsonAsync(path + "/request-information", Note(2)));
        await Data(await owner.PostAsJsonAsync(path + "/reply", Note(3, "More details")));
        await Data(await engineer.PostAsJsonAsync(path + "/recommend", Note(4)));
        await Data(await engineer.PostAsJsonAsync(path + "/resolve", Note(5)));
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(path + "/recommend", Note(6))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PostAsJsonAsync(path + "/reopen", Note(6))).StatusCode);
        await Data(await engineer.PostAsJsonAsync(path + "/reopen", Note(6)));
        await Data(await engineer.PostAsJsonAsync(path + "/recommend", Note(7)));
        Assert.Equal("IN_REVIEW", (await Data(await owner.GetAsync(path))).GetProperty("status").GetString());
    }

    [Fact]
    public async Task TC_229_admin_assign_and_claim_have_one_winner()
    {
        using var owner = await Login("owner@example.com"); using var engineer = await Login("engineer@example.com"); using var admin = await Login("admin@example.com");
        var (_, path, _) = await CreateCase(owner);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var engineerId = await db.Users.Where(x => x.Email == "engineer@example.com").Select(x => x.Id).SingleAsync();
        var result = await Task.WhenAll(admin.PostAsJsonAsync(path + "/assign", new { expectedRevision = 1, engineerId }), engineer.PostAsync(path + "/claim", null));
        Assert.Single(result, x => x.IsSuccessStatusCode); Assert.Single(result, x => x.StatusCode == HttpStatusCode.Conflict);
        var row = await Data(await owner.GetAsync(path)); Assert.Equal("IN_REVIEW", row.GetProperty("status").GetString());
        Assert.Equal(engineerId, row.GetProperty("engineerId").GetInt32()); Assert.Equal(2, row.GetProperty("revision").GetInt32());
    }

    [Fact]
    public async Task TC_237_resolve_reopen_do_not_change_season()
    {
        using var owner = await Login("owner@example.com"); using var engineer = await Login("engineer@example.com");
        var (_, path, season) = await CreateCase(owner, true);
        var before = await Data(await owner.GetAsync("/api/crop-seasons/" + season));
        await Data(await engineer.PostAsync(path + "/claim", null));
        await Data(await engineer.PostAsJsonAsync(path + "/recommend", Note(2)));
        await Data(await engineer.PostAsJsonAsync(path + "/resolve", Note(3)));
        await Data(await engineer.PostAsJsonAsync(path + "/reopen", Note(4)));
        var after = await Data(await owner.GetAsync("/api/crop-seasons/" + season));
        Assert.Equal(before.GetProperty("status").GetString(), after.GetProperty("status").GetString());
        Assert.Equal(before.GetProperty("revision").GetInt32(), after.GetProperty("revision").GetInt32());
        Assert.Equal("IN_REVIEW", (await Data(await owner.GetAsync(path))).GetProperty("status").GetString());
    }

    [Fact]
    public async Task TC_238_request_reply_changes_state_and_preserves_history()
    {
        using var owner = await Login("owner@example.com"); using var engineer = await Login("engineer@example.com");
        var (_, path, _) = await CreateCase(owner);
        await Data(await engineer.PostAsync(path + "/claim", null));
        await Data(await engineer.PostAsJsonAsync(path + "/request-information", Note(2)));
        var waiting = await Data(await owner.GetAsync(path)); Assert.Equal("AWAITING_INFORMATION", waiting.GetProperty("status").GetString());
        await Data(await owner.PostAsJsonAsync(path + "/reply", Note(3, "Fixture reply")));
        var review = await Data(await owner.GetAsync(path)); Assert.Equal("IN_REVIEW", review.GetProperty("status").GetString());
        Assert.Equal(4, review.GetProperty("revision").GetInt32());
        Assert.Equal(new[] { "INFORMATION_REQUESTED", "OWNER_REPLIED" }, review.GetProperty("updates").EnumerateArray().TakeLast(2).Select(x => x.GetProperty("action").GetString()).ToArray());
    }

    [Fact]
    public async Task TC_239_review_request_does_not_reopen_case()
    {
        using var owner = await Login("owner@example.com"); using var engineer = await Login("engineer@example.com");
        var (_, path, _) = await CreateCase(owner);
        await Data(await engineer.PostAsync(path + "/claim", null));
        await Data(await engineer.PostAsJsonAsync(path + "/recommend", Note(2)));
        await Data(await engineer.PostAsJsonAsync(path + "/resolve", Note(3)));
        await Data(await owner.PostAsJsonAsync(path + "/follow-ups", new { expectedRevision = 4, type = "NOT_IMPROVED", content = "Still yellow" }));
        var row = await Data(await owner.GetAsync(path));
        Assert.Equal("RESOLVED", row.GetProperty("status").GetString()); Assert.Equal(5, row.GetProperty("revision").GetInt32());
        Assert.Equal("REVIEW_REQUESTED", row.GetProperty("updates").EnumerateArray().Last().GetProperty("action").GetString());
    }

    [Fact]
    public async Task TC_241_resolved_or_stale_recommendation_is_denied()
    {
        using var owner = await Login("owner@example.com"); using var engineer = await Login("engineer@example.com");
        var (_, path, _) = await CreateCase(owner);
        await Data(await engineer.PostAsync(path + "/claim", null));
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(path + "/recommend", Note(1))).StatusCode);
        await Data(await engineer.PostAsJsonAsync(path + "/recommend", Note(2)));
        await Data(await engineer.PostAsJsonAsync(path + "/resolve", Note(3)));
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(path + "/recommend", Note(4))).StatusCode);
        var row = await Data(await owner.GetAsync(path)); Assert.Equal(4, row.GetProperty("revision").GetInt32()); Assert.Equal("RESOLVED", row.GetProperty("status").GetString());
    }

    [Fact]
    public async Task TC_242_unassigned_engineer_cannot_read_or_mutate()
    {
        using var owner = await Login("owner@example.com"); using var engineer = await Login("engineer@example.com"); using var admin = await Login("admin@example.com");
        using var outsider = await OtherEngineer(admin);
        var (_, path, _) = await CreateCase(owner);
        await Data(await engineer.PostAsync(path + "/claim", null));
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PostAsJsonAsync(path + "/recommend", Note(2))).StatusCode);
        Assert.Equal(2, (await Data(await owner.GetAsync(path))).GetProperty("revision").GetInt32());
    }
}
