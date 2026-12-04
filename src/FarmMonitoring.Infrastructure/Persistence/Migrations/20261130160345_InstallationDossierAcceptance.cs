using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InstallationDossierAcceptance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "survey_zone_links_json",
                table: "installation_requests",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "acceptance_deadline_at",
                table: "installation_jobs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "trip_start_at", table: "installation_jobs", type: "timestamp with time zone", nullable: true);
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "trip_end_at", table: "installation_jobs", type: "timestamp with time zone", nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "trip_plan_json", table: "installation_jobs", type: "jsonb", nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "survey_zone_links_json",
                table: "installation_requests");

            migrationBuilder.DropColumn(
                name: "acceptance_deadline_at",
                table: "installation_jobs");
            migrationBuilder.DropColumn(name: "trip_start_at", table: "installation_jobs");
            migrationBuilder.DropColumn(name: "trip_end_at", table: "installation_jobs");
            migrationBuilder.DropColumn(name: "trip_plan_json", table: "installation_jobs");
        }
    }
}
