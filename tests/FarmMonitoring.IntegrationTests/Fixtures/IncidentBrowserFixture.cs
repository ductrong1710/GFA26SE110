using System.Text.Json;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public sealed record IncidentBrowserFixture(int FarmId, int ZoneId, int AdminId, string OwnerEmail,
    int PaperContractId, int AssignmentId, int ElectronicRentalId, int ContractId, int SerialId, int MissionId)
{
    public static async Task<IncidentBrowserFixture> CreateAsync(ApiFactory factory)
    {
        var graph = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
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
        return new(graph.FarmId, graph.ZoneBId, graph.AdminId, factory.SeedOwnerEmail,
            paper.ContractId, paper.Id, rental.Id, graph.ContractId, serial, mission.Id);
    }

    public async Task VerifyReceiptsAsync(AppDbContext db)
    {
        var records = await db.DeviceIncidents.OrderBy(x => x.Id).ToListAsync();
        Assert.Equal(3, records.Count);
        var notices = await db.Notifications.Where(x => x.Subject == "Đã báo sự cố thiết bị" ||
            x.Subject == "Đã báo sự cố dữ liệu thiết bị").ToListAsync();
        Assert.Equal(2 * records.Count, notices.Count);
        foreach (var record in records)
        {
            Assert.Equal(FarmId, record.FarmId);
            Assert.Equal(ZoneId, record.ReportedZoneId);
            var recipients = notices.Where(x => x.Message.StartsWith($"Sự cố #{record.Id} ", StringComparison.Ordinal)).ToList();
            Assert.All(recipients, notice => Assert.Equal(AdminId, notice.UserId));
            Assert.Equal(new[] { NotificationChannel.WEB, NotificationChannel.EMAIL }.Order(),
                recipients.Select(x => x.Channel).Order());
            Console.WriteLine($"Verified incident #{record.Id} and both administrator notification channels.");
        }
    }
}
