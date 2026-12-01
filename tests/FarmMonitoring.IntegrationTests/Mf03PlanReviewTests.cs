using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;
[Collection("PostgreSQL Auth")]
public sealed class Mf03PlanReviewTests(ApiFactory factory)
{
    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }
    private async Task<HttpClient> Login(int id)
    {
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var email = await db.Users.Where(x => x.Id == id).Select(x => x.Email).SingleAsync();
        var client = factory.CreateApiClient();
        var login = await Data(await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString()); return client;
    }
    private async Task<int> StartedJob(Mf03Fixture f)
    {
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = new ServiceJob { RentalDeviceAssignmentId = f.AssignmentId, TechnicianId = f.TechnicianBId,
            Status = ServiceJobStatus.IN_PROGRESS, Type = ServiceJobType.REPAIR, ScheduledAt = f.Arrival.AddDays(3),
            ScheduledEndAt = f.Arrival.AddDays(3).AddHours(2), CreatedAt = DateTimeOffset.UtcNow };
        db.ServiceJobs.Add(job); await db.SaveChangesAsync(); return job.Id;
    }
    private static string Plans(int id) => $"/api/operations/service-jobs/{id}/plans";
    private static string Review(int id) => $"/api/operations/service-plans/{id}/review";

    [Fact]
    public async Task Catalog_snapshot_is_stable_and_new_versions_preserve_reviewed_quotes()
    {
        var f = await Mf03Fixture.CreateAsync(factory); var job = await StartedJob(f);
        using var admin = await Login(f.AdminId); using var tech = await Login(f.TechnicianBId); using var other = await Login(f.TechnicianAId);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var catalog = new PublicContent { Kind = PublicContentKind.COMPONENT, Title = "Seal", Body = "Replacement seal", Published = true, ReplacementPriceVnd = 100, Revision = 1 };
        db.PublicContent.Add(catalog); await db.SaveChangesAsync();
        var request = new ProposeServicePlan(1, "Leaking seal; replace seal and inspect", [new(catalog.Id, 2, false, "Leak", UnitPriceVnd: 1)]);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync(Plans(job), request)).StatusCode);
        var proposal = (await Data(await tech.PostAsJsonAsync(Plans(job), request)))[0]; var id = proposal.GetProperty("id").GetInt32();
        Assert.Equal(200, proposal.GetProperty("totalVnd").GetDecimal());
        Assert.Equal(request.Note, proposal.GetProperty("diagnosis").GetString());
        catalog.ReplacementPriceVnd = 900; catalog.Revision = 2; catalog.Published = false; await db.SaveChangesAsync();
        var reviewed = (await Data(await admin.PostAsJsonAsync(Review(id), new ReviewServicePlan(2, true, "Verified contract; charge applies"))))[0];
        Assert.Equal(200, reviewed.GetProperty("totalVnd").GetDecimal());
        Assert.Equal("AWAITING_OWNER", reviewed.GetProperty("status").GetString());
        var oldPrices = reviewed.GetProperty("priceLinesJson").GetString();
        Assert.Equal(1, JsonDocument.Parse(oldPrices!).RootElement[0].GetProperty("priceRevision").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(Review(id), new ReviewServicePlan(3, true, "Cannot rewrite approved quote", []))).StatusCode);
        var replacement = new ProposeServicePlan(3, "Revised diagnosis: clean without parts", [], SupersedesId: id);
        var versions = await Data(await tech.PostAsJsonAsync(Plans(job), replacement));
        Assert.Equal(2, versions[0].GetProperty("version").GetInt32());
        Assert.Equal(id, versions[0].GetProperty("supersedesId").GetInt32());
        Assert.Equal("SUPERSEDED", versions[1].GetProperty("status").GetString());
        Assert.Equal(oldPrices, versions[1].GetProperty("priceLinesJson").GetString());
        Assert.Equal(JsonValueKind.Null, versions[0].GetProperty("ownerApprovedAt").ValueKind);
        var latest = versions[0].GetProperty("id").GetInt32();
        await Data(await admin.PostAsJsonAsync(Review(latest), new ReviewServicePlan(4, false, "Need further diagnosis")));
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(Plans(job), replacement with { ExpectedRevision = 5, SupersedesId = id })).StatusCode);
        Assert.Equal(2, await db.ServicePlans.CountAsync(x => x.JobId == job));
    }

    [Fact]
    public async Task Admin_prices_warranty_evidence_and_concurrent_review_are_enforced()
    {
        var f = await Mf03Fixture.CreateAsync(factory); var job = await StartedJob(f);
        using var admin = await Login(f.AdminId); using var tech = await Login(f.TechnicianBId); using var owner = await Login(f.OwnerAId);
        var labor = new PlanPriceLine(0, 2, false, "Bench repair", "LABOR", "Labor");
        var proposal = new ProposeServicePlan(1, "Controller fault; repair", [labor]);
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PostAsJsonAsync(Plans(job), proposal with { ExpectedRevision = int.MaxValue })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.PostAsJsonAsync(Plans(job), proposal with { Lines = [labor with { Warranty = true }] })).StatusCode);
        var plan = (await Data(await tech.PostAsJsonAsync(Plans(job), proposal)))[0]; var id = plan.GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(Review(id), new ReviewServicePlan(2, true, "Owner cannot review"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(Review(id), new ReviewServicePlan(2, true, "Missing explicit price"))).StatusCode);
        var review = new ReviewServicePlan(2, true, "Warranty verified against contract", [labor with { UnitPriceVnd = 150, Warranty = true }]);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(Review(id), review)).StatusCode);
        var image = new EvidenceImageData("image/jpeg", Convert.ToBase64String([255, 216, 255, 217]));
        review = review with { WarrantyEvidence = [image] };
        var replies = await Task.WhenAll(admin.PostAsJsonAsync(Review(id), review), admin.PostAsJsonAsync(Review(id), review));
        Assert.Single(replies, x => x.IsSuccessStatusCode); Assert.Single(replies, x => x.StatusCode == HttpStatusCode.Conflict);
        var approved = (await Data(replies.Single(x => x.IsSuccessStatusCode)))[0];
        Assert.Equal("APPROVED", approved.GetProperty("status").GetString());
        Assert.Equal(0, approved.GetProperty("totalVnd").GetDecimal());
        var price = JsonDocument.Parse(approved.GetProperty("priceLinesJson").GetString()!).RootElement[0];
        Assert.Equal(300, price.GetProperty("grossVnd").GetDecimal());
        Assert.Equal(300, price.GetProperty("warrantyCoveredVnd").GetDecimal());
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.ServicePlanDecisions.CountAsync(x => x.PlanId == id && x.Action == "ADMIN_APPROVED"));
    }
}
