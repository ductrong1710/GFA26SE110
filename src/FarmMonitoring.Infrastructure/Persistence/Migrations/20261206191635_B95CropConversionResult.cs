using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B95CropConversionResult : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CompletedAt",
                table: "crop_conversions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CompletedById",
                table: "crop_conversions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ExecutionDeadlineAt",
                table: "crop_conversions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExecutionIssue",
                table: "crop_conversions",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResultHash",
                table: "crop_conversions",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ResultPublishedAt",
                table: "crop_conversions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ResultPublishedById",
                table: "crop_conversions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResultSnapshotJson",
                table: "crop_conversions",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversions_CompletedById",
                table: "crop_conversions",
                column: "CompletedById");

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversions_ExecutionDeadlineAt",
                table: "crop_conversions",
                column: "ExecutionDeadlineAt",
                filter: " \"Status\" IN ('ReadyForFieldWork', 'ReadyWithoutFieldWork', 'AwaitingOwnerResult') ");

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversions_ResultPublishedById",
                table: "crop_conversions",
                column: "ResultPublishedById");

            migrationBuilder.AddForeignKey(
                name: "FK_crop_conversions_users_CompletedById",
                table: "crop_conversions",
                column: "CompletedById",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_crop_conversions_users_ResultPublishedById",
                table: "crop_conversions",
                column: "ResultPublishedById",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM crop_conversions
                               WHERE "ResultPublishedAt" IS NOT NULL OR "CompletedAt" IS NOT NULL OR "ExecutionIssue" IS NOT NULL) THEN
                        RAISE EXCEPTION 'Keep crop conversion results and exception history before rolling back this migration.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_crop_conversions_users_CompletedById",
                table: "crop_conversions");

            migrationBuilder.DropForeignKey(
                name: "FK_crop_conversions_users_ResultPublishedById",
                table: "crop_conversions");

            migrationBuilder.DropIndex(
                name: "IX_crop_conversions_CompletedById",
                table: "crop_conversions");

            migrationBuilder.DropIndex(
                name: "IX_crop_conversions_ExecutionDeadlineAt",
                table: "crop_conversions");

            migrationBuilder.DropIndex(
                name: "IX_crop_conversions_ResultPublishedById",
                table: "crop_conversions");

            migrationBuilder.DropColumn(
                name: "CompletedAt",
                table: "crop_conversions");

            migrationBuilder.DropColumn(
                name: "CompletedById",
                table: "crop_conversions");

            migrationBuilder.DropColumn(
                name: "ExecutionDeadlineAt",
                table: "crop_conversions");

            migrationBuilder.DropColumn(
                name: "ExecutionIssue",
                table: "crop_conversions");

            migrationBuilder.DropColumn(
                name: "ResultHash",
                table: "crop_conversions");

            migrationBuilder.DropColumn(
                name: "ResultPublishedAt",
                table: "crop_conversions");

            migrationBuilder.DropColumn(
                name: "ResultPublishedById",
                table: "crop_conversions");

            migrationBuilder.DropColumn(
                name: "ResultSnapshotJson",
                table: "crop_conversions");
        }
    }
}
