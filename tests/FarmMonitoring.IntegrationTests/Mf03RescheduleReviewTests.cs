using System.Net;
using System.Net.Http.Json;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;
public sealed partial class Mf03RescheduleRequestTests
{
    private async Task<(Mf03Fixture F, int Id, int Tech, int Request)> Pending(string resource)
    {
        var (f, id, techId) = await Setup(resource);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (resource == "service-jobs") await db.ServiceJobs.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.DepartureAt, f.Arrival.AddHours(-3)).SetProperty(x => x.ReturnAt, f.Arrival.AddDays(2)));
        else await db.InstallationJobs.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.DepartureAt, f.Arrival.AddHours(-3)).SetProperty(x => x.ReturnAt, f.Arrival.AddDays(2)));
        using var tech = await Login(techId); var rows = await Data(await tech.PostAsJsonAsync(Url(resource,id), Body(f)));
        return (f,id,techId,rows[0].GetProperty("id").GetInt32());
    }
    [Theory]
    [InlineData("service-jobs")]
    [InlineData("installation-jobs")]
    public async Task Suggested_travel_is_preserved_and_keyed_approval_runs_once(string resource)
    {
        var (f,id,techId,request) = await Pending(resource); using var admin = await Login(f.AdminId); using var tech = await Login(techId);
        var url = Url(resource,id)+$"/{request}";
        Assert.Equal(HttpStatusCode.Forbidden,(await tech.GetAsync(url+"/suggestions")).StatusCode);
        var slots = (await Data(await admin.GetAsync(url+"/suggestions"))).GetProperty("slots"); Assert.Equal(3,slots.GetArrayLength());
        var slot = slots[0]; var at=slot.GetProperty("scheduledAt").GetDateTimeOffset();
        Assert.Equal(0,at.Minute%30); Assert.Equal(0,at.Second);
        Assert.Equal(at.AddHours(-3),slot.GetProperty("departureAt").GetDateTimeOffset());
        Assert.Equal(at.AddDays(2),slot.GetProperty("returnAt").GetDateTimeOffset());
        var body = new JobRescheduleReview(2,true,"Approve return visit",at,at.AddHours(2),at.AddHours(-3),at.AddDays(2));
        Assert.Equal(HttpStatusCode.Forbidden,(await tech.PostAsJsonAsync(url+"/review",body)).StatusCode);
        var key=Guid.NewGuid().ToString("N");
        async Task<HttpResponseMessage> Approve()
        {
            using var msg=new HttpRequestMessage(HttpMethod.Post,url+"/review"); msg.Headers.Add("Idempotency-Key",key); msg.Content=JsonContent.Create(body); return await admin.SendAsync(msg);
        }
        foreach(var reply in await Task.WhenAll(Approve(),Approve())) Assert.Equal("APPROVED",(await Data(reply))[0].GetProperty("status").GetString());
        await using var scope=factory.Services.CreateAsyncScope(); var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row=await db.JobRescheduleRequests.SingleAsync(x=>x.Id==request); Assert.Equal(f.Arrival,row.OldScheduledAt); Assert.Equal(at,row.ScheduledAt);
        if(resource=="service-jobs")
        {
            var job=await db.ServiceJobs.SingleAsync(x=>x.Id==id); Assert.Equal(at,job.ScheduledAt); Assert.Equal(4,job.Revision); Assert.Equal(ServiceJobStatus.ASSIGNED,job.Status);
            Assert.Equal(1,await db.Set<ServiceJobHistory>().CountAsync(x=>x.JobId==id && x.Action==ServiceJobAction.RESCHEDULE_APPROVED));
        }
        else { var job=await db.InstallationJobs.SingleAsync(x=>x.Id==id); Assert.Equal(at,job.ScheduledAt); Assert.Equal(4,job.Revision); }
        Assert.True(await db.Notifications.AnyAsync(x=>x.UserId==techId && x.Subject=="Return visit reviewed" && x.Message==$"{resource} #{id}: APPROVED"));
    }
    [Theory]
    [InlineData("service-jobs")]
    [InlineData("installation-jobs")]
    public async Task Slot_taken_after_suggestion_is_rejected_atomically_then_rejection_keeps_old_schedule(string resource)
    {
        var (f,id,techId,request)=await Pending(resource); using var admin=await Login(f.AdminId); var url=Url(resource,id)+$"/{request}";
        var at=(await Data(await admin.GetAsync(url+"/suggestions"))).GetProperty("slots")[0].GetProperty("scheduledAt").GetDateTimeOffset();
        await using var scope=factory.Services.CreateAsyncScope(); var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ServiceJobs.Add(new(){RentalDeviceAssignmentId=f.AssignmentId,TechnicianId=techId,Status=ServiceJobStatus.ASSIGNED,Type=ServiceJobType.REPAIR,ScheduledAt=at,ScheduledEndAt=at.AddHours(2),CreatedAt=DateTimeOffset.UtcNow}); await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync(url+"/review",new JobRescheduleReview(2,true,"Slot selected",at,at.AddHours(2)))).StatusCode);
        var pending=await db.JobRescheduleRequests.AsNoTracking().SingleAsync(x=>x.Id==request); Assert.Equal(JobRescheduleStatus.PENDING,pending.Status); Assert.Null(pending.ReviewedAt);
        var replies=await Task.WhenAll(admin.PostAsJsonAsync(url+"/review",new JobRescheduleReview(2,false,"Keep current appointment")),admin.PostAsJsonAsync(url+"/review",new JobRescheduleReview(2,false,"Keep current appointment")));
        Assert.Single(replies,x=>x.IsSuccessStatusCode); Assert.Single(replies,x=>x.StatusCode==HttpStatusCode.Conflict);
        var row=(await Data(await admin.GetAsync(Url(resource,id))))[0]; Assert.Equal("REJECTED",row.GetProperty("status").GetString()); Assert.Equal(System.Text.Json.JsonValueKind.Null,row.GetProperty("scheduledAt").ValueKind);
        var current=resource=="service-jobs"?await db.ServiceJobs.Where(x=>x.Id==id).Select(x=>x.ScheduledAt).SingleAsync():await db.InstallationJobs.Where(x=>x.Id==id).Select(x=>(DateTimeOffset?)x.ScheduledAt).SingleAsync(); Assert.Equal(f.Arrival,current);
    }
    [Theory]
    [InlineData("service-jobs")]
    [InlineData("installation-jobs")]
    public async Task Changed_visit_and_invalid_input_cannot_be_approved(string resource)
    {
        var (f,id,techId,request)=await Pending(resource); using var admin=await Login(f.AdminId); var url=Url(resource,id)+$"/{request}";
        foreach(var body in new[]{new JobRescheduleReview(0,false,"Reason"),new JobRescheduleReview(2,false,""),new JobRescheduleReview(2,true,"Missing arrival"),new JobRescheduleReview(2,true,"Bad interval",f.Arrival.AddDays(2),f.Arrival)})
            Assert.Equal(HttpStatusCode.BadRequest,(await admin.PostAsJsonAsync(url+"/review",body)).StatusCode);
        await using var scope=factory.Services.CreateAsyncScope(); var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if(resource=="service-jobs") await db.ServiceJobs.Where(x=>x.Id==id).ExecuteUpdateAsync(s=>s.SetProperty(x=>x.TechnicianId,f.TechnicianAId));
        else await db.InstallationJobs.Where(x=>x.Id==id).ExecuteUpdateAsync(s=>s.SetProperty(x=>x.TechnicianId,f.TechnicianBId));
        Assert.Equal(HttpStatusCode.Conflict,(await admin.GetAsync(url+"/suggestions")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync(url+"/review",new JobRescheduleReview(2,true,"Old request",f.Arrival.AddDays(3)))).StatusCode);
        await Data(await admin.PostAsJsonAsync(url+"/review",new JobRescheduleReview(2,false,"Visit changed; request again")));
    }
    [Fact]
    public async Task Rejected_technician_is_not_suggested_or_reassigned_by_return_visit()
    {
        var (f,id,techId,request)=await Pending("service-jobs"); using var admin=await Login(f.AdminId); var url=Url("service-jobs",id)+$"/{request}";
        await using var scope=factory.Services.CreateAsyncScope(); var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now=DateTimeOffset.UtcNow;
        // Deliberately inconsistent legacy assignment: blacklist must still win over the current technician field.
        db.ServiceJobAssignments.Add(new(){JobId=id,Sequence=1,TechnicianId=techId,Decision=ServiceAssignmentDecision.REJECTED,
            AssignedById=f.AdminId,AssignedAt=now,DecidedAt=now,Note="Declined",ScheduledAt=f.Arrival,ScheduledEndAt=f.Arrival.AddHours(2)});
        await db.SaveChangesAsync();
        Assert.Equal(0,(await Data(await admin.GetAsync(url+"/suggestions"))).GetProperty("slots").GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync(url+"/review",new JobRescheduleReview(2,true,"Retry assignment",f.Arrival.AddDays(3)))).StatusCode);
        Assert.Equal(JobRescheduleStatus.PENDING,(await db.JobRescheduleRequests.AsNoTracking().SingleAsync(x=>x.Id==request)).Status);
    }
    [Fact]
    public async Task No_slot_in_window_and_inactive_technician_return_empty_suggestions()
    {
        var (f,id,techId,request)=await Pending("service-jobs"); using var admin=await Login(f.AdminId); var url=Url("service-jobs",id)+$"/{request}";
        await using var scope=factory.Services.CreateAsyncScope(); var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ServiceJobs.Add(new(){RentalDeviceAssignmentId=f.AssignmentId,TechnicianId=techId,Status=ServiceJobStatus.ASSIGNED,Type=ServiceJobType.REPAIR,ScheduledAt=f.Arrival.AddDays(1),ScheduledEndAt=f.Arrival.AddDays(40),CreatedAt=DateTimeOffset.UtcNow}); await db.SaveChangesAsync();
        Assert.Equal(0,(await Data(await admin.GetAsync(url+"/suggestions"))).GetProperty("slots").GetArrayLength());
        await db.Users.Where(x=>x.Id==techId).ExecuteUpdateAsync(s=>s.SetProperty(x=>x.IsActive,false));
        Assert.Equal(0,(await Data(await admin.GetAsync(url+"/suggestions"))).GetProperty("slots").GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync(url+"/review",new JobRescheduleReview(2,true,"Inactive tech",f.Arrival.AddDays(45)))).StatusCode);
    }
}
