using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B942RentalPaymentLifecycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "NonPaymentForfeiture",
                table: "rental_terms_versions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LatePaymentNoticeAt",
                table: "payos_transactions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RentalExpiryNotifiedAt",
                table: "payos_transactions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CancellationJson",
                table: "electronic_rentals",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NonPaymentForfeiture",
                table: "rental_terms_versions");

            migrationBuilder.DropColumn(
                name: "LatePaymentNoticeAt",
                table: "payos_transactions");

            migrationBuilder.DropColumn(
                name: "RentalExpiryNotifiedAt",
                table: "payos_transactions");

            migrationBuilder.DropColumn(
                name: "CancellationJson",
                table: "electronic_rentals");
        }
    }
}
