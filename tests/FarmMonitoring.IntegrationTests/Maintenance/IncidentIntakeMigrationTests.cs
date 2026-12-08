using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class IncidentIntakeMigrationTests
{
    private const string Previous = "20261207120000_Mf01ReturnVisitScope";
    private const string Intake = "20261208044809_Mf03IncidentIntakeMetadata";

    [Fact]
    public async Task Upgrade_and_clean_rollback_preserve_all_three_historical_equipment_sources()
    {
        await using var factory = new ApiFactory();
        await factory.InitializeAsync();
        var farm = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        var gateway = new Gateway { Code = "LEGACY-INCIDENT", Name = "Paper rental gateway", GatewayType = "ESP32", CreatedAt = now };
        db.Gateways.Add(gateway);
        await db.SaveChangesAsync();
        await factory.SeedRentalAsync(farm.FarmId, null, gateway.Id);
        var assignment = await db.RentalDeviceAssignments.SingleAsync(x => x.GatewayId == gateway.Id);

        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Previous);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO device_incidents (farm_id, reporter_id, description, reported_at, status, device_code,
                rental_device_assignment_id, electronic_rental_id, installation_setup_id, installed_zone_id)
            VALUES ({farm.FarmId}, {farm.OwnerId}, 'Unidentified', {now}, 'OPEN', '', NULL, NULL, NULL, NULL),
                   ({farm.FarmId}, {farm.OwnerId}, 'Paper rental', {now}, 'RESOLVED', {assignment.Code}, {assignment.Id}, NULL, NULL, NULL),
                   ({farm.FarmId}, {farm.OwnerId}, 'Installed sensor', {now}, 'OPEN', 'SENSOR-A', NULL,
                    {farm.ElectronicRentalId}, {farm.ZoneASetupId}, {farm.ZoneAId})
            """);
        var history = db.DeviceIncidents.OrderBy(x => x.Id).Select(x => new
        {
            x.Id, x.FarmId, x.ReporterId, x.Description, x.ReportedAt, x.Status, x.DeviceCode, x.MissionId,
            x.RentalDeviceAssignmentId, x.ElectronicRentalId, x.InstallationSetupId, x.InstalledZoneId
        });
        var before = await history.ToArrayAsync();
        Assert.Equal(3, before.Length);
        await migrator.MigrateAsync(Intake);
        Assert.Equal(before, await history.ToArrayAsync());
        Assert.Equal(3, await db.DeviceIncidents.CountAsync(x => x.ReportedZoneId == null && x.DetectedAt == null &&
            x.SymptomCode == null && x.ReportedImpact == null && x.ClientRequestId == null && x.PayloadHash == null));

        var mixed = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE device_incidents SET rental_device_assignment_id = {assignment.Id} WHERE electronic_rental_id = {farm.ElectronicRentalId}"));
        Assert.Equal("ck_device_incidents_equipment_source", mixed.ConstraintName);
        await migrator.MigrateAsync(Previous);
        Assert.Equal(before, await history.ToArrayAsync());
    }

    [Fact]
    public async Task Observed_zone_and_reporter_scoped_keys_survive_rejected_writes_and_rollback()
    {
        await using var factory = new ApiFactory { InitialMigration = Intake, SeedAccounts = false };
        await factory.InitializeAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var indexes = await db.Database.SqlQueryRaw<string>("""
            SELECT indexdef AS "Value" FROM pg_indexes
            WHERE schemaname = current_schema() AND tablename = 'device_incidents'
            """).ToArrayAsync();
        Assert.Contains(indexes, sql => sql.EndsWith("(reporter_id)", StringComparison.Ordinal));
        Assert.Contains(indexes, sql => sql.Contains("(reporter_id, client_request_id) WHERE (client_request_id IS NOT NULL)", StringComparison.Ordinal));
        var detected = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        var zone = new Zone { Name = "Observed zone", Farm = new Farm { Name = "Incident farm", CreatedAt = detected }, CreatedAt = detected };
        var first = new User { Email = "first@example.test", FullName = "First reporter", CreatedAt = detected };
        var second = new User { Email = "second@example.test", FullName = "Second reporter", CreatedAt = detected };
        db.Zones.Add(zone);
        db.Users.AddRange(first, second);
        await db.SaveChangesAsync();
        const string key = "report-1";
        var incident = new DeviceIncident
        {
            FarmId = zone.FarmId, ReporterId = first.Id, Description = "Soil readings stopped", ReportedAt = detected.AddHours(1),
            ReportedZoneId = zone.Id, DetectedAt = detected, SymptomCode = "DATA_LOSS", ReportedImpact = "Irrigation check delayed",
            ClientRequestId = key, PayloadHash = new string('a', 64)
        };
        db.DeviceIncidents.Add(incident);
        await db.SaveChangesAsync();

        Task<int> InsertReport(int reporterId, string? requestId) => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO device_incidents (farm_id, reporter_id, description, reported_at, status, device_code, client_request_id)
            VALUES ({zone.FarmId}, {reporterId}, 'Follow-up', {detected}, 'OPEN', '', {requestId})
            """);
        Assert.Equal(1, await InsertReport(second.Id, key));
        Assert.Equal(1, await InsertReport(first.Id, null));
        Assert.Equal(1, await InsertReport(first.Id, null));
        var duplicate = await Assert.ThrowsAsync<PostgresException>(() => InsertReport(first.Id, key));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
        Assert.Equal("IX_device_incidents_reporter_id_client_request_id", duplicate.ConstraintName);
        var referenced = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM zones WHERE id = {zone.Id}"));
        Assert.Equal("FK_device_incidents_zones_reported_zone_id", referenced.ConstraintName);
        var rollback = await Assert.ThrowsAsync<PostgresException>(() => db.GetService<IMigrator>().MigrateAsync(Previous));
        Assert.Contains("Cannot downgrade while incident intake metadata", rollback.MessageText);
        var saved = await db.DeviceIncidents.AsNoTracking().SingleAsync(x => x.Id == incident.Id);
        Assert.Equal(zone.Id, saved.ReportedZoneId);
        Assert.Null(saved.InstalledZoneId);
        Assert.Equal(detected, saved.DetectedAt);
        Assert.Equal(incident.SymptomCode, saved.SymptomCode);
        Assert.Equal(incident.ReportedImpact, saved.ReportedImpact);
        Assert.Equal(key, saved.ClientRequestId);
        Assert.Equal(incident.PayloadHash, saved.PayloadHash);
        Assert.Equal(4, await db.DeviceIncidents.CountAsync());
    }
}
