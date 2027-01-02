using System.Security.Cryptography;
using FarmMonitoring.Application.Features.Alerts;
using FarmMonitoring.Application.Features.Auth;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Infrastructure.BackgroundJobs;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace FarmMonitoring.IntegrationTests;

public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string databaseName = "farm_auth_tests_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
    private readonly string adminConnection = GetTestConnection();
    public string SigningKey { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
    public string DeviceKey { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
    public bool SeedAccounts { get; init; } = true;
    public bool EnableFarmRentalTesting { get; init; }
    public string SeedAccountDomain { get; init; } = "example.com";
    public string SeedAdminEmail => $"admin@{SeedAccountDomain}";
    public string SeedOwnerEmail => $"owner@{SeedAccountDomain}";
    internal string SeedEngineerEmail => $"engineer@{SeedAccountDomain}";
    public Action<EmailMessage>? EmailObserver { get; init; }
    public string? InitialMigration { get; init; }
    public IPayOsClient? PaymentProvider { get; init; }
    private bool databaseCreated;
    private readonly TaskCompletionSource migrated = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public string ConnectionString => new NpgsqlConnectionStringBuilder(adminConnection) { Database = databaseName }.ConnectionString;

    private static string GetTestConnection()
    {
        var options = new DatabaseOptions { ConnectionString = Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION") ?? "" };
        if (!options.IsTestConnection(cluster: true))
            throw new InvalidOperationException("Use scripts/Test-Postgres.ps1 or the dedicated CI PostgreSQL cluster.");
        return options.ConnectionString;
    }

    internal async Task<TestMailbox> DeliverPendingEmailAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var mailbox = scope.ServiceProvider.GetRequiredService<TestMailbox>();
        var delivery = new EmailDeliveryService(scope.ServiceProvider.GetRequiredService<IEmailDeliveryRepository>(),
            mailbox, new EmailDeliverySettings { Enabled = true, BatchSize = 1000, ConsultationAppUrl = "https://smartfarm.example.test" },
            TimeProvider.System, scope.ServiceProvider.GetRequiredService<IAccountSetupToken>());
        await delivery.RunOnceAsync(default);
        return mailbox;
    }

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
            ["SiteVisitLeadTime:Enabled"] = "false",
            ["SiteVisitPricing:Version"] = "TEST-1",
            ["SiteVisitPricing:T1Km"] = "20",
            ["SiteVisitPricing:T2Km"] = "80",
            ["SiteVisitPricing:Offices:OFFICE_1"] = "Trụ sở 1",
            ["SiteVisitPricing:Offices:OFFICE_2"] = "Trụ sở 2",
            ["MaintenanceScheduler:Enabled"] = "false",
            ["Email:Enabled"] = "false",
            ["Email:WorkerEnabled"] = "false",
            ["Email:Host"] = "",
            ["Email:Username"] = "",
            ["Email:Password"] = ""
        }));
        builder.ConfigureServices(services =>
        {
            // Resolving Services starts the host before InitializeAsync can migrate the database.
            // Keep the actual workers, clocks and service scopes, including on child hosts.
            DeferUntilMigrated<ConsultationAssignmentWorker>(services);
            DeferUntilMigrated<InstallationTestDeadlineWorker>(services);
            DeferUntilMigrated<Mf01ScheduleWorker>(services);
            services.AddControllers().AddApplicationPart(typeof(RoleProbeController).Assembly);
            services.RemoveAll<IEmailSender>();
            services.AddSingleton(provider => new TestMailbox(provider.GetRequiredService<EmailDeliverySettings>()) { OnSend = EmailObserver });
            services.AddSingleton<IEmailSender>(provider => provider.GetRequiredService<TestMailbox>());
            if (EnableFarmRentalTesting) services.AddSingleton(new FarmRentalTestingOptions(true));
            if (PaymentProvider is not null)
            {
                services.RemoveAll<IPayOsClient>();
                services.AddSingleton(PaymentProvider);
            }
        });
    }

    private void DeferUntilMigrated<T>(IServiceCollection services) where T : BackgroundService
    {
        var registration = services.Single(s => s.ServiceType == typeof(IHostedService) && s.ImplementationType == typeof(T));
        services.Remove(registration);
        services.AddSingleton<T>();
        services.AddSingleton<IHostedService>(provider => new MigratedWorker(
            provider.GetRequiredService<T>(), migrated.Task, InitialMigration is null ? null : provider.GetRequiredService<IServiceScopeFactory>()));
    }

    private sealed class MigratedWorker(BackgroundService worker, Task ready, IServiceScopeFactory? historical) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await ready.WaitAsync(stoppingToken);
            // Upgrade tests start at an older checkpoint. A later migration can make the schema current.
            if (historical is not null)
            {
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
                do
                {
                    await using var scope = historical.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    if (!(await db.Database.GetPendingMigrationsAsync(stoppingToken)).Any()) break;
                } while (await timer.WaitForNextTickAsync(stoppingToken));
            }
            await worker.StartAsync(stoppingToken);
            try { await worker.ExecuteTask!.WaitAsync(stoppingToken); }
            finally { await worker.StopAsync(CancellationToken.None); }
        }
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
        migrated.SetResult();
        if (!SeedAccounts) return;
        var passwords = scope.ServiceProvider.GetRequiredService<IPasswordService>();
        foreach (var (email, active, roleId) in new[] { (SeedAdminEmail, true, 1), ($"disabled@{SeedAccountDomain}", false, 1), (SeedOwnerEmail, true, 3), (SeedEngineerEmail, true, 4) })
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
        // Each xUnit test owns a separate database. Clearing every pool here races
        // other parallel ApiFactory instances while they are still using theirs.
        await using var databasePoolConnection = new NpgsqlConnection(ConnectionString);
        NpgsqlConnection.ClearPool(databasePoolConnection);
        // The local harness deletes its private cluster after all tests finish.
        // Deferring database removal avoids concurrent DROP DATABASE checkpoints on Windows.
        if (Environment.GetEnvironmentVariable("SMARTFARM_DISPOSABLE_POSTGRES_RUN") == "1")
        {
            databaseCreated = false;
            return;
        }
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
        var ownerId = await db.Users.Where(x => x.Email == SeedOwnerEmail).Select(x => x.Id).SingleAsync();
        var engineerId = await db.Users.Where(x => x.Email == SeedEngineerEmail).Select(x => x.Id).SingleAsync();
        var adminId = await db.Users.Where(x => x.Email == SeedAdminEmail).Select(x => x.Id).SingleAsync();
        var now = DateTimeOffset.UtcNow;
        var consultation = new Consultation { CustomerName = "Rental fixture", Phone = "0901234567", FarmLocation = "Test farm", ServiceNeed = "Monitoring", Content = "Test agreement",
            FarmId = farmId, OwnerId = ownerId, EngineerId = engineerId, CreatedAt = now, Status = ConsultationStatus.COMPLETED };
        var survey = new FarmSurvey { Consultation = consultation, EngineerId = engineerId, Revision = 1, FarmName = "Test farm", FarmLocation = "Test", MonitoringNeeds = "Monitoring", CreatedAt = now };
        var zone = new SurveyZone { Survey = survey, Name = "Installed", InstallationLocation = "Test field" };
        var proposal = new DeviceProposal { Consultation = consultation, Survey = survey, Revision = 1, CreatedByUserId = engineerId, RentalMonths = 12, RequestedInstallationAt = now, CreatedAt = now, Status = ProposalStatus.SUBMITTED };
        var line = new ProposalLine { Proposal = proposal, SurveyZone = zone, DeviceType = "UAV and gateway", Quantity = 2, InstallationLocation = "Test field" };
        proposal.Lines.Add(line);
        var job = new InstallationJob { InstallationRequest = new InstallationRequest { Proposal = proposal, FarmId = farmId, OwnerId = ownerId, SubmittedByUserId = engineerId, SubmittedAt = now, Status = InstallationRequestStatus.APPROVED },
            TechnicianId = adminId, ScheduledAt = now, CreatedAt = now, Status = InstallationJobStatus.APPROVED };
        if (InitialMigration is not null)
        {
            // Historical fixtures cannot insert columns introduced by the current model.
            consultation.Id = await db.Database.SqlQuery<int>($"INSERT INTO consultations (customer_name,phone,farm_location,service_need,content,farm_id,owner_id,engineer_id,created_at,status) VALUES ({consultation.CustomerName},{consultation.Phone},{consultation.FarmLocation},{consultation.ServiceNeed},{consultation.Content},{farmId},{ownerId},{engineerId},{now},'COMPLETED') RETURNING id AS \"Value\"").AsAsyncEnumerable().FirstAsync();
            db.Attach(consultation);
            proposal.Lines.Clear();
            db.Set<SurveyZone>().Add(zone); await db.SaveChangesAsync();
            proposal.Id = await db.Database.SqlQuery<int>($"INSERT INTO device_proposals (consultation_id,survey_id,revision,created_by_user_id,rental_months,requested_installation_at,status,created_at) VALUES ({consultation.Id},{survey.Id},1,{engineerId},12,{now},'SUBMITTED',{now}) RETURNING id AS \"Value\"").AsAsyncEnumerable().FirstAsync();
            db.Attach(proposal);
            job.InstallationRequest.Id = await db.Database.SqlQuery<int>($"""
                INSERT INTO installation_requests (proposal_id, farm_id, owner_id, submitted_by_user_id, submitted_at, status)
                VALUES ({proposal.Id}, {farmId}, {ownerId}, {engineerId}, {now}, 'APPROVED')
                RETURNING id AS "Value"
                """).AsAsyncEnumerable().FirstAsync();
            line.Id = await db.Database.SqlQuery<int>($"INSERT INTO proposal_lines (proposal_id,survey_zone_id,device_type,quantity,installation_location) VALUES ({proposal.Id},{zone.Id},{line.DeviceType},{line.Quantity},{line.InstallationLocation}) RETURNING id AS \"Value\"").AsAsyncEnumerable().FirstAsync();
            job.Id = await db.Database.SqlQuery<int>($"INSERT INTO installation_jobs (installation_request_id,technician_id,scheduled_at,status,revision,created_at) VALUES ({job.InstallationRequest.Id},{adminId},{now},'APPROVED',1,{now}) RETURNING id AS \"Value\"").AsAsyncEnumerable().FirstAsync();
        }
        else { db.InstallationJobs.Add(job); await db.SaveChangesAsync(); }
        var allocations = new List<InstallationDeviceAllocation> {
            new InstallationDeviceAllocation { JobId = job.Id, ProposalLineId = line.Id, GatewayId = gatewayId, Code = "fixture-gateway", Name = "Gateway", AllocatedByUserId = adminId, AllocatedAt = now } };
        if (uavId.HasValue)
            allocations.Add(new InstallationDeviceAllocation { JobId = job.Id, ProposalLineId = line.Id, UavId = uavId, Code = "fixture-uav", Name = "UAV", AllocatedByUserId = adminId, AllocatedAt = now });
        db.InstallationDeviceAllocations.AddRange(allocations); await db.SaveChangesAsync();
        db.RentalContracts.Add(new RentalContract { InstallationJobId = job.Id, FarmId = farmId, OwnerId = ownerId, StartAt = now.AddDays(-1), EndAt = now.AddYears(1), Status = RentalStatus.ACTIVE, CreatedAt = now,
            Devices = allocations.Select(a => new RentalDeviceAssignment { InstallationAllocationId = a.Id, UavId = a.UavId, GatewayId = a.GatewayId, Code = a.Code, Name = a.Name, InstallationLocation = "Test field" }).ToList() });
        await db.SaveChangesAsync();
    }

    public async Task<int> SeedSensorGatewayRegistrationAsync(int farmId, int sensorNodeId, int uavGatewayId)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var admin = await db.Users.SingleAsync(x => x.Email == SeedAdminEmail);
        var now = DateTimeOffset.UtcNow;
        var sensorGateway = new Gateway { Code = "sensor-gateway-" + Guid.NewGuid().ToString("N"), Name = "Sensor Gateway",
            GatewayType = GatewayTypes.Sensor, Status = "ONLINE", CreatedAt = now };
        db.Gateways.Add(sensorGateway);
        await db.SaveChangesAsync();

        var contract = await db.RentalContracts.Include(x => x.InstallationJob)
            .ThenInclude(x => x.InstallationRequest).ThenInclude(x => x.Proposal)
            .SingleAsync(x => x.FarmId == farmId && x.Devices.Any(d => d.GatewayId == uavGatewayId));
        var job = contract.InstallationJob;
        var proposal = job.InstallationRequest.Proposal;
        var line = await db.Set<ProposalLine>().Where(x => x.ProposalId == proposal.Id).FirstAsync();
        var hold = await db.Set<RentalStockHold>().SingleOrDefaultAsync(x => x.DeviceProposalId == proposal.Id);
        if (hold is null)
        {
            hold = new RentalStockHold { DeviceProposalId = proposal.Id, Status = RentalStockHoldStatus.Confirmed, CreatedAt = now, ConfirmedAt = now };
            db.Add(hold);
            await db.SaveChangesAsync();
        }
        var trip = await db.Set<InstallationTrip>().SingleOrDefaultAsync(x => x.JobId == job.Id);
        if (trip is null)
        {
            trip = new InstallationTrip { JobId = job.Id, Number = 77, TechnicianId = admin.Id, PlanJson = "{}" };
            db.Add(trip);
            await db.SaveChangesAsync();
        }
        var report = await db.Set<InstallationStockReport>().SingleOrDefaultAsync(x => x.JobId == job.Id);
        if (report is null)
        {
            report = new InstallationStockReport { JobId = job.Id, HoldId = hold.Id, TechnicianId = admin.Id,
                Version = 77, TripId = trip.Id, Status = InstallationStockReportStatus.Approved };
            db.Add(report);
            await db.SaveChangesAsync();
        }
        var product = new InventoryDeviceType { Title = "Sensor gateway fixture", Active = true };
        var import = new StockImport { ActorId = admin.Id, CreatedAt = now };
        db.AddRange(product, import);
        await db.SaveChangesAsync();
        var inventory = new InventoryDevice { ProductId = product.Id, StockImportId = import.Id,
            DeviceCode = "SENSOR-GW-STOCK-" + Guid.NewGuid().ToString("N"), ImportDate = DateOnly.FromDateTime(now.UtcDateTime),
            Status = InventoryDeviceStatus.Issued };
        db.Add(inventory);
        await db.SaveChangesAsync();
        var serial = new InstallationStockSerial { ReportId = report.Id, InventoryDeviceId = inventory.Id, ProposalLineId = line.Id };
        db.Add(serial);
        var gatewayAllocation = new InstallationDeviceAllocation { JobId = job.Id, ProposalLineId = line.Id,
            GatewayId = sensorGateway.Id, Code = "SENSOR-GW-ALLOC-" + Guid.NewGuid().ToString("N"), Name = "Sensor Gateway",
            AllocatedByUserId = admin.Id, AllocatedAt = now };
        var nodeAllocation = new InstallationDeviceAllocation { JobId = job.Id, ProposalLineId = line.Id,
            SensorNodeId = sensorNodeId, Code = "SENSOR-NODE-ALLOC-" + Guid.NewGuid().ToString("N"), Name = "Sensor Node",
            AllocatedByUserId = admin.Id, AllocatedAt = now };
        db.AddRange(gatewayAllocation, nodeAllocation);
        await db.SaveChangesAsync();
        var zoneId = await db.SensorNodes.Where(x => x.Id == sensorNodeId).Select(x => x.ZoneId).SingleAsync();
        db.Add(new InstallationDeviceSetup { StockSerialId = serial.Id, TripId = trip.Id, ZoneId = zoneId,
            GatewayId = sensorGateway.Id, Latitude = 0, Longitude = 0, FunctionalCheck = true, ConfiguredAt = now });
        db.RentalDeviceAssignments.AddRange(
            new RentalDeviceAssignment { ContractId = contract.Id, InstallationAllocationId = gatewayAllocation.Id,
                GatewayId = sensorGateway.Id, Code = gatewayAllocation.Code, Name = gatewayAllocation.Name, InstallationLocation = "Zone" },
            new RentalDeviceAssignment { ContractId = contract.Id, InstallationAllocationId = nodeAllocation.Id,
                SensorNodeId = sensorNodeId, Code = nodeAllocation.Code, Name = nodeAllocation.Name, InstallationLocation = "Zone" });
        db.GatewaySensorRegistrations.Add(new GatewaySensorRegistration { UavGatewayId = uavGatewayId,
            SensorGatewayId = sensorGateway.Id, SensorNodeId = sensorNodeId, RegisteredAt = now, RegisteredByUserId = admin.Id });
        await db.SaveChangesAsync();
        return sensorGateway.Id;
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
