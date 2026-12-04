using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B913InstallationRawGps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PositionAdjustmentReason",
                table: "installation_device_setups",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "RawGpsLatitude",
                table: "installation_device_setups",
                type: "numeric(10,7)",
                precision: 10,
                scale: 7,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "RawGpsLongitude",
                table: "installation_device_setups",
                type: "numeric(10,7)",
                precision: 10,
                scale: 7,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PositionAdjustmentReason",
                table: "installation_device_setups");

            migrationBuilder.DropColumn(
                name: "RawGpsLatitude",
                table: "installation_device_setups");

            migrationBuilder.DropColumn(
                name: "RawGpsLongitude",
                table: "installation_device_setups");
        }
    }
}
