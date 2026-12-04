using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B224HistoricalSensorOwnershipSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "historical_channel_code",
                table: "sensor_readings",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "historical_contract_id",
                table: "sensor_readings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "historical_entitlement_ends_at",
                table: "sensor_readings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "historical_entitlement_source",
                table: "sensor_readings",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "historical_entitlement_starts_at",
                table: "sensor_readings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "historical_farm_id",
                table: "sensor_readings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "historical_owner_id",
                table: "sensor_readings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "historical_sensor_node_id",
                table: "sensor_readings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "historical_sensor_serial",
                table: "sensor_readings",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "historical_serial_id",
                table: "sensor_readings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "historical_setup_id",
                table: "sensor_readings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "historical_zone_id",
                table: "sensor_readings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "entitlement_snapshot_json",
                table: "offline_collection_grants",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<int>(
                name: "historical_farm_id",
                table: "alerts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "historical_owner_id",
                table: "alerts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "historical_zone_id",
                table: "alerts",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_sensor_readings_historical_owner_id_historical_farm_id_hist~",
                table: "sensor_readings",
                columns: new[] { "historical_owner_id", "historical_farm_id", "historical_zone_id", "measured_at" });

            migrationBuilder.CreateIndex(
                name: "IX_alerts_historical_owner_id_historical_farm_id_historical_zo~",
                table: "alerts",
                columns: new[] { "historical_owner_id", "historical_farm_id", "historical_zone_id", "opened_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_sensor_readings_historical_owner_id_historical_farm_id_hist~",
                table: "sensor_readings");

            migrationBuilder.DropIndex(
                name: "IX_alerts_historical_owner_id_historical_farm_id_historical_zo~",
                table: "alerts");

            migrationBuilder.DropColumn(
                name: "historical_channel_code",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "historical_contract_id",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "historical_entitlement_ends_at",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "historical_entitlement_source",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "historical_entitlement_starts_at",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "historical_farm_id",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "historical_owner_id",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "historical_sensor_node_id",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "historical_sensor_serial",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "historical_serial_id",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "historical_setup_id",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "historical_zone_id",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "entitlement_snapshot_json",
                table: "offline_collection_grants");

            migrationBuilder.DropColumn(
                name: "historical_farm_id",
                table: "alerts");

            migrationBuilder.DropColumn(
                name: "historical_owner_id",
                table: "alerts");

            migrationBuilder.DropColumn(
                name: "historical_zone_id",
                table: "alerts");
        }
    }
}
