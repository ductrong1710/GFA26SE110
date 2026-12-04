using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B913FieldPlacementConfirmation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(
                name: "Longitude",
                table: "installation_device_setups",
                type: "numeric(10,7)",
                precision: 10,
                scale: 7,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,7)",
                oldPrecision: 10,
                oldScale: 7);

            migrationBuilder.AlterColumn<decimal>(
                name: "Latitude",
                table: "installation_device_setups",
                type: "numeric(10,7)",
                precision: 10,
                scale: 7,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,7)",
                oldPrecision: 10,
                oldScale: 7);

            migrationBuilder.AddColumn<int>(
                name: "ConfirmedByUserId",
                table: "installation_device_setups",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ProposedPointKey",
                table: "installation_device_faults",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_installation_device_setups_ConfirmedByUserId",
                table: "installation_device_setups",
                column: "ConfirmedByUserId");

            migrationBuilder.AddCheckConstraint(
                name: "ck_installation_setup_coordinates",
                table: "installation_device_setups",
                sql: "num_nonnulls(\"Latitude\", \"Longitude\") = 2 OR (\"EquipmentScope\" = 'FARM' AND \"GatewayId\" IS NOT NULL AND num_nonnulls(\"Latitude\", \"Longitude\", \"RawGpsLatitude\", \"RawGpsLongitude\") = 0)");

            migrationBuilder.AddForeignKey(
                name: "FK_installation_device_setups_users_ConfirmedByUserId",
                table: "installation_device_setups",
                column: "ConfirmedByUserId",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_installation_device_setups_users_ConfirmedByUserId",
                table: "installation_device_setups");

            migrationBuilder.DropIndex(
                name: "IX_installation_device_setups_ConfirmedByUserId",
                table: "installation_device_setups");

            migrationBuilder.DropCheckConstraint(
                name: "ck_installation_setup_coordinates",
                table: "installation_device_setups");

            migrationBuilder.DropColumn(
                name: "ConfirmedByUserId",
                table: "installation_device_setups");

            migrationBuilder.DropColumn(
                name: "ProposedPointKey",
                table: "installation_device_faults");

            migrationBuilder.AlterColumn<decimal>(
                name: "Longitude",
                table: "installation_device_setups",
                type: "numeric(10,7)",
                precision: 10,
                scale: 7,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,7)",
                oldPrecision: 10,
                oldScale: 7,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "Latitude",
                table: "installation_device_setups",
                type: "numeric(10,7)",
                precision: 10,
                scale: 7,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,7)",
                oldPrecision: 10,
                oldScale: 7,
                oldNullable: true);
        }
    }
}
