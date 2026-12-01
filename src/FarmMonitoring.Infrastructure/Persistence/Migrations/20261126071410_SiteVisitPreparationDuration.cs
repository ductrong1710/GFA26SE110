using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SiteVisitPreparationDuration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "PreparationDurationSeconds",
                table: "site_visit_proposals",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreparationReason",
                table: "site_visit_proposals",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PreparationDurationSeconds",
                table: "site_visit_proposals");

            migrationBuilder.DropColumn(
                name: "PreparationReason",
                table: "site_visit_proposals");
        }
    }
}
