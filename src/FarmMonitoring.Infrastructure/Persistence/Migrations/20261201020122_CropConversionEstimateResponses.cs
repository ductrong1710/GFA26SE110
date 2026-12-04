using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CropConversionEstimateResponses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DeclineCategory",
                table: "crop_conversion_estimates",
                type: "character varying(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeclinedById",
                table: "crop_conversion_estimates",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PreferredEngineerId",
                table: "crop_conversion_estimates",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResponseAction",
                table: "crop_conversion_estimates",
                type: "character varying(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ResponseAt",
                table: "crop_conversion_estimates",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ResponseById",
                table: "crop_conversion_estimates",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResponseNote",
                table: "crop_conversion_estimates",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_estimates_DeclinedById",
                table: "crop_conversion_estimates",
                column: "DeclinedById");

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_estimates_PreferredEngineerId",
                table: "crop_conversion_estimates",
                column: "PreferredEngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_estimates_ResponseById",
                table: "crop_conversion_estimates",
                column: "ResponseById");

            migrationBuilder.AddForeignKey(
                name: "FK_crop_conversion_estimates_users_DeclinedById",
                table: "crop_conversion_estimates",
                column: "DeclinedById",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_crop_conversion_estimates_users_PreferredEngineerId",
                table: "crop_conversion_estimates",
                column: "PreferredEngineerId",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_crop_conversion_estimates_users_ResponseById",
                table: "crop_conversion_estimates",
                column: "ResponseById",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_crop_conversion_estimates_users_DeclinedById",
                table: "crop_conversion_estimates");

            migrationBuilder.DropForeignKey(
                name: "FK_crop_conversion_estimates_users_PreferredEngineerId",
                table: "crop_conversion_estimates");

            migrationBuilder.DropForeignKey(
                name: "FK_crop_conversion_estimates_users_ResponseById",
                table: "crop_conversion_estimates");

            migrationBuilder.DropIndex(
                name: "IX_crop_conversion_estimates_DeclinedById",
                table: "crop_conversion_estimates");

            migrationBuilder.DropIndex(
                name: "IX_crop_conversion_estimates_PreferredEngineerId",
                table: "crop_conversion_estimates");

            migrationBuilder.DropIndex(
                name: "IX_crop_conversion_estimates_ResponseById",
                table: "crop_conversion_estimates");

            migrationBuilder.DropColumn(
                name: "DeclineCategory",
                table: "crop_conversion_estimates");

            migrationBuilder.DropColumn(
                name: "DeclinedById",
                table: "crop_conversion_estimates");

            migrationBuilder.DropColumn(
                name: "PreferredEngineerId",
                table: "crop_conversion_estimates");

            migrationBuilder.DropColumn(
                name: "ResponseAction",
                table: "crop_conversion_estimates");

            migrationBuilder.DropColumn(
                name: "ResponseAt",
                table: "crop_conversion_estimates");

            migrationBuilder.DropColumn(
                name: "ResponseById",
                table: "crop_conversion_estimates");

            migrationBuilder.DropColumn(
                name: "ResponseNote",
                table: "crop_conversion_estimates");
        }
    }
}
