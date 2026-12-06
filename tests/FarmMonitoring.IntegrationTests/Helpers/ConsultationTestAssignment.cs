using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

internal static class ConsultationTestAssignment
{
    internal static async Task<string> CreateEngineerAsync(ApiFactory factory, HttpClient admin)
    {
        var email = $"consultation-{Guid.NewGuid():N}@example.com";
        using var response = await factory.CreateFixtureUserAsync(admin,
            new { email, fullName = "Consultation engineer", password = "Test-password-123!", roles = new[] { "FarmEngineer" } });
        response.EnsureSuccessStatusCode();
        return email;
    }

    internal static async Task<int> EngineerIdAsync(HttpClient engineer) =>
        (await engineer.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("data").GetProperty("id").GetInt32();

    internal static async Task AssignAsync(HttpClient admin, HttpClient engineer, string lead)
    {
        var engineerId = await EngineerIdAsync(engineer);
        using var response = await admin.PostAsJsonAsync(lead + "/assign", new { engineerId });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        await AcceptAsync(engineer, lead, response);
    }

    internal static async Task AcceptAsync(HttpClient engineer, string lead, HttpResponseMessage assignment)
    {
        var id = (await assignment.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data")
            .GetProperty("assignment").GetProperty("id").GetInt32();
        using var accepted = await engineer.PostAsJsonAsync(lead + "/assignment-response", new { assignmentId = id, accept = true });
        Assert.True(accepted.IsSuccessStatusCode, await accepted.Content.ReadAsStringAsync());
    }

    // Downstream tests start after the AE has begun the field survey. SiteVisitTests covers the transitions.
    internal static async Task SeedStartedSurveyVisitAsync(ApiFactory factory, int consultationId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var lead = await db.Consultations.SingleAsync(x => x.Id == consultationId);
        var engineerId = lead.EngineerId ?? throw new InvalidOperationException("Assign the consultation first.");
        var now = DateTimeOffset.UtcNow;
        lead.Channel = "ON_SITE";
        db.Set<SiteVisitProposal>().Add(new()
        {
            ConsultationId = consultationId, Revision = 1, Channel = "ON_SITE", CreatedBy = engineerId,
            CreatedAt = now.AddHours(-3), ProposedAt = now.AddMinutes(-5), AmountVnd = 0,
            PricingMethod = "CALCULATED", ReviewStatus = "APPROVED", ReviewedAt = now.AddHours(-2),
            ScheduledAt = now.AddHours(-2), DepartedAt = now.AddHours(-1), ArrivedAt = now.AddMinutes(-5),
            SurveyStartedAt = now.AddMinutes(-4), WorkStatus = "SURVEYING", WorkEngineerId = engineerId,
            ArrivalEvidenceJson = """[{"contentType":"image/png","dataBase64":"iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII="}]"""
        });
        await db.SaveChangesAsync();
    }
}
