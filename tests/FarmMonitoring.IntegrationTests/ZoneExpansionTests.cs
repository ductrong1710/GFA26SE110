using System.Net;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class ZoneExpansionTests
{
    [Fact]
    public async Task B13_migrates_from_86_preserving_existing_rows_and_old_payment_branches()
    {
        const string old = "20261130220235_RentalEquipmentSupplements";
        const string migration = "20261130232155_RentalZoneExpansions";
        await using var factory = new ApiFactory { InitialMigration = old };
        await factory.InitializeAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(86, (await db.Database.GetAppliedMigrationsAsync()).Count());
        var users = await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync();
        db.Add(new RentalTermsVersion { Company = "Fixture", Terms = "Phiên bản 1", AuthorId = users[0], CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        var migrator = db.GetService<IMigrator>();
        var sql = migrator.GenerateScript(old, migration);
        Assert.DoesNotContain("DROP TABLE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TRUNCATE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DELETE FROM", sql, StringComparison.OrdinalIgnoreCase);
        await migrator.MigrateAsync(migration);
        Assert.Equal(87, (await db.Database.GetAppliedMigrationsAsync()).Count());
        Assert.Equal(users, await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync());
        Assert.Equal("Fixture", await db.Set<RentalTermsVersion>().Select(x => x.Company).SingleAsync());
        Assert.Empty(await db.Set<RentalZoneExpansion>().ToArrayAsync());
        Assert.Empty(await db.Set<RentalZoneExpansionQuote>().ToArrayAsync());
        var check = await db.Database.SqlQuery<string>($"""
            SELECT pg_get_constraintdef(oid) AS "Value"
            FROM pg_constraint WHERE conname = {"ck_payos_transaction_type_target"}
            """).SingleAsync();
        foreach (var kind in new[] { "SITE_VISIT", "RENTAL_DEPOSIT", "RENTAL_BALANCE", "SUPPLEMENT_SERVICE", "SUPPLEMENT_RENT", "ZONE_EXPANSION_RENT" })
            Assert.Contains("'" + kind + "'", check);
        using var client = factory.CreateApiClient();
        using var response = await client.GetAsync("/api/zone-expansions/42");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public void B13_uses_calendar_months_leap_days_and_caps_at_main_contract_end()
    {
        var march = new DateOnly(2027, 3, 15);
        var july = new DateOnly(2027, 7, 1);
        var capped = ZoneExpansionTerm.Calculate(march, july, 4, 0, 300_000);
        Assert.True(capped.Capped);
        Assert.Equal(july, capped.End);
        Assert.Equal((3, 16), (capped.Price.Months, capped.Price.Days));
        var leap = ZoneExpansionTerm.Calculate(new DateOnly(2028, 1, 31), new DateOnly(2028, 5, 1), 1, 1, 310_000);
        Assert.Equal(new DateOnly(2028, 3, 1), leap.End);
        Assert.Equal(320_000, leap.Price.AmountVnd);
        var late = ZoneExpansionTerm.Calculate(new DateOnly(2027, 6, 27), july, 0, 10, 300_000);
        Assert.True(late.Capped);
        Assert.Equal(40_000, late.Price.AmountVnd);
    }

    [Theory]
    [InlineData(2, 0, 0)]
    [InlineData(3, 0, 0)]
    [InlineData(3, 15, 1)]
    [InlineData(6, 0, 1)]
    [InlineData(6, 10, 2)]
    public void B13_maintenance_occurs_strictly_before_end(int months, int days, int visits)
    {
        var start = new DateTimeOffset(2027, 3, 15, 8, 0, 0, TimeSpan.FromHours(7));
        Assert.Equal(visits, ZoneExpansionTerm.MaintenanceDates(start, start.AddMonths(months).AddDays(days)).Count());
    }
}
