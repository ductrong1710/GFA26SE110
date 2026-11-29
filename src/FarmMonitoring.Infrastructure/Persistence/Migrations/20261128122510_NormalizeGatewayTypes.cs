using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NormalizeGatewayTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                WITH evidence AS (
                    SELECT g.id, g.gateway_type,
                           regexp_replace(upper(btrim(g.gateway_type)), '[[:space:]-]+', '_', 'g') AS label,
                           (g.uav_id IS NOT NULL
                            OR EXISTS (SELECT 1 FROM missions m WHERE m.gateway_id = g.id)
                            OR EXISTS (SELECT 1 FROM flight_tests f WHERE f.gateway_id = g.id)
                            OR EXISTS (SELECT 1 FROM uav_service_requests s WHERE s.gateway_id = g.id)) AS used_for_flight
                    FROM gateways g
                ), mapped AS (
                    SELECT id, CASE
                        WHEN label = 'UAV_GATEWAY' THEN 'UAV_GATEWAY'
                        WHEN label = 'SENSOR_GATEWAY' AND NOT used_for_flight THEN 'SENSOR_GATEWAY'
                        WHEN gateway_type = 'SENSOR_GATEWAY' AND used_for_flight THEN 'REVIEW: SENSOR_GATEWAY'
                        WHEN label IN ('ESP32', 'RASPBERRY_PI', 'MOBILE_COMPUTER') AND used_for_flight THEN 'UAV_GATEWAY'
                        ELSE gateway_type
                    END AS new_type
                    FROM evidence
                )
                UPDATE gateways AS g SET gateway_type = mapped.new_type
                FROM mapped WHERE mapped.id = g.id AND g.gateway_type <> mapped.new_type;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_gateways_gateway_type_id",
                table: "gateways",
                columns: new[] { "gateway_type", "id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_gateways_sensor_no_uav",
                table: "gateways",
                sql: "gateway_type <> 'SENSOR_GATEWAY' OR uav_id IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_gateways_gateway_type_id",
                table: "gateways");

            migrationBuilder.DropCheckConstraint(
                name: "ck_gateways_sensor_no_uav",
                table: "gateways");
        }
    }
}
