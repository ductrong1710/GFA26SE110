using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public partial class UavServiceTests
{
    private async Task OpenFlightWindow(int id)
    {
        // Simulate arrival of the scheduled time without waiting for a physical flight.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Set<UavServiceRequest>().Where(x => x.Id == id).ExecuteUpdateAsync(x => x
            .SetProperty(r => r.StartAt, DateTimeOffset.UtcNow.AddMinutes(-1))
            .SetProperty(r => r.EndAt, DateTimeOffset.UtcNow.AddMinutes(30)));
    }
    private static async Task<HttpResponseMessage> Upload(HttpClient client,JsonElement row,byte[] bytes)
    {
        using var body = new MultipartFormDataContent();
        body.Add(new StringContent(Revision(row).ToString()),"expectedRevision");
        var file = new ByteArrayContent(bytes); file.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
        body.Add(file,"file","flight.mp4");
        return await client.PostAsync(Route(row,"/videos"),body);
    }
    [Fact]
    public async Task Mp4_upload_retry_range_playback_and_membership_revocation_are_enforced()
    {
        using var admin = await Login("admin@example.com"); using var owner = await Login("owner@example.com"); using var op = await Login("engineer@example.com");
        var setup = await Seed(); var row = await Accepted(admin,owner,setup,covered:true);
        row = await Post(admin,Route(row,"/schedule"),Schedule(row,setup));
        await OpenFlightWindow(Id(row));
        row = await Post(op,Route(row,"/flight"),new { expectedRevision = Revision(row),status = "RUNNING",note = "Started locally on the controller" });
        row = await Post(op,Route(row,"/flight"),new { expectedRevision = Revision(row),status = "COMPLETED",note = "Landed; recording finalized" });
        Assert.Equal(HttpStatusCode.Forbidden,(await Upload(owner,row,"invalid"u8.ToArray())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await Upload(op,row,"not an MP4"u8.ToArray())).StatusCode);
        row = await Data(await op.GetAsync(Route(row)));
        Assert.Equal("FAILED",row.GetProperty("uploadStatus").GetString());
        Assert.Empty(row.GetProperty("videos").EnumerateArray());
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory,"Fixtures","mf02-test.mp4"));
        Assert.Equal(HttpStatusCode.BadRequest,(await Upload(op,row,bytes[..100])).StatusCode);
        row = await Data(await op.GetAsync(Route(row)));
        row = await Data(await Upload(op,row,bytes));
        Assert.Equal("READY",row.GetProperty("uploadStatus").GetString());
        var videoId = row.GetProperty("videos")[0].GetProperty("id").GetInt32();
        var tokenRoute = Route(row,$"/videos/{videoId}/playback-token");
        var grant = await Post(owner,tokenRoute,new { });
        using var anonymous = factory.CreateApiClient();
        using var seek = new HttpRequestMessage(HttpMethod.Get,grant.GetProperty("url").GetString());
        seek.Headers.Range = new RangeHeaderValue(0,31);
        var content = await anonymous.SendAsync(seek);
        Assert.Equal(HttpStatusCode.PartialContent,content.StatusCode);
        Assert.Equal(bytes[..32],await content.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.Forbidden,(await anonymous.GetAsync(Route(row,$"/videos/{videoId}/content?token=invalid"))).StatusCode);
        var strangerEmail = $"video-other-{Guid.NewGuid():N}@example.com";
        await factory.CreateFixtureUserAsync(admin,new { email = strangerEmail,fullName = "Other farm owner",password = "Test-password-123!",roles = new[] { "FarmOwner" } });
        using var stranger = await Login(strangerEmail);
        Assert.Equal(HttpStatusCode.Forbidden,(await stranger.PostAsJsonAsync(tokenRoute,new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await owner.PostAsJsonAsync(Route(row,"/acceptance"),new { expectedRevision = Revision(row),decision = "REJECTED" })).StatusCode);
        row = await Post(owner,Route(row,"/acceptance"),new { expectedRevision = Revision(row),decision = "REJECTED",reason = "Missing the north corner" });
        Assert.Contains(row.GetProperty("history").EnumerateArray(),x => x.GetProperty("note").GetString() == "Missing the north corner");
        row = await Post(owner,Route(row,"/acceptance"),new { expectedRevision = Revision(row),decision = "ACCEPTED",reason = "Review confirmed coverage" });
        Assert.Equal("CLOSED",row.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict,(await Upload(op,row,bytes)).StatusCode);
        var ownerId = row.GetProperty("requestedById").GetInt32();
        (await admin.DeleteAsync($"/api/farms/{setup.Farm}/members/{ownerId}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden,(await anonymous.GetAsync(grant.GetProperty("url").GetString())).StatusCode);
    }
    [Fact]
    public async Task Starting_video_rechecks_overrunning_flights_and_does_not_reserve_against_itself()
    {
        using var admin = await Login("admin@example.com"); using var owner = await Login("owner@example.com"); using var op = await Login("engineer@example.com");
        var setup = await Seed(); var row = await Accepted(admin,owner,setup,covered:true);
        row = await Post(admin,Route(row,"/schedule"),Schedule(row,setup)); await OpenFlightWindow(Id(row));
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var overrun = new UavServiceRequest { FarmId = setup.Farm,RequestedById = row.GetProperty("requestedById").GetInt32(),Type = "VIDEO",OperatorId = setup.Operator,UavId = setup.Uav,
            FlightStatus = "RUNNING",Status = "RUNNING",StartAt = DateTimeOffset.UtcNow.AddHours(-3),EndAt = DateTimeOffset.UtcNow.AddHours(-2),DesiredStartAt = DateTimeOffset.UtcNow.AddHours(-3),DesiredEndAt = DateTimeOffset.UtcNow.AddHours(-2),CreatedAt = DateTimeOffset.UtcNow };
        db.Add(overrun); await db.SaveChangesAsync();
        var body = new { expectedRevision = Revision(row),status = "RUNNING",note = "Local start" };
        Assert.Equal(HttpStatusCode.Conflict,(await op.PostAsJsonAsync(Route(row,"/flight"),body)).StatusCode);
        overrun.FlightStatus = "COMPLETED"; await db.SaveChangesAsync();
        row = await Post(op,Route(row,"/flight"),body);
        Assert.Equal("RUNNING",row.GetProperty("flightStatus").GetString());
    }
}
