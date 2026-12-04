using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ApprovedSurveyRentalProposals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "requested_installation_at",
                table: "device_proposals",
                type: "timestamp with time zone",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone");

            migrationBuilder.AlterColumn<int>(
                name: "rental_months",
                table: "device_proposals",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<string>(
                name: "approved_rental_zones_json",
                table: "device_proposals",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "source_report_id",
                table: "device_proposals",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "source_report_revision",
                table: "device_proposals",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_device_proposals_source_report_id",
                table: "device_proposals",
                column: "source_report_id",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_device_proposals_online_consultation_reports_source_report_~",
                table: "device_proposals",
                column: "source_report_id",
                principalTable: "online_consultation_reports",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM device_proposals WHERE source_report_id IS NOT NULL) THEN
                        RAISE EXCEPTION 'Cannot downgrade while approved survey rental proposals exist.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_device_proposals_online_consultation_reports_source_report_~",
                table: "device_proposals");

            migrationBuilder.DropIndex(
                name: "IX_device_proposals_source_report_id",
                table: "device_proposals");

            migrationBuilder.DropColumn(
                name: "approved_rental_zones_json",
                table: "device_proposals");

            migrationBuilder.DropColumn(
                name: "source_report_id",
                table: "device_proposals");

            migrationBuilder.DropColumn(
                name: "source_report_revision",
                table: "device_proposals");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "requested_installation_at",
                table: "device_proposals",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "rental_months",
                table: "device_proposals",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
