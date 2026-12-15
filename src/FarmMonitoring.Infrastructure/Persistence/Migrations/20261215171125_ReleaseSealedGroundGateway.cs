using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReleaseSealedGroundGateway : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_installation_ground_test_sessions_GatewayId",
                table: "installation_ground_test_sessions");

            migrationBuilder.CreateIndex(
                name: "IX_installation_ground_test_sessions_GatewayId",
                table: "installation_ground_test_sessions",
                column: "GatewayId",
                unique: true,
                filter: " \"SealedAt\" IS NULL AND \"State\" IN ('PREPARED','RUNNING','SYNCING') ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_installation_ground_test_sessions_GatewayId",
                table: "installation_ground_test_sessions");

            migrationBuilder.CreateIndex(
                name: "IX_installation_ground_test_sessions_GatewayId",
                table: "installation_ground_test_sessions",
                column: "GatewayId",
                unique: true,
                filter: " \"State\" IN ('PREPARED','RUNNING','SYNCING') ");
        }
    }
}
