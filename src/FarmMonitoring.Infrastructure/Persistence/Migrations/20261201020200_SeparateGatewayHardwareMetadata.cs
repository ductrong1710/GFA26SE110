using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FarmMonitoring.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261201020200_SeparateGatewayHardwareMetadata")]
public sealed class SeparateGatewayHardwareMetadata : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("hardware_model", "gateways", type: "character varying(150)", maxLength: 150, nullable: true);
        migrationBuilder.AddColumn<string>("legacy_gateway_type", "gateways", type: "character varying(50)", maxLength: 50, nullable: true);
        migrationBuilder.Sql("""
            UPDATE gateways
            SET legacy_gateway_type = gateway_type, gateway_type = 'UNCLASSIFIED'
            WHERE gateway_type NOT IN ('UAV_GATEWAY', 'SENSOR_GATEWAY');
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE gateways SET gateway_type = legacy_gateway_type
            WHERE gateway_type = 'UNCLASSIFIED' AND legacy_gateway_type IS NOT NULL;
            """);
        migrationBuilder.DropColumn("legacy_gateway_type", "gateways");
        migrationBuilder.DropColumn("hardware_model", "gateways");
    }
}
