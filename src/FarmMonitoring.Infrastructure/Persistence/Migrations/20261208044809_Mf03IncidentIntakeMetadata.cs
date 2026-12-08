using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Mf03IncidentIntakeMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "client_request_id",
                table: "device_incidents",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "detected_at",
                table: "device_incidents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "payload_hash",
                table: "device_incidents",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "reported_impact",
                table: "device_incidents",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "reported_zone_id",
                table: "device_incidents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "symptom_code",
                table: "device_incidents",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_device_incidents_reported_zone_id",
                table: "device_incidents",
                column: "reported_zone_id");

            migrationBuilder.CreateIndex(
                name: "IX_device_incidents_reporter_id_client_request_id",
                table: "device_incidents",
                columns: new[] { "reporter_id", "client_request_id" },
                unique: true,
                filter: "client_request_id IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_device_incidents_zones_reported_zone_id",
                table: "device_incidents",
                column: "reported_zone_id",
                principalTable: "zones",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                LOCK TABLE device_incidents IN ACCESS EXCLUSIVE MODE;
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM device_incidents
                        WHERE reported_zone_id IS NOT NULL OR detected_at IS NOT NULL OR symptom_code IS NOT NULL
                            OR reported_impact IS NOT NULL OR client_request_id IS NOT NULL OR payload_hash IS NOT NULL) THEN
                        RAISE EXCEPTION 'Cannot downgrade while incident intake metadata or request keys are in use.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_device_incidents_zones_reported_zone_id",
                table: "device_incidents");

            migrationBuilder.DropIndex(
                name: "IX_device_incidents_reported_zone_id",
                table: "device_incidents");

            migrationBuilder.DropIndex(
                name: "IX_device_incidents_reporter_id_client_request_id",
                table: "device_incidents");

            migrationBuilder.DropColumn(
                name: "client_request_id",
                table: "device_incidents");

            migrationBuilder.DropColumn(
                name: "detected_at",
                table: "device_incidents");

            migrationBuilder.DropColumn(
                name: "payload_hash",
                table: "device_incidents");

            migrationBuilder.DropColumn(
                name: "reported_impact",
                table: "device_incidents");

            migrationBuilder.DropColumn(
                name: "reported_zone_id",
                table: "device_incidents");

            migrationBuilder.DropColumn(
                name: "symptom_code",
                table: "device_incidents");
        }
    }
}
