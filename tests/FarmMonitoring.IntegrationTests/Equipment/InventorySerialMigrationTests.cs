using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class InventorySerialMigrationTests
{
    [Fact]
    public async Task MigrationPreservesLegacyRowsAndSeedsNumericHighWaterWithoutClaimingAmbiguousPrefixes()
    {
        await using var historical = new ApiFactory { InitialMigration = "20261207120000_Mf01ReturnVisitScope" };
        await historical.InitializeAsync();
        await using var scope = historical.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO inventory_device_types ("Sku", "Title", "Active") VALUES
                ('MIG-Q', 'Legacy import', TRUE), ('MIG-A-B', 'Ambiguous A', TRUE), ('MIG-A', 'Ambiguous B', TRUE);
            INSERT INTO stock_imports ("ActorId", "CreatedAt", code)
                SELECT id, now(), 'MIG-Q-RECEIPT' FROM users WHERE email = 'admin@example.com';
            INSERT INTO inventory_devices ("ProductId", "StockImportId", "DeviceCode", "BatchCode", "ImportDate", "Status")
                SELECT p."Id", r."Id", v.serial, v.batch, DATE '2026-01-01', v.status
                FROM (VALUES ('MIG-Q', 'MIG-Q-LOT-9999', ' lot ', 'Retired'),
                    ('MIG-Q', 'MIG-Q-LOT-10000', 'LOT', 'Available'),
                    ('MIG-Q', 'OLD-UNBATCHED', NULL, 'Available'),
                    ('MIG-A-B', 'LEGACY-A', 'C', 'Available'),
                    ('MIG-A', 'LEGACY-B', 'B-C', 'Available')) v(sku, serial, batch, status)
                JOIN inventory_device_types p ON p."Sku" = v.sku
                CROSS JOIN stock_imports r WHERE r.code = 'MIG-Q-RECEIPT';
            """);
        await db.GetService<IMigrator>().MigrateAsync();
        var rows = await db.Set<InventoryDevice>().Where(x => x.StockImportId ==
            db.Set<StockImport>().Where(r => r.Code == "MIG-Q-RECEIPT").Select(r => r.Id).Single()).ToListAsync();
        Assert.Equal(5, rows.Count);
        Assert.Equal(" lot ", rows.Single(x => x.DeviceCode == "MIG-Q-LOT-9999").BatchCode);
        Assert.Equal(InventoryDeviceStatus.Retired, rows.Single(x => x.DeviceCode == "MIG-Q-LOT-9999").Status);
        Assert.Null(rows.Single(x => x.DeviceCode == "OLD-UNBATCHED").BatchCode);
        Assert.Equal(10000, await db.Database.SqlQuery<long>($"""
            SELECT last_sequence AS "Value" FROM inventory_serial_counters WHERE prefix = 'MIG-Q-LOT-'
            """).SingleAsync());
        Assert.Equal(0, await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM inventory_serial_counters WHERE prefix = 'MIG-A-B-C-'
            """).SingleAsync());
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
