using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ServiceReplacementClusterBindings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_installation_gateway_configurations_ServicePlanId",
                table: "installation_gateway_configurations");

            migrationBuilder.CreateIndex(
                name: "IX_installation_gateway_configurations_ServicePlanId_SensorGat~",
                table: "installation_gateway_configurations",
                columns: new[] { "ServicePlanId", "SensorGatewaySetupId", "Version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_installation_gateway_configurations_ServicePlanId_SensorGat~",
                table: "installation_gateway_configurations");

            migrationBuilder.CreateIndex(
                name: "IX_installation_gateway_configurations_ServicePlanId",
                table: "installation_gateway_configurations",
                column: "ServicePlanId",
                unique: true);
        }
    }
}
