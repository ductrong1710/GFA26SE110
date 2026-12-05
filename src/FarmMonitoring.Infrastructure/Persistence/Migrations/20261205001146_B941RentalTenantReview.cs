using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B941RentalTenantReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RevocationReason",
                table: "rental_documents",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RevokedAt",
                table: "rental_documents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RevokedById",
                table: "rental_documents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TenantProfileJson",
                table: "electronic_rentals",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RevocationReason",
                table: "rental_documents");

            migrationBuilder.DropColumn(
                name: "RevokedAt",
                table: "rental_documents");

            migrationBuilder.DropColumn(
                name: "RevokedById",
                table: "rental_documents");

            migrationBuilder.DropColumn(
                name: "TenantProfileJson",
                table: "electronic_rentals");
        }
    }
}
