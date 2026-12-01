using System.Net;
using System.Net.Http.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;
public sealed partial class Mf03SupplyWorkflowTests
{
    private async Task<(int Line, int Uav)> InstallationEquipment(Mf03Fixture f)
    {
        await using var scope=factory.Services.CreateAsyncScope(); var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job=await db.InstallationJobs.Include(x=>x.InstallationRequest).ThenInclude(x=>x.Proposal).SingleAsync(x=>x.Id==f.InstallationJobId);
        var zone=new SurveyZone{SurveyId=job.InstallationRequest.Proposal.SurveyId,Name="Install zone",InstallationLocation="Field"};
        var line=new ProposalLine{ProposalId=job.InstallationRequest.ProposalId,SurveyZone=zone,DeviceType="UAV",Quantity=1,InstallationLocation="Field",MonthlyRentVnd=1000};
        var uav=new Uav{Code=Guid.NewGuid().ToString("N"),Name="Cross-module UAV",CreatedAt=DateTimeOffset.UtcNow};
        db.AddRange(line,uav); await db.SaveChangesAsync(); return(line.Id,uav.Id);
    }
    private static JobDevicesRequest Allocation(int line,int uav,int revision=1)=>new(revision,"Installation allocation",[new DeviceAllocationRequest(line,null,uav,null)]);
    [Fact]
    public async Task Installation_allocation_and_service_supply_compete_for_one_serial()
    {
        var f=await Mf03Fixture.CreateAsync(factory); var (line,uav)=await InstallationEquipment(f); var(job,plan)=await Approved(f,uav);
        using var tech=await Login(f.TechnicianBId); using var admin=await Login(f.AdminId);
        var supply=(await Data(await tech.PostAsJsonAsync(Supplies(job),new SupplyRequest(3,plan,"Need replacement"))))[0].GetProperty("id").GetInt32();
        var allocation=admin.PutAsJsonAsync($"/api/installation-jobs/{f.InstallationJobId}/devices",Allocation(line,uav));
        var approve=Act(admin,job,supply,"review",4);
        var replies=await Task.WhenAll(allocation,approve);
        Assert.Single(replies,x=>x.IsSuccessStatusCode); Assert.Single(replies,x=>x.StatusCode==HttpStatusCode.Conflict);
        await using var scope=factory.Services.CreateAsyncScope(); var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var allocated=await db.InstallationDeviceAllocations.CountAsync(x=>x.UavId==uav && x.ReleasedAt==null);
        var reserved=await db.ServiceSupplyRequests.CountAsync(x=>x.Id==supply && x.Status==ServiceSupplyStatus.APPROVED);
        Assert.Equal(1,allocated+reserved);
    }
    [Fact]
    public async Task Rented_device_is_blocked_even_without_an_active_installation_allocation()
    {
        var f=await Mf03Fixture.CreateAsync(factory); var(line,_)=await InstallationEquipment(f); using var admin=await Login(f.AdminId);
        await using var scope=factory.Services.CreateAsyncScope(); var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var uav=await db.RentalDeviceAssignments.Where(x=>x.Id==f.AssignmentId).Select(x=>x.UavId!.Value).SingleAsync();
        await db.InstallationDeviceAllocations.Where(x=>x.UavId==uav && x.ReleasedAt==null).ExecuteUpdateAsync(s=>s.SetProperty(x=>x.ReleasedAt,DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PutAsJsonAsync($"/api/installation-jobs/{f.InstallationJobId}/devices",Allocation(line,uav))).StatusCode);
        Assert.False(await db.InstallationDeviceAllocations.AnyAsync(x=>x.JobId==f.InstallationJobId));
    }
    [Fact]
    public async Task Installation_return_visit_preserves_job_and_allocation_then_resumes_reporting()
    {
        var f=await Mf03Fixture.CreateAsync(factory); var(line,uav)=await InstallationEquipment(f); using var admin=await Login(f.AdminId); using var tech=await Login(f.TechnicianAId);
        var path=$"/api/installation-jobs/{f.InstallationJobId}";
        var allocations=await Data(await admin.PutAsJsonAsync(path+"/devices",Allocation(line,uav))); var allocationId=allocations[0].GetProperty("id").GetInt32();
        await Data(await tech.PostAsJsonAsync(path+"/start",new JobStartRequest(2)));
        var image=new EvidenceImageData("image/jpeg",Convert.ToBase64String([255,216,255,217]));
        var requests=await Data(await tech.PostAsJsonAsync(path+"/reschedule-requests",new JobRescheduleRequestDto(3,"Missing accessory; return with part",f.Arrival.AddDays(4),[image])));
        var request=requests[0].GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync(path+"/assignment",new JobAssignmentRequest(f.TechnicianAId,f.Arrival.AddDays(5),"Bypass attempt",4))).StatusCode);
        object Report(int rev)=>new { expectedRevision=rev,notes="Checked after return visit",devices=new[]{new{proposalLineId=line,uavId=uav,installationLocation="Field",accessoriesChecked=true,connectivityPassed=true,operationPassed=true,testResults="Passed"}},paperwork=new{contract=new[]{image},handover=new[]{image},bills=new[]{image},paperContractNumber="MF03-021"}};
        Assert.Equal(HttpStatusCode.Conflict,(await tech.PostAsJsonAsync(path+"/reports",Report(4))).StatusCode);
        var at=f.Arrival.AddDays(4); var end=at.AddHours(3); var departure=at.AddHours(-2); var returning=end.AddDays(1);
        await Data(await admin.PostAsJsonAsync(path+$"/reschedule-requests/{request}/review",new JobRescheduleReview(4,true,"Bring missing accessory",at,end,departure,returning)));
        var detail=await Data(await admin.GetAsync(path)); Assert.Equal(f.InstallationJobId,detail.GetProperty("id").GetInt32());
        Assert.Equal(end,detail.GetProperty("scheduledEndAt").GetDateTimeOffset()); Assert.Equal(departure,detail.GetProperty("departureAt").GetDateTimeOffset()); Assert.Equal(returning,detail.GetProperty("returnAt").GetDateTimeOffset());
        Assert.Contains(detail.GetProperty("history").EnumerateArray(),x=>x.GetProperty("action").GetString()=="RESCHEDULE_APPROVED" && x.GetProperty("returnAt").GetDateTimeOffset()==returning);
        Assert.Equal(allocationId,(await Data(await tech.GetAsync(path+"/devices")))[0].GetProperty("id").GetInt32());
        await Data(await tech.PostAsJsonAsync(path+"/start",new JobStartRequest(6)));
        var report=await Data(await tech.PostAsJsonAsync(path+"/reports",Report(7))); Assert.Equal(1,report.GetProperty("revision").GetInt32());
        await using var scope=factory.Services.CreateAsyncScope(); var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(InstallationJobStatus.REPORT_SUBMITTED,(await db.InstallationJobs.SingleAsync(x=>x.Id==f.InstallationJobId)).Status);
        Assert.Equal(1,await db.InstallationDeviceAllocations.CountAsync(x=>x.JobId==f.InstallationJobId));
    }
}
