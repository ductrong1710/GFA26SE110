using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using FarmMonitoring.Application.Features.DeviceMedia;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public sealed class DeviceMediaTests : IAsyncLifetime
{
    private readonly ApiFactory factory=new();
    private int mission,service,gateway,farm;
    private HttpClient device=null!,owner=null!;
    public async Task InitializeAsync()
    {
        await factory.InitializeAsync();
        await using var scope=factory.Services.CreateAsyncScope(); var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now=DateTimeOffset.UtcNow;
        var ownerId=await db.Users.Where(x=>x.Email=="owner@example.com").Select(x=>x.Id).SingleAsync();
        var f=new Farm{Name="Camera test farm",CreatedAt=now};
        var u=new Uav{Code=Guid.NewGuid().ToString("N"),Name="Camera UAV",CreatedAt=now};
        var g=new Gateway{Code="camera-gateway",Name="Camera gateway",GatewayType=GatewayTypes.Uav,Uav=u,CreatedAt=now};
        var m=new Mission{Name="Camera mission",Farm=f,Uav=u,Gateway=g,CreatedByUserId=ownerId,Status=MissionStatus.SCHEDULED,
            PlanRevision=3,CreatedAt=now,ScheduledStartAt=now.AddMinutes(-10),ScheduledEndAt=now.AddMinutes(30)};
        db.Add(m); await db.SaveChangesAsync();
        var s=new UavServiceRequest{FarmId=f.Id,RequestedById=ownerId,Type="BOTH",MissionId=m.Id,GatewayId=g.Id,UavId=u.Id,
            Status="SCHEDULED",FlightStatus="SCHEDULED",UploadStatus="PENDING",StartAt=m.ScheduledStartAt,EndAt=m.ScheduledEndAt,
            DesiredStartAt=m.ScheduledStartAt.Value,DesiredEndAt=m.ScheduledEndAt.Value,CreatedAt=now};
        db.Add(s); await db.SaveChangesAsync(); mission=m.Id; service=s.Id; gateway=g.Id; farm=f.Id;
        await factory.AssignFarmAsync(farm,"owner@example.com"); await factory.SeedRentalAsync(farm,u.Id,gateway);
        await factory.SeedDeviceCredentialAsync(gateway);
        device=factory.CreateApiClient(); device.DefaultRequestHeaders.Add("X-Gateway-Code",g.Code); device.DefaultRequestHeaders.Add("X-Api-Key",factory.DeviceKey);
        owner=factory.CreateApiClient(); var login=await Data(await owner.PostAsJsonAsync("/api/auth/login",new{email="owner@example.com",password="Test-password-123!"}));
        owner.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",login.GetProperty("accessToken").GetString());
    }
    public async Task DisposeAsync(){device.Dispose();owner.Dispose();await factory.DisposeAsync();}
    private string Root=>$"/api/device/missions/{mission}/media";
    private static string Hash(byte[] b)=>Convert.ToHexStringLower(SHA256.HashData(b));
    private static async Task<JsonElement> Data(HttpResponseMessage response)
    { var text=await response.Content.ReadAsStringAsync(); Assert.True(response.IsSuccessStatusCode,$"{response.StatusCode}: {text}"); return JsonDocument.Parse(text).RootElement.GetProperty("data").Clone(); }
    private DeviceMediaManifest Manifest(byte[] bytes)=>new("camera-test",service,3,"video/mp4",DateTimeOffset.UtcNow.AddSeconds(-5),DateTimeOffset.UtcNow.AddSeconds(-4),1,64,64,"h264",bytes.Length,Hash(bytes));
    private async Task<HttpResponseMessage> Chunk(int id,long offset,byte[] bytes,string? hash=null)
    {
        using var request=new HttpRequestMessage(HttpMethod.Patch,$"{Root}/{id}/content"){Content=new ByteArrayContent(bytes)};
        request.Content.Headers.ContentType=new MediaTypeHeaderValue("application/octet-stream");
        request.Headers.Add("Upload-Offset",offset.ToString()); request.Headers.Add("X-Chunk-SHA256",hash??Hash(bytes));
        return await device.SendAsync(request);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Direct_upload_cannot_bypass_rental_capture_window(bool crossesExpiry)
    {
        var manifest=Manifest(new byte[40]);
        var expiry=crossesExpiry ? manifest.StartedAt.AddMilliseconds(500) : manifest.StartedAt.AddSeconds(-1);
        await using(var scope=factory.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.RentalContracts.Where(x=>x.FarmId==farm).ExecuteUpdateAsync(x=>x.SetProperty(r=>r.EndAt,expiry));
        }
        Assert.False((await Data(await device.GetAsync(Root+"/policy"))).GetProperty("recordVideo").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden,(await device.PostAsJsonAsync(Root,manifest)).StatusCode);
        await using var verification=factory.Services.CreateAsyncScope();
        Assert.Empty(await verification.ServiceProvider.GetRequiredService<AppDbContext>().Set<DeviceMediaUpload>().Where(x=>x.MissionId==mission).ToListAsync());
    }

    [Fact]
    public async Task Valid_delayed_capture_survives_expiry_but_revocation_blocks_publication()
    {
        var bytes=await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory,"Fixtures","mf02-test.mp4"));
        var manifest=Manifest(bytes);
        await using(var scope=factory.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.RentalContracts.Where(x=>x.FarmId==farm).ExecuteUpdateAsync(x=>x.SetProperty(r=>r.EndAt,manifest.EndedAt.AddSeconds(1)).SetProperty(r=>r.Status,RentalStatus.EXPIRED));
            await db.Missions.Where(x=>x.Id==mission).ExecuteUpdateAsync(x=>x.SetProperty(m=>m.Status,MissionStatus.COMPLETED));
        }
        var id=(await Data(await device.PostAsJsonAsync(Root,manifest))).GetProperty("id").GetInt32();
        await Data(await Chunk(id,0,bytes));
        var completion=new DeviceMediaCompletion(bytes.Length,Hash(bytes));
        await using(var scope=factory.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Uavs.Where(x=>db.Missions.Any(m=>m.Id==mission && m.UavId==x.Id)).ExecuteUpdateAsync(x=>x.SetProperty(u=>u.IsActive,false));
        }
        Assert.Equal(HttpStatusCode.Forbidden,(await device.PostAsJsonAsync($"{Root}/{id}/complete",completion)).StatusCode);
        await using(var scope=factory.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Empty(await db.Set<UavServiceVideo>().Where(x=>x.RequestId==service).ToListAsync());
            await db.Uavs.Where(x=>db.Missions.Any(m=>m.Id==mission && m.UavId==x.Id)).ExecuteUpdateAsync(x=>x.SetProperty(u=>u.IsActive,true));
        }
        Assert.Equal("UPLOADED",(await Data(await device.PostAsJsonAsync($"{Root}/{id}/complete",completion))).GetProperty("uploadStatus").GetString());
    }
    [Fact]
    public async Task Device_video_requires_scope_and_atomic_verified_upload_before_private_playback()
    {
        var policy=await Data(await device.GetAsync(Root+"/policy")); Assert.True(policy.GetProperty("recordVideo").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized,(await owner.GetAsync(Root+"/policy")).StatusCode);
        var bytes=await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory,"Fixtures","mf02-test.mp4"));
        var manifest=Manifest(bytes);
        Assert.Equal(HttpStatusCode.Conflict,(await device.PostAsJsonAsync(Root,manifest with{ServiceId=service+999})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await device.PostAsJsonAsync(Root,manifest with{PlanRevision=2})).StatusCode);
        var created=await Data(await device.PostAsJsonAsync(Root,manifest)); var id=created.GetProperty("id").GetInt32();
        Assert.Equal(id,(await Data(await device.PostAsJsonAsync(Root,manifest))).GetProperty("id").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict,(await device.PostAsJsonAsync(Root,manifest with{Sha256=new string('0',64)})).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await Chunk(id,0,bytes,"bad")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Chunk(id,1,bytes)).StatusCode);
        var halfway=bytes.Length/2;
        var chunks=await Task.WhenAll(Chunk(id,0,bytes[..halfway]),Chunk(id,0,bytes[..halfway]));
        Assert.Single(chunks,x=>x.IsSuccessStatusCode); Assert.Single(chunks,x=>x.StatusCode==HttpStatusCode.Conflict);
        Assert.Equal(halfway,(await Data(await device.GetAsync($"{Root}/{id}"))).GetProperty("uploadedBytes").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict,(await Chunk(id,0,bytes[..halfway])).StatusCode);
        await Data(await Chunk(id,halfway,bytes[halfway..]));
        var completion=new DeviceMediaCompletion(bytes.Length,Hash(bytes));
        Assert.Equal(HttpStatusCode.Conflict,(await device.PostAsJsonAsync($"{Root}/{id}/complete",completion)).StatusCode);
        await using(var scope=factory.Services.CreateAsyncScope())
        { var db=scope.ServiceProvider.GetRequiredService<AppDbContext>(); await db.Missions.Where(x=>x.Id==mission).ExecuteUpdateAsync(x=>x.SetProperty(m=>m.Status,MissionStatus.COMPLETED)); }
        var results=await Task.WhenAll(device.PostAsJsonAsync($"{Root}/{id}/complete",completion),device.PostAsJsonAsync($"{Root}/{id}/complete",completion));
        foreach(var response in results) Assert.Equal("UPLOADED",(await Data(response)).GetProperty("uploadStatus").GetString());
        int video;
        await using(var scope=factory.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<AppDbContext>(); var row=Assert.Single(await db.Set<UavServiceVideo>().Where(x=>x.RequestId==service).ToListAsync());
            Assert.Null(row.UploadedById); Assert.Equal(gateway,row.UploadedByGatewayId); video=row.Id;
            Assert.Empty(await db.Set<DeviceMediaChunk>().Where(x=>x.UploadId==id).ToListAsync());
        }
        var playback=await Data(await owner.PostAsJsonAsync($"/api/uav-services/{service}/videos/{video}/playback-token",new{}));
        using var anon=factory.CreateApiClient(); using var seek=new HttpRequestMessage(HttpMethod.Get,playback.GetProperty("url").GetString()); seek.Headers.Range=new RangeHeaderValue(0,31);
        var content=await anon.SendAsync(seek); Assert.Equal(HttpStatusCode.PartialContent,content.StatusCode); Assert.Equal(bytes[..32],await content.Content.ReadAsByteArrayAsync());
        await using(var scope=factory.Services.CreateAsyncScope())
        {var db=scope.ServiceProvider.GetRequiredService<AppDbContext>(); await db.UserFarms.Where(x=>x.FarmId==farm).ExecuteDeleteAsync();}
        Assert.Equal(HttpStatusCode.Forbidden,(await anon.GetAsync(playback.GetProperty("url").GetString())).StatusCode);
    }
    [Fact]
    public async Task Wrong_gateway_revision_invalid_mp4_and_changed_hash_cannot_publish()
    {
        var bad=new byte[40]; var manifest=Manifest(bad);
        var id=(await Data(await device.PostAsJsonAsync(Root,manifest))).GetProperty("id").GetInt32();
        await Data(await Chunk(id,0,bad));
        await using(var scope=factory.Services.CreateAsyncScope())
        {var db=scope.ServiceProvider.GetRequiredService<AppDbContext>(); await db.Missions.Where(x=>x.Id==mission).ExecuteUpdateAsync(x=>x.SetProperty(m=>m.Status,MissionStatus.COMPLETED));}
        Assert.Equal(HttpStatusCode.Conflict,(await device.PostAsJsonAsync($"{Root}/{id}/complete",new DeviceMediaCompletion(40,new string('0',64)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await device.PostAsJsonAsync($"{Root}/{id}/complete",new DeviceMediaCompletion(40,Hash(bad)))).StatusCode);
        await using(var scope=factory.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<AppDbContext>(); Assert.Empty(await db.Set<UavServiceVideo>().Where(x=>x.RequestId==service).ToListAsync());
            await db.Missions.Where(x=>x.Id==mission).ExecuteUpdateAsync(x=>x.SetProperty(m=>m.PlanRevision,4));
        }
        Assert.Equal(HttpStatusCode.Conflict,(await device.GetAsync($"{Root}/{id}")).StatusCode);
        await using(var scope=factory.Services.CreateAsyncScope())
        {var db=scope.ServiceProvider.GetRequiredService<AppDbContext>(); await db.Missions.Where(x=>x.Id==mission).ExecuteUpdateAsync(x=>x.SetProperty(m=>m.GatewayId,(int?)null));}
        Assert.Equal(HttpStatusCode.Forbidden,(await device.GetAsync(Root+"/policy")).StatusCode);
    }

    [Fact]
    public async Task Expired_window_and_accepted_results_never_authorize_new_recording()
    {
        await using(var scope=factory.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Set<UavServiceRequest>().Where(x=>x.Id==service).ExecuteUpdateAsync(x=>x.SetProperty(s=>s.AcceptanceStatus,"ACCEPTED"));
        }
        Assert.False((await Data(await device.GetAsync(Root+"/policy"))).GetProperty("recordVideo").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict,(await device.PostAsJsonAsync(Root,Manifest(new byte[40]))).StatusCode);
        await using(var scope=factory.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<AppDbContext>(); var end=DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.Set<UavServiceRequest>().Where(x=>x.Id==service).ExecuteUpdateAsync(x=>x.SetProperty(s=>s.AcceptanceStatus,"PENDING").SetProperty(s=>s.EndAt,end));
            await db.Missions.Where(x=>x.Id==mission).ExecuteUpdateAsync(x=>x.SetProperty(m=>m.ScheduledEndAt,end));
        }
        Assert.False((await Data(await device.GetAsync(Root+"/policy"))).GetProperty("recordVideo").GetBoolean());
    }
}
