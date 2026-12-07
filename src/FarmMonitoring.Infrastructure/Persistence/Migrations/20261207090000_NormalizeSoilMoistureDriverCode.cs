using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FarmMonitoring.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261207090000_NormalizeSoilMoistureDriverCode")]
public sealed class NormalizeSoilMoistureDriverCode : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            UPDATE inventory_device_types
            SET "DriverCode" = 'SOIL_MOISTURE'
            WHERE "DriverCode" = 'SOIL_MOISTURE_ANALOG';
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            UPDATE inventory_device_types
            SET "DriverCode" = 'SOIL_MOISTURE_ANALOG'
            WHERE "DriverCode" = 'SOIL_MOISTURE';
            """);
}
