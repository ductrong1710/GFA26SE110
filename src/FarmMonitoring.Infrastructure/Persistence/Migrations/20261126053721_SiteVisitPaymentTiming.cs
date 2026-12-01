using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SiteVisitPaymentTiming : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PaymentBufferMinutes",
                table: "site_visit_proposals",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PaymentDeadlineAt",
                table: "site_visit_proposals",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PaymentLinkValidityMinutes",
                table: "site_visit_proposals",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentScheduleType",
                table: "site_visit_proposals",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "WorkStartAt",
                table: "site_visit_proposals",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PaymentBufferMinutes",
                table: "site_visit_proposals");

            migrationBuilder.DropColumn(
                name: "PaymentDeadlineAt",
                table: "site_visit_proposals");

            migrationBuilder.DropColumn(
                name: "PaymentLinkValidityMinutes",
                table: "site_visit_proposals");

            migrationBuilder.DropColumn(
                name: "PaymentScheduleType",
                table: "site_visit_proposals");

            migrationBuilder.DropColumn(
                name: "WorkStartAt",
                table: "site_visit_proposals");
        }
    }
}
