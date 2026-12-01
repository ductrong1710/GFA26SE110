using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class RentalMaintenanceTests(ApiFactory factory)
{
    [Fact]
    public async Task Rental_generates_calendar_schedule_and_one_early_job_and_notifications_under_concurrency()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var start = DateTimeOffset.Parse("2026-01-31T00:00:00+07:00").ToUniversalTime();
        var due = RentalMaintenancePolicy.NextAfter(start, start);
        var now = due.AddDays(-7);
        var owner = await db.Users.SingleAsync(x => x.Email == "owner@example.com");
        var farm = new Farm { Name = "Quarterly rental farm", CreatedAt = start };
        var uav = new Uav { Code = Guid.NewGuid().ToString("N"), Name = "Quarterly UAV", CreatedAt = start };
        var gateway = new Gateway { Code = Guid.NewGuid().ToString("N"), Name = "Quarterly gateway", GatewayType = "ESP32", CreatedAt = start };
        db.AddRange(farm, uav, gateway); await db.SaveChangesAsync();
        await factory.AssignFarmAsync(farm.Id, owner.Email);
        await factory.SeedRentalAsync(farm.Id, uav.Id, gateway.Id);
        var assignment = await db.RentalDeviceAssignments.Include(x => x.Contract).SingleAsync(x => x.UavId == uav.Id);
        assignment.Contract.StartAt = start; assignment.Contract.EndAt = start.AddYears(1); assignment.Contract.Status = RentalStatus.ACTIVE;
        await db.SaveChangesAsync();
        async Task Monitor(DateTimeOffset at)
        {
            await using var s = factory.Services.CreateAsyncScope();
            await s.ServiceProvider.GetRequiredService<IRentalRepository>().MonitorAsync(at, 7, 1000, default);
        }
        await Task.WhenAll(Monitor(now.AddDays(-1)), Monitor(now.AddDays(-1)));
        var schedule = await db.MaintenanceSchedules.AsNoTracking().SingleAsync(x => x.RentalDeviceAssignmentId == assignment.Id && x.IsRentalManaged);
        Assert.Equal(due, schedule.NextDueAt);
        async Task<int> Process(DateTimeOffset at)
        {
            await using var s = factory.Services.CreateAsyncScope();
            return await s.ServiceProvider.GetRequiredService<IMaintenanceScheduleRepository>().ProcessDueAsync(schedule.Id, at, default);
        }
        var scheduler = scope.ServiceProvider.GetRequiredService<IMaintenanceScheduleRepository>();
        Assert.DoesNotContain(schedule.Id, await scheduler.DueIdsAsync(0, now.AddTicks(-1), default));
        Assert.Contains(schedule.Id, await scheduler.DueIdsAsync(0, now, default));
        Assert.Equal(0, await Process(now.AddTicks(-1)));
        Assert.Equal(1, (await Task.WhenAll(Process(now), Process(now))).Sum());
        var occurrence = await db.MaintenanceOccurrences.SingleAsync(x => x.ScheduleId == schedule.Id);
        var job = await db.ServiceJobs.SingleAsync(x => x.Id == occurrence.JobId);
        Assert.Equal(due, occurrence.DueAt);
        Assert.Equal(now, occurrence.CreatedAt);
        Assert.Equal(ServiceJobStatus.UNASSIGNED, job.Status);
        Assert.Null(job.TechnicianId); Assert.Null(job.ScheduledAt);
        Assert.Equal(2, await db.Notifications.CountAsync(x => x.UserId == owner.Id && x.Subject == "Thông báo lịch bảo trì thiết bị" && x.Message.Contains($"Công việc #{job.Id} ")));
        Assert.True(await db.Notifications.AnyAsync(x => x.Subject == "Bảo trì hợp đồng cần phân công" && x.Message.Contains($"Công việc #{job.Id} ")));
        Assert.Equal(0, await Process(due));
        Assert.Equal(DateTimeOffset.Parse("2026-07-31T00:00:00+07:00"), (await db.MaintenanceSchedules.AsNoTracking().SingleAsync(x => x.Id == schedule.Id)).NextDueAt);

        // Replacement follows the root schedule instead of adding a second quarterly schedule.
        var nextDue = DateTimeOffset.Parse("2026-07-31T00:00:00+07:00").ToUniversalTime();
        var replacementUav = new Uav { Code = Guid.NewGuid().ToString("N"), Name = "Replacement quarterly UAV", CreatedAt = now };
        db.Uavs.Add(replacementUav); await db.SaveChangesAsync();
        var allocation = await db.InstallationDeviceAllocations.SingleAsync(x => x.Id == assignment.InstallationAllocationId);
        allocation.ReleasedAt = now; assignment.ReturnedAt = now;
        var replacementAllocation = new InstallationDeviceAllocation { JobId = allocation.JobId, ProposalLineId = allocation.ProposalLineId,
            UavId = replacementUav.Id, Code = replacementUav.Code, Name = replacementUav.Name, AllocatedByUserId = allocation.AllocatedByUserId, AllocatedAt = now };
        db.InstallationDeviceAllocations.Add(replacementAllocation); await db.SaveChangesAsync();
        var replacement = new RentalDeviceAssignment { ContractId = assignment.ContractId, InstallationAllocationId = replacementAllocation.Id,
            UavId = replacementUav.Id, Code = replacementUav.Code, Name = replacementUav.Name };
        db.RentalDeviceAssignments.Add(replacement); await db.SaveChangesAsync();
        db.ServiceDeviceReplacements.Add(new() { JobId = job.Id, OldAssignmentId = assignment.Id, NewAssignmentId = replacement.Id,
            OldDeviceCode = assignment.Code, NewDeviceCode = replacement.Code, TechnicianId = allocation.AllocatedByUserId, CreatedAt = now, Note = "Test replacement" });
        await db.SaveChangesAsync();
        await Monitor(nextDue.AddDays(-8));
        Assert.False(await db.MaintenanceSchedules.AnyAsync(x => x.IsRentalManaged && x.RentalDeviceAssignmentId == replacement.Id));
        Assert.Equal(1, await Process(nextDue.AddDays(-7)));
        Assert.True(await db.MaintenanceOccurrences.AnyAsync(x => x.ScheduleId == schedule.Id && x.RentalDeviceAssignmentId == replacement.Id && x.DueAt == nextDue));

        // A shortened/ended period and returned equipment cannot trigger another cycle.
        assignment.Contract.EndAt = due; await db.SaveChangesAsync();
        var blockedAt = RentalMaintenancePolicy.NextAfter(start, nextDue).AddDays(-7);
        Assert.Equal(0, await Process(blockedAt));
        assignment.Contract.EndAt = start.AddYears(1); assignment.Contract.Status = RentalStatus.ENDED; await db.SaveChangesAsync();
        Assert.Equal(0, await Process(blockedAt));
        Assert.Equal(2, await db.MaintenanceOccurrences.CountAsync(x => x.ScheduleId == schedule.Id));
    }
}
