using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InventoryFirmwareDriver : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FirmwareDriverId",
                table: "inventory_device_types",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_inventory_device_types_FirmwareDriverId",
                table: "inventory_device_types",
                column: "FirmwareDriverId");

            migrationBuilder.AddForeignKey(
                name: "FK_inventory_device_types_sensor_driver_definitions_FirmwareDr~",
                table: "inventory_device_types",
                column: "FirmwareDriverId",
                principalTable: "sensor_driver_definitions",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_inventory_device_types_sensor_driver_definitions_FirmwareDr~",
                table: "inventory_device_types");

            migrationBuilder.DropIndex(
                name: "IX_inventory_device_types_FirmwareDriverId",
                table: "inventory_device_types");

            migrationBuilder.DropColumn(
                name: "FirmwareDriverId",
                table: "inventory_device_types");
        }
    }
}
