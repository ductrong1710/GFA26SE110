using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FarmMonitoring.IntegrationTests;

public sealed class ServiceMaterialMigrationTests
{
    private const string Previous = "20261208044809_Mf03IncidentIntakeMetadata";
    private const string Materials = "20261208093208_Mf03ServiceMaterials";

    [Fact]
    public async Task Upgrading_preserves_issued_installation_serials_and_existing_movements()
    {
        await using var factory = new ApiFactory { SeedAccountDomain = "example.test" };
        await factory.InitializeAsync();
        var farm = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Previous);
        var serial = await db.Set<InstallationStockSerial>().Where(s => s.Id == farm.ZoneASerialId)
            .Select(s => new { s.Id, s.ReportId, s.InventoryDeviceId, s.Report.Version }).SingleAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO stock_movements ("DeviceId", "ActorId", "CreatedAt", "PreviousStatus", "Status", "InstallationStockReportId")
            VALUES ({serial.InventoryDeviceId}, {farm.AdminId}, CURRENT_TIMESTAMP, NULL, 'Available', NULL),
                   ({serial.InventoryDeviceId}, {farm.AdminId}, CURRENT_TIMESTAMP, 'Available', 'Issued', {serial.ReportId})
            """);
        var legacy = db.Set<StockMovement>().AsNoTracking().OrderBy(m => m.Id)
            .Select(m => new { m.Id, m.InstallationStockReportId, DeviceId = m.Device.Id, m.ActorId, m.CreatedAt, m.PreviousStatus, m.Status });
        var before = await legacy.ToArrayAsync();
        await migrator.MigrateAsync(Materials);
        Assert.Equal(before, await legacy.ToArrayAsync());
        Assert.Equal(2, await db.Set<StockMovement>().CountAsync(m => m.ServiceMaterialSerialId == null));
        var saved = await db.Set<InstallationStockSerial>().Where(s => s.Id == serial.Id)
            .Select(s => new { s.ReportId, s.Report.Version, ReportStatus = s.Report.Status,
                s.InventoryDeviceId, DeviceStatus = s.Device.Status, s.ReleasedAt }).SingleAsync();
        Assert.Equal(serial.ReportId, saved.ReportId);
        Assert.Equal(serial.Version, saved.Version);
        Assert.Equal(InstallationStockReportStatus.Approved, saved.ReportStatus);
        Assert.Equal(serial.InventoryDeviceId, saved.InventoryDeviceId);
        Assert.Equal(InventoryDeviceStatus.Issued, saved.DeviceStatus);
        Assert.Null(saved.ReleasedAt);
        Assert.False(await db.Set<ServiceMaterialRequest>().AnyAsync());
        await migrator.MigrateAsync(Previous);
        Assert.Equal(before, await legacy.ToArrayAsync());
    }

    [Fact]
    public async Task Versioned_lines_decisions_serial_claims_and_issue_movements_enforce_database_constraints()
    {
        await using var factory = new ApiFactory { SeedAccountDomain = "example.test" };
        await factory.InitializeAsync();
        var farm = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        var incident = new DeviceIncident { FarmId = farm.FarmId, ReporterId = farm.OwnerId, Description = "Cảm biến mất tín hiệu.", ReportedAt = now };
        var job = new ServiceJob { Incident = incident, TechnicianId = farm.AdminId, ScheduledAt = now, ScheduledEndAt = now.AddHours(2), CreatedAt = now };
        var existing = await db.Set<InventoryDevice>().FindAsync(farm.ZoneAInventoryDeviceId);
        var device = new InventoryDevice { ProductId = existing!.ProductId, StockImportId = existing.StockImportId,
            DeviceCode = "MF03-SERIAL", ImportDate = DateOnly.FromDateTime(now.UtcDateTime) };
        db.AddRange(job, device);
        await db.SaveChangesAsync();
        var request = new ServiceMaterialRequest { JobId = job.Id, ClientRequestId = "request-1" };
        db.Add(request);
        await db.SaveChangesAsync();

        async Task Reject(string sqlState, FormattableString sql, string? alternateState = null)
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(sql));
            Assert.Contains(error.SqlState, new[] { sqlState, alternateState });
        }
        var actor = farm.AdminId;
        var id = request.Id;
        var sku = device.ProductId;
        var version = new ServiceMaterialVersion { RequestId = id, Version = 1, SubmittedById = actor, Reason = "Thay cảm biến." };
        db.Add(version);
        await db.SaveChangesAsync();
        Assert.NotEqual(default, version.SubmittedAt);
        await Reject(PostgresErrorCodes.ForeignKeyViolation, $"INSERT INTO service_material_versions (request_id, version, submitted_by_id, reason) VALUES ({id}, 2, -1, 'Retry')");
        await Reject(PostgresErrorCodes.CheckViolation, $"INSERT INTO service_material_lines (request_id, version, product_id, quantity) VALUES ({id}, 1, {sku}, 0)");
        var line = new ServiceMaterialLine { RequestId = id, Version = 1, ProductId = sku, Quantity = 1 };
        db.Add(line);
        await db.SaveChangesAsync();
        await Reject(PostgresErrorCodes.UniqueViolation, $"INSERT INTO service_material_lines (request_id, version, product_id, quantity) VALUES ({id}, 1, {sku}, 1)");
        await Reject(PostgresErrorCodes.RestrictViolation, $"DELETE FROM service_material_versions WHERE request_id = {id} AND version = 1", PostgresErrorCodes.ForeignKeyViolation);
        var decision = new ServiceMaterialDecision { RequestId = id, Version = 1, Stage = ServiceMaterialReviewStage.Quantity, Approved = true, ReviewedById = actor };
        var serial = new ServiceMaterialSerial { RequestId = id, Version = 1, ProductId = sku, InventoryDeviceId = device.Id, SelectedById = actor };
        db.AddRange(decision, serial);
        await db.SaveChangesAsync();
        await Reject(PostgresErrorCodes.UniqueViolation, $"""
            INSERT INTO service_material_decisions (request_id, version, stage, approved, note, reviewed_by_id)
            VALUES ({id}, 1, 'Quantity', false, 'Returned', {actor})
            """);
        db.Add(new ServiceMaterialVersion { RequestId = id, Version = 2, SubmittedById = actor, Reason = "Yêu cầu bổ sung." });
        db.Add(new ServiceMaterialLine { RequestId = id, Version = 2, ProductId = sku, Quantity = 1 });
        await db.SaveChangesAsync();
        FormattableString claim = $"""
            INSERT INTO service_material_serials (request_id, version, product_id, inventory_device_id, selected_by_id)
            VALUES ({id}, 2, {sku}, {device.Id}, {actor})
            """;
        await Reject(PostgresErrorCodes.UniqueViolation, claim);
        var installationReport = await db.Set<InstallationStockSerial>().Where(s => s.Id == farm.ZoneASerialId).Select(s => s.ReportId).SingleAsync();
        FormattableString Issue(int deviceId, int? installationReportId) => $"""
            INSERT INTO stock_movements ("DeviceId", "ActorId", "CreatedAt", "Status", service_material_serial_id, "InstallationStockReportId")
            VALUES ({deviceId}, {actor}, CURRENT_TIMESTAMP, 'Issued', {serial.Id}, {installationReportId})
            """;
        await Reject(PostgresErrorCodes.CheckViolation, Issue(device.Id, installationReport));
        await Reject(PostgresErrorCodes.ForeignKeyViolation, Issue(existing.Id, null));
        db.Add(new StockMovement { Device = device, ActorId = actor, CreatedAt = now, Status = InventoryDeviceStatus.Issued, ServiceMaterialSerialId = serial.Id });
        await db.SaveChangesAsync();
        await Reject(PostgresErrorCodes.UniqueViolation, Issue(device.Id, null));
        await Reject(PostgresErrorCodes.RestrictViolation, $"DELETE FROM service_material_serials WHERE id = {serial.Id}", PostgresErrorCodes.ForeignKeyViolation);
        serial.ReleasedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Equal(1, await db.Database.ExecuteSqlInterpolatedAsync(claim));
        var rollback = await Assert.ThrowsAsync<PostgresException>(() => db.GetService<IMigrator>().MigrateAsync(Previous));
        Assert.Contains("Cannot downgrade while service material requests exist", rollback.MessageText);
        Assert.Equal(1, await db.Set<StockMovement>().CountAsync(m => m.ServiceMaterialSerialId == serial.Id));
    }
}
