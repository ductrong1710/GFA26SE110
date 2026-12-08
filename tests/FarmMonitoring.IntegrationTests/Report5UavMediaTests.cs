using System.Net;
using System.Text.Json;
using System.Net.Http.Json;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public partial class UavServiceTests
{
    private async Task<(JsonElement row, Setup setup)> Report5FinishedFlight(HttpClient admin, HttpClient owner, HttpClient op)
    {
        var setup = await Seed();
        var row = await Accepted(admin, owner, setup, covered:true);
        row = await Post(admin, Route(row, "/schedule"), Schedule(row, setup));
        await OpenFlightWindow(Id(row));
        row = await Post(op, Route(row, "/flight"), new { expectedRevision = Revision(row), status = "RUNNING", note = "Fixture start" });
        row = await Post(op, Route(row, "/flight"), new { expectedRevision = Revision(row), status = "COMPLETED", note = "Fixture landed" });
        return (row, setup);
    }

    [Fact]
    public async Task Report5_TC_059_corrupt_file_cannot_become_ready()
    {
        using var admin = await Login("admin@example.com"); using var owner = await Login("owner@example.com"); using var op = await Login("engineer@example.com");
        var (row, _) = await Report5FinishedFlight(admin, owner, op);
        var valid = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "mf02-test.mp4"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(op, row, valid[..100])).StatusCode);
        row = await Data(await op.GetAsync(Route(row)));
        Assert.Equal("FAILED", row.GetProperty("uploadStatus").GetString());
        Assert.Empty(row.GetProperty("videos").EnumerateArray());
    }

    [Fact]
    public async Task Report5_TC_060_expired_video_denies_token_and_existing_grant()
    {
        using var admin = await Login("admin@example.com"); using var owner = await Login("owner@example.com"); using var op = await Login("engineer@example.com");
        var (row, _) = await Report5FinishedFlight(admin, owner, op);
        row = await Data(await Upload(op, row, await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "mf02-test.mp4"))));
        var id = row.GetProperty("videos")[0].GetProperty("id").GetInt32();
        var path = Route(row, $"/videos/{id}/playback-token");
        var grant = await Post(owner, path, new { });
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Set<UavServiceVideo>().Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(v => v.RetainUntil, DateTimeOffset.UtcNow.AddMinutes(-1)));
        var expired = await owner.PostAsJsonAsync(path, new { });
        Assert.False(expired.IsSuccessStatusCode);
        using var anonymous = factory.CreateApiClient();
        Assert.False((await anonymous.GetAsync(grant.GetProperty("url").GetString())).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Report5_TC_190_authorized_upload_is_associated_with_service()
    {
        using var admin = await Login("admin@example.com"); using var owner = await Login("owner@example.com"); using var op = await Login("engineer@example.com");
        var (row, _) = await Report5FinishedFlight(admin, owner, op);
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "mf02-test.mp4"));
        var id = Id(row);
        row = await Data(await Upload(op, row, bytes));
        Assert.Equal(id, Id(row)); Assert.Equal("READY", row.GetProperty("uploadStatus").GetString());
        var video = Assert.Single(row.GetProperty("videos").EnumerateArray());
        var detail = await Data(await owner.GetAsync(Route(row)));
        Assert.Equal(video.GetProperty("id").GetInt32(), Assert.Single(detail.GetProperty("videos").EnumerateArray()).GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Report5_TC_192_retention_and_scope_are_enforced()
    {
        using var admin = await Login("admin@example.com"); using var owner = await Login("owner@example.com"); using var op = await Login("engineer@example.com");
        var (row, setup) = await Report5FinishedFlight(admin, owner, op);
        row = await Data(await Upload(op, row, await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "mf02-test.mp4"))));
        var id = row.GetProperty("videos")[0].GetProperty("id").GetInt32();
        var path = Route(row, $"/videos/{id}/playback-token");
        var grant = await Post(owner, path, new { });
        var ownerId = row.GetProperty("requestedById").GetInt32();
        (await admin.DeleteAsync($"/api/farms/{setup.Farm}/members/{ownerId}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(path, new { })).StatusCode);
        using var anonymous = factory.CreateApiClient();
        Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.GetAsync(grant.GetProperty("url").GetString())).StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var video = await db.Set<UavServiceVideo>().SingleAsync(x => x.Id == id);
        Assert.True(video.RetainUntil > DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Report5_TC_193_delivery_dispute_and_confirmation_are_recorded()
    {
        using var admin = await Login("admin@example.com"); using var owner = await Login("owner@example.com"); using var op = await Login("engineer@example.com");
        var (row, _) = await Report5FinishedFlight(admin, owner, op);
        row = await Data(await Upload(op, row, await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "mf02-test.mp4"))));
        row = await Post(owner, Route(row, "/acceptance"), new { expectedRevision = Revision(row), decision = "REJECTED", reason = "Fixture disputed coverage" });
        Assert.Contains(row.GetProperty("history").EnumerateArray(), x => x.GetProperty("note").GetString() == "Fixture disputed coverage");
        row = await Post(owner, Route(row, "/acceptance"), new { expectedRevision = Revision(row), decision = "ACCEPTED", reason = "Fixture confirmed coverage" });
        Assert.Equal("CLOSED", row.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Report5_TC_195_invalid_video_and_retry_after_closure()
    {
        using var admin = await Login("admin@example.com"); using var owner = await Login("owner@example.com"); using var op = await Login("engineer@example.com");
        var (row, _) = await Report5FinishedFlight(admin, owner, op);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(op, row, "not an MP4"u8.ToArray())).StatusCode);
        row = await Data(await op.GetAsync(Route(row)));
        Assert.Empty(row.GetProperty("videos").EnumerateArray());
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "mf02-test.mp4"));
        row = await Data(await Upload(op, row, bytes));
        row = await Post(owner, Route(row, "/acceptance"), new { expectedRevision = Revision(row), decision = "ACCEPTED", reason = "Fixture accepted" });
        var revision = Revision(row);
        Assert.Equal(HttpStatusCode.Conflict, (await Upload(op, row, bytes)).StatusCode);
        Assert.Equal(revision, Revision(await Data(await owner.GetAsync(Route(row)))));
    }

    [Fact]
    public async Task Report5_TC_196_unrelated_actor_cannot_upload_or_view()
    {
        using var admin = await Login("admin@example.com"); using var owner = await Login("owner@example.com"); using var op = await Login("engineer@example.com");
        var (row, _) = await Report5FinishedFlight(admin, owner, op);
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "mf02-test.mp4"));
        Assert.Equal(HttpStatusCode.Forbidden, (await Upload(owner, row, bytes)).StatusCode);
        row = await Data(await Upload(op, row, bytes));
        var other = "r5-video-" + Guid.NewGuid().ToString("N") + "@example.com";
        (await factory.CreateFixtureUserAsync(admin, new { email = other, fullName = "Fixture outsider", password = "Test-password-123!", roles = new[] { "FarmOwner" } })).EnsureSuccessStatusCode();
        using var stranger = await Login(other);
        var id = row.GetProperty("videos")[0].GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.PostAsJsonAsync(Route(row, $"/videos/{id}/playback-token"), new { })).StatusCode);
        Assert.Equal(Revision(row), Revision(await Data(await owner.GetAsync(Route(row)))));
    }

    [Fact]
    public async Task Report5_TC_097_paid_and_scheduled_quote_is_immutable()
    {
        using var admin = await Login("admin@example.com"); using var owner = await Login("owner@example.com");
        var setup = await Seed(); var row = await Accepted(admin, owner, setup);
        row = await Post(admin, Route(row, "/payments/confirm"), Payment(row));
        var quote = row.GetProperty("currentQuote").ToString();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(Route(row, "/quotes"), Quote(row, setup, 200000))).StatusCode);
        row = await Data(await admin.GetAsync(Route(row)));
        Assert.Equal(quote, row.GetProperty("currentQuote").ToString());
        row = await Post(admin, Route(row, "/schedule"), Schedule(row, setup));
        var revision = Revision(row);
        quote = row.GetProperty("currentQuote").ToString();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(Route(row, "/quotes"), Quote(row, setup, 300000))).StatusCode);
        var after = await Data(await admin.GetAsync(Route(row)));
        Assert.Equal(quote, after.GetProperty("currentQuote").ToString()); Assert.Equal(revision, Revision(after));
    }

    [Fact]
    public async Task Report5_TC_181_requote_paid_service_rejected_without_state_change()
    {
        using var admin = await Login("admin@example.com"); using var owner = await Login("owner@example.com");
        var setup = await Seed(); var row = await Accepted(admin, owner, setup);
        row = await Post(admin, Route(row, "/payments/confirm"), Payment(row));
        var revision = Revision(row);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(Route(row, "/quotes"), Quote(row, setup, 210000))).StatusCode);
        var after = await Data(await owner.GetAsync(Route(row)));
        Assert.Equal(revision, Revision(after)); Assert.True(after.GetProperty("currentQuote").GetProperty("paid").GetBoolean());
        Assert.Equal(150000L, after.GetProperty("currentQuote").GetProperty("totalVnd").GetInt64());
    }
}
