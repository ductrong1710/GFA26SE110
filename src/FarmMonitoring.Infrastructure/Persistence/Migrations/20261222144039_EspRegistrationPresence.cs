using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EspRegistrationPresence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EspChipId",
                table: "gateway_sensor_registrations",
                type: "character varying(6)",
                maxLength: 6,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EspFirmwareVersion",
                table: "gateway_sensor_registrations",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EspLastSeenAt",
                table: "gateway_sensor_registrations",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EspChipId",
                table: "gateway_sensor_registrations");

            migrationBuilder.DropColumn(
                name: "EspFirmwareVersion",
                table: "gateway_sensor_registrations");

            migrationBuilder.DropColumn(
                name: "EspLastSeenAt",
                table: "gateway_sensor_registrations");
        }
    }
}
