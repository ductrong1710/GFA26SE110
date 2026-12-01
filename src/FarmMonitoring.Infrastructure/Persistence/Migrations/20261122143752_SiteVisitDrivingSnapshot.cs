using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SiteVisitDrivingSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ConfirmedLeadDays",
                table: "site_visit_proposals",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DrivingDurationSeconds",
                table: "site_visit_proposals",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LeadTimePolicyVersion",
                table: "site_visit_proposals",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LeadTimeReason",
                table: "site_visit_proposals",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "PaymentDeadlineDate",
                table: "site_visit_proposals",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "RouteDistanceMeters",
                table: "site_visit_proposals",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SuggestedLeadDays",
                table: "site_visit_proposals",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Latitude",
                table: "site_visit_offices",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Longitude",
                table: "site_visit_offices",
                type: "numeric",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ConfirmedLeadDays",
                table: "site_visit_proposals");

            migrationBuilder.DropColumn(
                name: "DrivingDurationSeconds",
                table: "site_visit_proposals");

            migrationBuilder.DropColumn(
                name: "LeadTimePolicyVersion",
                table: "site_visit_proposals");

            migrationBuilder.DropColumn(
                name: "LeadTimeReason",
                table: "site_visit_proposals");

            migrationBuilder.DropColumn(
                name: "PaymentDeadlineDate",
                table: "site_visit_proposals");

            migrationBuilder.DropColumn(
                name: "RouteDistanceMeters",
                table: "site_visit_proposals");

            migrationBuilder.DropColumn(
                name: "SuggestedLeadDays",
                table: "site_visit_proposals");

            migrationBuilder.DropColumn(
                name: "Latitude",
                table: "site_visit_offices");

            migrationBuilder.DropColumn(
                name: "Longitude",
                table: "site_visit_offices");
        }
    }
}
