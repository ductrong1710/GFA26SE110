using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

// Per-scenario data; ApiFactory owns the disposable database and its cleanup.
public sealed record Mf03Fixture(int AdminId, int OwnerAId, int OwnerBId,
    int TechnicianAId, int TechnicianBId, int FarmAId, int FarmBId,
    int AssignmentId, int InstallationJobId, DateTimeOffset Arrival)
{
    public static async Task<Mf03Fixture> CreateAsync(ApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var passwords = scope.ServiceProvider.GetRequiredService<IPasswordService>();
        var now = DateTimeOffset.UtcNow;
        var suffix = Guid.NewGuid().ToString("N");
        var admin = await db.Users.SingleAsync(x => x.Email == "admin@example.com");
        var ownerA = await db.Users.SingleAsync(x => x.Email == "owner@example.com");
        var engineer = await db.Users.SingleAsync(x => x.Email == "engineer@example.com");
        var ownerRole = await db.Roles.SingleAsync(x => x.Name == "FarmOwner");
        var techRole = await db.Roles.SingleAsync(x => x.Name == "Technician");
        User Account(string name, int roleId)
        {
            var user = new User { Email = $"mf03-{name}-{suffix}@example.com", FullName = name, IsActive = true, CreatedAt = now };
            user.PasswordHash = passwords.Hash(user, "Test-password-123!");
            user.UserRoles.Add(new UserRole { RoleId = roleId });
            return user;
        }
        var ownerB = Account("owner-b", ownerRole.Id);
        var techA = Account("tech-a", techRole.Id);
        var techB = Account("tech-b", techRole.Id);
        var farmA = new Farm { Name = $"MF03 A {suffix}", CreatedAt = now };
        var farmB = new Farm { Name = $"MF03 B {suffix}", CreatedAt = now };
        var uav = new Uav { Code = $"mf03-u-{suffix}", Name = "MF03 rented UAV", CreatedAt = now };
        var gateway = new Gateway { Code = $"mf03-g-{suffix}", Name = "MF03 gateway", GatewayType = "ESP32", CreatedAt = now };
        db.AddRange(ownerB, techA, techB, farmA, farmB, uav, gateway);
        await db.SaveChangesAsync();
        await factory.AssignFarmAsync(farmA.Id, ownerA.Email);
        await factory.AssignFarmAsync(farmB.Id, ownerB.Email);
        await factory.SeedRentalAsync(farmA.Id, uav.Id, gateway.Id);
        var assignment = await db.RentalDeviceAssignments.SingleAsync(x => x.UavId == uav.Id);

        // Separate MF-02 work, not the completed installation backing the rental.
        var consultation = new Consultation { CustomerName = "MF03 calendar fixture", Phone = "0901234567",
            FarmLocation = "Test field", ServiceNeed = "Installation", Content = "Calendar conflict fixture",
            FarmId = farmA.Id, OwnerId = ownerA.Id, EngineerId = engineer.Id, CreatedAt = now, Status = ConsultationStatus.COMPLETED };
        var survey = new FarmSurvey { Consultation = consultation, EngineerId = engineer.Id, Revision = 1,
            FarmName = farmA.Name, FarmLocation = "Test", MonitoringNeeds = "Monitoring", CreatedAt = now };
        var arrival = DateTimeOffset.FromUnixTimeSeconds(now.AddDays(7).ToUnixTimeSeconds());
        var proposal = new DeviceProposal { Consultation = consultation, Survey = survey, Revision = 1,
            CreatedByUserId = engineer.Id, RentalMonths = 12, RequestedInstallationAt = arrival,
            CreatedAt = now, Status = ProposalStatus.SUBMITTED };
        var installation = new InstallationJob { InstallationRequest = new InstallationRequest {
            Proposal = proposal, FarmId = farmA.Id, OwnerId = ownerA.Id, SubmittedByUserId = engineer.Id,
            SubmittedAt = now, Status = InstallationRequestStatus.APPROVED }, TechnicianId = techA.Id,
            ScheduledAt = arrival, ScheduledEndAt = arrival.AddHours(2), CreatedAt = now, Status = InstallationJobStatus.ASSIGNED };
        db.InstallationJobs.Add(installation);
        await db.SaveChangesAsync();
        return new(admin.Id, ownerA.Id, ownerB.Id, techA.Id, techB.Id, farmA.Id, farmB.Id, assignment.Id, installation.Id, arrival);
    }
}
