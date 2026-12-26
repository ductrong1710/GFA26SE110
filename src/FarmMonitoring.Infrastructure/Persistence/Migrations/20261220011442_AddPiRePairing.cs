using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPiRePairing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "PreviousCredentialActive",
                table: "pi_discoveries",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PreviousCredentialId",
                table: "pi_discoveries",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PreviousCredentialActive",
                table: "gateway_pairings",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PreviousCredentialId",
                table: "gateway_pairings",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_pi_discoveries_PreviousCredentialId",
                table: "pi_discoveries",
                column: "PreviousCredentialId");

            migrationBuilder.CreateIndex(
                name: "IX_gateway_pairings_PreviousCredentialId",
                table: "gateway_pairings",
                column: "PreviousCredentialId");

            migrationBuilder.AddForeignKey(
                name: "FK_gateway_pairings_gateway_credentials_PreviousCredentialId",
                table: "gateway_pairings",
                column: "PreviousCredentialId",
                principalTable: "gateway_credentials",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_pi_discoveries_gateway_credentials_PreviousCredentialId",
                table: "pi_discoveries",
                column: "PreviousCredentialId",
                principalTable: "gateway_credentials",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_gateway_pairings_gateway_credentials_PreviousCredentialId",
                table: "gateway_pairings");

            migrationBuilder.DropForeignKey(
                name: "FK_pi_discoveries_gateway_credentials_PreviousCredentialId",
                table: "pi_discoveries");

            migrationBuilder.DropIndex(
                name: "IX_pi_discoveries_PreviousCredentialId",
                table: "pi_discoveries");

            migrationBuilder.DropIndex(
                name: "IX_gateway_pairings_PreviousCredentialId",
                table: "gateway_pairings");

            migrationBuilder.DropColumn(
                name: "PreviousCredentialActive",
                table: "pi_discoveries");

            migrationBuilder.DropColumn(
                name: "PreviousCredentialId",
                table: "pi_discoveries");

            migrationBuilder.DropColumn(
                name: "PreviousCredentialActive",
                table: "gateway_pairings");

            migrationBuilder.DropColumn(
                name: "PreviousCredentialId",
                table: "gateway_pairings");
        }
    }
}
