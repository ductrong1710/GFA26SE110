using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Mf01ReturnVisitScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SupplementSourceReportId",
                table: "installation_trips",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FieldUnavailableAt",
                table: "installation_stock_serials",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReportedByUserId",
                table: "installation_device_faults",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_installation_trips_SupplementSourceReportId",
                table: "installation_trips",
                column: "SupplementSourceReportId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_installation_device_faults_ReportedByUserId",
                table: "installation_device_faults",
                column: "ReportedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_installation_device_faults_users_ReportedByUserId",
                table: "installation_device_faults",
                column: "ReportedByUserId",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_installation_trips_installation_reports_SupplementSourceRep~",
                table: "installation_trips",
                column: "SupplementSourceReportId",
                principalTable: "installation_reports",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM installation_trips WHERE "SupplementSourceReportId" IS NOT NULL) OR
                       EXISTS (SELECT 1 FROM installation_stock_serials WHERE "FieldUnavailableAt" IS NOT NULL) OR
                       EXISTS (SELECT 1 FROM installation_device_faults WHERE "ReportedByUserId" IS NOT NULL) THEN
                        RAISE EXCEPTION 'MF01 return visit and field evidence cannot be represented by the previous schema';
                    END IF;
                END
                $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_installation_device_faults_users_ReportedByUserId",
                table: "installation_device_faults");

            migrationBuilder.DropForeignKey(
                name: "FK_installation_trips_installation_reports_SupplementSourceRep~",
                table: "installation_trips");

            migrationBuilder.DropIndex(
                name: "IX_installation_trips_SupplementSourceReportId",
                table: "installation_trips");

            migrationBuilder.DropIndex(
                name: "IX_installation_device_faults_ReportedByUserId",
                table: "installation_device_faults");

            migrationBuilder.DropColumn(
                name: "SupplementSourceReportId",
                table: "installation_trips");

            migrationBuilder.DropColumn(
                name: "FieldUnavailableAt",
                table: "installation_stock_serials");

            migrationBuilder.DropColumn(
                name: "ReportedByUserId",
                table: "installation_device_faults");
        }
    }
}
