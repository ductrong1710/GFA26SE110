using System.Text.Json;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public sealed record IncidentBrowserFixture(int FarmId, int ZoneId, int AdminId, int SecondAdminId, string SecondAdminEmail, string OwnerEmail,
    int PaperContractId, int AssignmentId, int ElectronicRentalId, int ContractId, int SerialId, int MissionId)
{
    public static async Task<IncidentBrowserFixture> CreateAsync(ApiFactory factory)
    {
        var graph = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        var secondAdmin = new User { Email = "schedule-admin@example.test", FullName = "Quản trị viên lịch", IsActive = true, CreatedAt = now };
        secondAdmin.PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordService>().Hash(secondAdmin, "Test-password-123!");
        var adminRole = await db.Roles.SingleAsync(x => x.Name == RoleNames.FarmAdministrator);
        secondAdmin.UserRoles.Add(new UserRole { RoleId = adminRole.Id });
        db.Users.Add(secondAdmin);
        var rental = await db.Set<ElectronicRental>().SingleAsync(x => x.Id == graph.ElectronicRentalId);
        rental.ActivatedAt = now;
        rental.SnapshotJson = JsonSerializer.Serialize(new ElectronicRentalRepository.Snapshot(
            "Vườn kiểm thử MF03", "", "Chủ vườn", factory.SeedOwnerEmail, [], []), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var gateway = new Gateway { Code = "MF03-PAPER", Name = "Thiết bị hợp đồng giấy", GatewayType = "ESP32", CreatedAt = now };
        var uav = new Uav { Code = "MF03-PAPER-UAV", Name = "UAV hợp đồng giấy", Status = "READY", CreatedAt = now };
        var mission = new Mission { FarmId = graph.FarmId, UavId = graph.UavId, GatewayId = graph.GatewayId,
            Name = "Nhiệm vụ kiểm thử", CreatedByUserId = graph.OwnerId, Status = MissionStatus.FAILED, CreatedAt = now };
        db.AddRange(gateway, uav, mission);
        await db.SaveChangesAsync();
        await factory.SeedRentalAsync(graph.FarmId, uav.Id, gateway.Id);
        var paper = await db.RentalDeviceAssignments.SingleAsync(x => x.GatewayId == gateway.Id);
        var serial = await db.Set<InstallationDeviceSetup>().Where(x => x.SensorNodeId == graph.ZoneBNodeId)
            .Select(x => x.StockSerialId).SingleAsync();
        return new(graph.FarmId, graph.ZoneBId, graph.AdminId, secondAdmin.Id, secondAdmin.Email, factory.SeedOwnerEmail,
            paper.ContractId, paper.Id, rental.Id, graph.ContractId, serial, mission.Id);
    }

    public sealed record MaintenanceRun(int PaperId, int ZoneId, int JobId, int TechnicianId, string TechnicianEmail);

    public async Task<MaintenanceRun> PrepareMaintenanceAsync(ApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        var tech = new User { Email = "maintenance-technician@example.test", FullName = "Kỹ thuật viên bảo trì", IsActive = true, CreatedAt = now };
        tech.PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordService>().Hash(tech, "Test-password-123!");
        tech.UserRoles.Add(new UserRole { RoleId = await db.Roles.Where(r => r.Name == RoleNames.Technician).Select(r => r.Id).SingleAsync() });
        db.Users.Add(tech);
        await db.SaveChangesAsync();

        var term = await db.Set<ElectronicRentalZone>().SingleAsync(x => x.ZoneId == ZoneId && x.ElectronicRentalId == ElectronicRentalId);
        var reminderAt = term.StartsAt.ToOffset(TimeSpan.FromHours(7)).AddMonths(3).ToUniversalTime().AddDays(-7);
        var paper = new MaintenanceSchedule { RentalDeviceAssignmentId = AssignmentId, TechnicianId = tech.Id, Policy = "Bảo trì cổng kết nối",
            IntervalDays = 30, NextDueAt = now, CreatedById = AdminId, UpdatedById = AdminId, CreatedAt = now, UpdatedAt = now };
        var zone = new MaintenanceSchedule { ElectronicRentalZoneId = term.Id, TechnicianId = tech.Id, Policy = "Nhắc bảo dưỡng khu vực",
            IntervalMonths = 3, NextDueAt = reminderAt, CreatedById = AdminId, UpdatedById = AdminId, CreatedAt = now, UpdatedAt = now };
        db.MaintenanceSchedules.AddRange(paper, zone);
        await db.SaveChangesAsync();

        foreach (var (schedule, at) in new[] { (paper, now), (zone, reminderAt) })
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                await using var worker = factory.Services.CreateAsyncScope();
                var repository = worker.ServiceProvider.GetRequiredService<IMaintenanceScheduleRepository>();
                Assert.Equal(attempt == 0 ? 1 : 0, await repository.ProcessDueAsync(schedule.Id, at, default));
            }
        }
        var scheduledJob = await db.MaintenanceOccurrences.SingleAsync(x => x.ScheduleId == paper.Id);
        Assert.NotNull(scheduledJob.JobId);
        Assert.Null((await db.MaintenanceOccurrences.SingleAsync(x => x.ScheduleId == zone.Id)).JobId);
        return new(paper.Id, zone.Id, scheduledJob.JobId.Value, tech.Id, tech.Email);
    }

    public async Task VerifyReceiptsAsync(AppDbContext db)
    {
        var records = await db.DeviceIncidents.OrderBy(x => x.Id).ToListAsync();
        Assert.Equal(5, records.Count);
        var notices = await db.Notifications.Where(x => x.Subject == "Đã báo sự cố thiết bị" ||
            x.Subject == "Đã báo sự cố dữ liệu thiết bị").ToListAsync();
        Assert.Equal(4 * records.Count, notices.Count);
        foreach (var record in records)
        {
            Assert.Equal(FarmId, record.FarmId);
            Assert.Equal(ZoneId, record.ReportedZoneId);
            var recipients = notices.Where(x => x.Message.StartsWith($"Sự cố #{record.Id} ", StringComparison.Ordinal)).ToList();
            foreach (var adminId in new[] { AdminId, SecondAdminId })
                Assert.Equal(new[] { NotificationChannel.WEB, NotificationChannel.EMAIL }.Order(),
                    recipients.Where(x => x.UserId == adminId).Select(x => x.Channel).Order());
            Console.WriteLine($"Verified incident #{record.Id} and both channels for both administrators.");
        }
    }
}
