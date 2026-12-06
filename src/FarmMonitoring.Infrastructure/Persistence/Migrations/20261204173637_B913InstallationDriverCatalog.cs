using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B913InstallationDriverCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "HardwareInvalidatedAt",
                table: "installation_gateway_configurations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DriverCode",
                table: "inventory_device_types",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SensorBoardCode",
                table: "inventory_device_types",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.Sql("""
                INSERT INTO sensor_types (code, name, unit)
                VALUES ('air_temperature', 'Air temperature', '°C'),
                       ('air_humidity', 'Air humidity', '%'),
                       ('soil_moisture', 'Soil moisture', '%')
                ON CONFLICT (code) DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HardwareInvalidatedAt",
                table: "installation_gateway_configurations");

            migrationBuilder.DropColumn(
                name: "DriverCode",
                table: "inventory_device_types");

            migrationBuilder.DropColumn(
                name: "SensorBoardCode",
                table: "inventory_device_types");
        }
    }
}
