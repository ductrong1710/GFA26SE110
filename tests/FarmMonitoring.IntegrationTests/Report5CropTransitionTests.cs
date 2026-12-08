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
public sealed class Report5CropTransitionTests(ApiFactory factory)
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
    [Theory]
    [InlineData("TC-281", "NEW", "claim", "IN_REVIEW", true)]
    [InlineData("TC-282", "IN_REVIEW", "request-information", "AWAITING_INFORMATION", true)]
    [InlineData("TC-283", "AWAITING_INFORMATION", "reply", "IN_REVIEW", true)]
    [InlineData("TC-284", "IN_REVIEW", "recommend", "IN_REVIEW", true)]
    [InlineData("TC-285", "IN_REVIEW", "resolve", "RESOLVED", true)]
    [InlineData("TC-287", "RESOLVED", "reopen", "IN_REVIEW", true)]
    [InlineData("TC-288", "NEW", "resolve", "NEW", false)]
    [InlineData("TC-289", "AWAITING_INFORMATION", "resolve", "AWAITING_INFORMATION", false)]
    [InlineData("TC-290", "RESOLVED", "request-information", "RESOLVED", false)]
    public async Task Report5_transition(string tc, string from, string action, string expected, bool allowed)
    {
        Assert.StartsWith("TC-", tc);
        using var owner = await Login("owner@example.com");
        using var engineer = await Login("engineer@example.com");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var farm = new Farm { Name = "Report 5 crop " + tc, CreatedAt = DateTimeOffset.UtcNow };
        db.Farms.Add(farm); await db.SaveChangesAsync();
        await factory.AssignFarmAsync(farm.Id, "owner@example.com");
        var row = await Data(await owner.PostAsJsonAsync("/api/crop-condition-reports",
            new { farmId = farm.Id, crop = "Rice", description = "Fixture leaf spots" }));
        var id = row.GetProperty("id").GetInt32();
        var path = $"/api/crop-condition-reports/{id}";
        object Note(int r) => new { expectedRevision = r, content = "Report 5 fixture evidence review" };
        if (from != "NEW") await Data(await engineer.PostAsync(path + "/claim", null));
        if (from == "AWAITING_INFORMATION")
            await Data(await engineer.PostAsJsonAsync(path + "/request-information", Note(2)));
        if (from == "RESOLVED")
        {
            await Data(await engineer.PostAsJsonAsync(path + "/recommend", Note(2)));
            await Data(await engineer.PostAsJsonAsync(path + "/resolve", Note(3)));
        }
        var before = await Data(await owner.GetAsync(path));
        Assert.Equal(from, before.GetProperty("status").GetString());
        var revision = before.GetProperty("revision").GetInt32();
        var history = await db.CropConsultationUpdates.CountAsync(x => x.ReportId == id);
        using var response = action == "claim" ? await engineer.PostAsync(path + "/claim", null)
            : await (action == "reply" ? owner : engineer).PostAsJsonAsync(path + "/" + action, Note(revision));
        if (allowed) response.EnsureSuccessStatusCode();
        else Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Conflict, HttpStatusCode.Forbidden, HttpStatusCode.UnprocessableEntity });
        var after = await Data(await owner.GetAsync(path));
        Assert.Equal(expected, after.GetProperty("status").GetString());
        Assert.Equal(revision + (allowed ? 1 : 0), after.GetProperty("revision").GetInt32());
        Assert.Equal(history + (allowed ? 1 : 0), await db.CropConsultationUpdates.CountAsync(x => x.ReportId == id));
    }
}
