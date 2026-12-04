using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FarmMonitoring.Infrastructure.Persistence.Migrations;

// Run before NormalizeGatewayTypes so original hardware is still available.
[DbContext(typeof(AppDbContext))]
[Migration("20261128121000_PreserveGatewayHardwareTypes")]
public sealed class PreserveGatewayHardwareTypes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("hardware_type", "gateways", type: "character varying(50)", maxLength: 50, nullable: true);
        migrationBuilder.Sql("""
            WITH hardware_labels AS (
                SELECT id, regexp_replace(upper(btrim(gateway_type)), '[[:space:]-]+', '_', 'g') AS label
                FROM gateways
            )
            UPDATE gateways AS g
            SET hardware_type = h.label
            FROM hardware_labels AS h
            WHERE h.id = g.id
              AND h.label IN ('RASPBERRY_PI', 'ESP32', 'ESP8266', 'MOBILE_COMPUTER');
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn("hardware_type", "gateways");
}
