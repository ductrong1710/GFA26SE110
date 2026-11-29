using System.Security.Cryptography;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FarmMonitoring.IntegrationTests;

public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string databaseName = "farm_auth_tests_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
    private readonly string adminConnection = Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION")
        ?? throw new InvalidOperationException("Set TEST_POSTGRES_CONNECTION to an isolated PostgreSQL server (database creation permission required), or use scripts/Test-Postgres.ps1.");
    public string SigningKey { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
    public string DeviceKey { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
    public bool SeedAccounts { get; init; } = true;
    public string? InitialMigration { get; init; }
    private bool databaseCreated;
    public string ConnectionString => new NpgsqlConnectionStringBuilder(adminConnection) { Database = databaseName }.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = ConnectionString,
            ["Jwt:Issuer"] = "FarmMonitoring.Tests", ["Jwt:Audience"] = "FarmMonitoring.Tests.Client",
            ["Jwt:SecretKey"] = SigningKey,
            ["SEED_ADMIN_EMAIL"] = "", ["SEED_ADMIN_PASSWORD"] = "",
            ["Logging:LogLevel:Default"] = "Warning",
            ["Monitoring:Enabled"] = "false",
            // Fictional MF-01 thresholds for integration tests only.
            ["SiteVisitPricing:Version"] = "TEST-1",
            ["SiteVisitPricing:T1Km"] = "20",
            ["SiteVisitPricing:T2Km"] = "80",
            ["SiteVisitPricing:Offices:OFFICE_1"] = "Trụ sở 1",
            ["SiteVisitPricing:Offices:OFFICE_2"] = "Trụ sở 2",
            ["MaintenanceScheduler:Enabled"] = "false"
        }));
        builder.ConfigureServices(services => services.AddControllers().AddApplicationPart(typeof(RoleProbeController).Assembly));
    }

    public async Task InitializeAsync()
    {
        await using var connection = new NpgsqlConnection(adminConnection);
        await connection.OpenAsync();
        // Identifier is generated only from a fixed prefix plus random hexadecimal bytes.
        await using var command = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", connection);
        await command.ExecuteNonQueryAsync();
        databaseCreated = true;
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.GetService<IMigrator>().MigrateAsync(InitialMigration);
        if (!SeedAccounts) return;
        var passwords = scope.ServiceProvider.GetRequiredService<IPasswordService>();
        foreach (var (email, active, roleId) in new[] { ("admin@example.com", true, 1), ("disabled@example.com", false, 1), ("owner@example.com", true, 3), ("engineer@example.com", true, 4) })
        {
            var user = new User { Email = email, FullName = "Test Account", IsActive = active, CreatedAt = DateTimeOffset.UtcNow };
            user.PasswordHash = passwords.Hash(user, "Test-password-123!");
            if (InitialMigration is not null)
            {
                // Historical schema fixtures must not insert columns from the latest EF model.
                await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO users (email, full_name, password_hash, is_active, created_at) VALUES ({email}, {user.FullName}, {user.PasswordHash}, {active}, {user.CreatedAt})");
                await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO user_roles (user_id, role_id) SELECT id, {roleId} FROM users WHERE email = {email}");
                continue;
            }
            user.UserRoles.Add(new UserRole { RoleId = roleId });
            db.Users.Add(user);
        }
        await db.SaveChangesAsync();
    }

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (!databaseCreated) return;
        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(adminConnection);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{databaseName}\" WITH (FORCE)", connection);
        await command.ExecuteNonQueryAsync();
        databaseCreated = false;
    }

    public async Task SeedDeviceCredentialAsync(int gatewayId)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.GatewayCredentials.AnyAsync(x => x.GatewayId == gatewayId && x.IsActive)) return;
        db.GatewayCredentials.Add(new GatewayCredential
        {
            GatewayId = gatewayId,
            KeyHash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(DeviceKey))),
            KeyPrefix = DeviceKey[..8], CreatedAt = DateTimeOffset.UtcNow, IsActive = true
        });
        await db.SaveChangesAsync();
    }
    public async Task AssignFarmAsync(int farmId, params string[] emails)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ids = await db.Users.Where(x => emails.Contains(x.Email)).Select(x => x.Id).ToArrayAsync();
        Assert.Equal(emails.Length, ids.Length);
        foreach (var id in ids) db.UserFarms.Add(new UserFarm { FarmId = farmId, UserId = id, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
    }

    public async Task SeedRentalAsync(int farmId, int? uavId, int gatewayId)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var owner = await db.Users.SingleAsync(x => x.Email == "owner@example.com");
        var engineer = await db.Users.SingleAsync(x => x.Email == "engineer@example.com");
        var admin = await db.Users.SingleAsync(x => x.Email == "admin@example.com");
        var now = DateTimeOffset.UtcNow;
        var consultation = new Consultation { CustomerName = "Rental fixture", Phone = "0901234567", FarmLocation = "Test farm", ServiceNeed = "Monitoring", Content = "Test agreement",
            FarmId = farmId, OwnerId = owner.Id, EngineerId = engineer.Id, CreatedAt = now, Status = ConsultationStatus.COMPLETED };
        var survey = new FarmSurvey { Consultation = consultation, EngineerId = engineer.Id, Revision = 1, FarmName = "Test farm", FarmLocation = "Test", MonitoringNeeds = "Monitoring", CreatedAt = now };
        var zone = new SurveyZone { Survey = survey, Name = "Installed", InstallationLocation = "Test field" };
        var proposal = new DeviceProposal { Consultation = consultation, Survey = survey, Revision = 1, CreatedByUserId = engineer.Id, RentalMonths = 12, RequestedInstallationAt = now, CreatedAt = now, Status = ProposalStatus.SUBMITTED };
        var line = new ProposalLine { Proposal = proposal, SurveyZone = zone, DeviceType = "UAV and gateway", Quantity = 2, InstallationLocation = "Test field" };
        proposal.Lines.Add(line);
        var job = new InstallationJob { InstallationRequest = new InstallationRequest { Proposal = proposal, FarmId = farmId, OwnerId = owner.Id, SubmittedByUserId = engineer.Id, SubmittedAt = now, Status = InstallationRequestStatus.APPROVED },
            TechnicianId = admin.Id, ScheduledAt = now, CreatedAt = now, Status = InstallationJobStatus.APPROVED };
        if (InitialMigration is not null)
        {
            // Historical fixtures cannot insert columns introduced by the current model.
            consultation.Id = await db.Database.SqlQuery<int>($"INSERT INTO consultations (customer_name,phone,farm_location,service_need,content,farm_id,owner_id,engineer_id,created_at,status) VALUES ({consultation.CustomerName},{consultation.Phone},{consultation.FarmLocation},{consultation.ServiceNeed},{consultation.Content},{farmId},{owner.Id},{engineer.Id},{now},'COMPLETED') RETURNING id AS \"Value\"").AsAsyncEnumerable().FirstAsync();
            db.Attach(consultation);
            proposal.Lines.Clear();
            db.Set<SurveyZone>().Add(zone); await db.SaveChangesAsync();
            proposal.Id = await db.Database.SqlQuery<int>($"INSERT INTO device_proposals (consultation_id,survey_id,revision,created_by_user_id,rental_months,requested_installation_at,status,created_at) VALUES ({consultation.Id},{survey.Id},1,{engineer.Id},12,{now},'SUBMITTED',{now}) RETURNING id AS \"Value\"").AsAsyncEnumerable().FirstAsync();
            db.Attach(proposal);
            db.InstallationRequests.Add(job.InstallationRequest); await db.SaveChangesAsync();
            line.Id = await db.Database.SqlQuery<int>($"INSERT INTO proposal_lines (proposal_id,survey_zone_id,device_type,quantity,installation_location) VALUES ({proposal.Id},{zone.Id},{line.DeviceType},{line.Quantity},{line.InstallationLocation}) RETURNING id AS \"Value\"").AsAsyncEnumerable().FirstAsync();
            job.Id = await db.Database.SqlQuery<int>($"INSERT INTO installation_jobs (installation_request_id,technician_id,scheduled_at,status,revision,created_at) VALUES ({job.InstallationRequest.Id},{admin.Id},{now},'APPROVED',1,{now}) RETURNING id AS \"Value\"").AsAsyncEnumerable().FirstAsync();
        }
        else { db.InstallationJobs.Add(job); await db.SaveChangesAsync(); }
        var allocations = new List<InstallationDeviceAllocation> {
            new InstallationDeviceAllocation { JobId = job.Id, ProposalLineId = line.Id, GatewayId = gatewayId, Code = "fixture-gateway", Name = "Gateway", AllocatedByUserId = admin.Id, AllocatedAt = now } };
        if (uavId.HasValue)
            allocations.Add(new InstallationDeviceAllocation { JobId = job.Id, ProposalLineId = line.Id, UavId = uavId, Code = "fixture-uav", Name = "UAV", AllocatedByUserId = admin.Id, AllocatedAt = now });
        db.InstallationDeviceAllocations.AddRange(allocations); await db.SaveChangesAsync();
        db.RentalContracts.Add(new RentalContract { InstallationJobId = job.Id, FarmId = farmId, OwnerId = owner.Id, StartAt = now.AddDays(-1), EndAt = now.AddYears(1), Status = RentalStatus.ACTIVE, CreatedAt = now,
            Devices = allocations.Select(a => new RentalDeviceAssignment { InstallationAllocationId = a.Id, UavId = a.UavId, GatewayId = a.GatewayId, Code = a.Code, Name = a.Name, InstallationLocation = "Test field" }).ToList() });
        await db.SaveChangesAsync();
    }

    // Direct application integrity tests supply an actor, but still use real DB role/membership checks.
    public static T HumanService<T>(IServiceProvider services, int userId) where T : class
    {
        var access = new FarmMonitoring.Application.Features.Farms.FarmAccessService(
            services.GetRequiredService<IFarmAccessRepository>(), services.GetRequiredService<IAuthRepository>(), new TestUser(userId));
        return typeof(T).GetConstructors().Any(c => c.GetParameters().Any(p => p.ParameterType == typeof(ICurrentUser)))
            ? ActivatorUtilities.CreateInstance<T>(services, access, new TestUser(userId))
            : ActivatorUtilities.CreateInstance<T>(services, access);
    }
    private sealed record TestUser(int Id) : ICurrentUser { public int? UserId => Id; }

    public HttpClient CreateApiClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
    });
}

[CollectionDefinition("PostgreSQL Auth")]
public sealed class AuthCollection : ICollectionFixture<ApiFactory>;
