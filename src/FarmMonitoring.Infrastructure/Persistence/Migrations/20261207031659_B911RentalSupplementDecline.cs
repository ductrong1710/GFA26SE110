using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B911RentalSupplementDecline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DeclineReason",
                table: "rental_supplement_quotes",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeclinedAt",
                table: "rental_supplement_quotes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeclinedById",
                table: "rental_supplement_quotes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "WebhookReceivedAt",
                table: "payos_transactions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_rental_supplement_quotes_DeclinedById",
                table: "rental_supplement_quotes",
                column: "DeclinedById");

            migrationBuilder.AddForeignKey(
                name: "FK_rental_supplement_quotes_users_DeclinedById",
                table: "rental_supplement_quotes",
                column: "DeclinedById",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_rental_supplement_quotes_users_DeclinedById",
                table: "rental_supplement_quotes");

            migrationBuilder.DropIndex(
                name: "IX_rental_supplement_quotes_DeclinedById",
                table: "rental_supplement_quotes");

            migrationBuilder.DropColumn(
                name: "DeclineReason",
                table: "rental_supplement_quotes");

            migrationBuilder.DropColumn(
                name: "DeclinedAt",
                table: "rental_supplement_quotes");

            migrationBuilder.DropColumn(
                name: "DeclinedById",
                table: "rental_supplement_quotes");

            migrationBuilder.DropColumn(
                name: "WebhookReceivedAt",
                table: "payos_transactions");
        }
    }
}
