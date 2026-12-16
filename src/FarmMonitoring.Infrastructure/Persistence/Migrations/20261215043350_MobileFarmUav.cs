using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MobileFarmUav : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_installation_setup_coordinates",
                table: "installation_device_setups");

            migrationBuilder.AddCheckConstraint(
                name: "ck_installation_setup_coordinates",
                table: "installation_device_setups",
                sql: "num_nonnulls(\"Latitude\", \"Longitude\") = 2 OR (\"EquipmentScope\" = 'FARM' AND num_nonnulls(\"GatewayId\", \"UavId\") = 1 AND num_nonnulls(\"Latitude\", \"Longitude\", \"RawGpsLatitude\", \"RawGpsLongitude\") = 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_installation_setup_coordinates",
                table: "installation_device_setups");

            migrationBuilder.AddCheckConstraint(
                name: "ck_installation_setup_coordinates",
                table: "installation_device_setups",
                sql: "num_nonnulls(\"Latitude\", \"Longitude\") = 2 OR (\"EquipmentScope\" = 'FARM' AND \"GatewayId\" IS NOT NULL AND num_nonnulls(\"Latitude\", \"Longitude\", \"RawGpsLatitude\", \"RawGpsLongitude\") = 0)");
        }
    }
}
