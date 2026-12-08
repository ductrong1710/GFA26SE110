using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Mf03ElectronicAcceptance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "dispute_note",
                table: "service_reports",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "disputed_at",
                table: "service_reports",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "disputed_by_user_id",
                table: "service_reports",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "owner_approved",
                table: "service_plans",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "owner_decision_at",
                table: "service_plans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "owner_decision_by_id",
                table: "service_plans",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "owner_decision_note",
                table: "service_plans",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "electronic_acceptance",
                table: "service_jobs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_service_reports_disputed_by_user_id",
                table: "service_reports",
                column: "disputed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_service_plans_owner_decision_by_id",
                table: "service_plans",
                column: "owner_decision_by_id");

            migrationBuilder.AddForeignKey(
                name: "FK_service_plans_users_owner_decision_by_id",
                table: "service_plans",
                column: "owner_decision_by_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_service_reports_users_disputed_by_user_id",
                table: "service_reports",
                column: "disputed_by_user_id",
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
                    IF EXISTS (SELECT FROM service_jobs WHERE electronic_acceptance) THEN
                        RAISE EXCEPTION 'Electronic service acceptance records require the current schema.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_service_plans_users_owner_decision_by_id",
                table: "service_plans");

            migrationBuilder.DropForeignKey(
                name: "FK_service_reports_users_disputed_by_user_id",
                table: "service_reports");

            migrationBuilder.DropIndex(
                name: "IX_service_reports_disputed_by_user_id",
                table: "service_reports");

            migrationBuilder.DropIndex(
                name: "IX_service_plans_owner_decision_by_id",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "dispute_note",
                table: "service_reports");

            migrationBuilder.DropColumn(
                name: "disputed_at",
                table: "service_reports");

            migrationBuilder.DropColumn(
                name: "disputed_by_user_id",
                table: "service_reports");

            migrationBuilder.DropColumn(
                name: "owner_approved",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "owner_decision_at",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "owner_decision_by_id",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "owner_decision_note",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "electronic_acceptance",
                table: "service_jobs");
        }
    }
}
