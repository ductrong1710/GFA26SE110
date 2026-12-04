using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B2_2_2GatewaySensorRegistrationIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_gateway_sensor_registrations_UavGatewayId_SensorGatewayId",
                table: "gateway_sensor_registrations");

            migrationBuilder.CreateIndex(
                name: "IX_gateway_sensor_registrations_SensorGatewayId",
                table: "gateway_sensor_registrations",
                column: "SensorGatewayId",
                unique: true,
                filter: "\"RevokedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_gateway_sensor_registrations_SensorNodeId",
                table: "gateway_sensor_registrations",
                column: "SensorNodeId",
                unique: true,
                filter: "\"RevokedAt\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_gateway_sensor_registrations_SensorGatewayId",
                table: "gateway_sensor_registrations");

            migrationBuilder.DropIndex(
                name: "IX_gateway_sensor_registrations_SensorNodeId",
                table: "gateway_sensor_registrations");

            migrationBuilder.CreateIndex(
                name: "IX_gateway_sensor_registrations_UavGatewayId_SensorGatewayId",
                table: "gateway_sensor_registrations",
                columns: new[] { "UavGatewayId", "SensorGatewayId" },
                unique: true,
                filter: "\"RevokedAt\" IS NULL");
        }
    }
}
