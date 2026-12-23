using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TrimUnusedEntityFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Keep the check and DDL in one transaction. A legacy writer must not
            // be able to populate an audited column between the scan and DROP.
            migrationBuilder.Sql("""
                LOCK TABLE refresh_tokens, roles, sync_batches, installation_device_faults IN ACCESS EXCLUSIVE MODE;
                DO $guard$
                BEGIN
                    IF EXISTS (SELECT FROM refresh_tokens WHERE created_by_ip IS NOT NULL OR revoked_by_ip IS NOT NULL)
                       OR EXISTS (SELECT FROM roles WHERE description IS NOT NULL)
                       OR EXISTS (SELECT FROM sync_batches WHERE error_message IS NOT NULL)
                       OR EXISTS (SELECT FROM installation_device_faults WHERE "ProposedPointKey" IS NOT NULL)
                    THEN
                        RAISE EXCEPTION 'TrimUnusedEntityFields blocked: legacy values require review. No columns removed.';
                    END IF;
                END $guard$;
                """);

            migrationBuilder.DropColumn(
                name: "error_message",
                table: "sync_batches");

            migrationBuilder.DropColumn(
                name: "description",
                table: "roles");

            migrationBuilder.DropColumn(
                name: "created_by_ip",
                table: "refresh_tokens");

            migrationBuilder.DropColumn(
                name: "revoked_by_ip",
                table: "refresh_tokens");

            migrationBuilder.DropColumn(
                name: "ProposedPointKey",
                table: "installation_device_faults");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "error_message",
                table: "sync_batches",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "description",
                table: "roles",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "created_by_ip",
                table: "refresh_tokens",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "revoked_by_ip",
                table: "refresh_tokens",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ProposedPointKey",
                table: "installation_device_faults",
                type: "uuid",
                nullable: true);

            migrationBuilder.UpdateData(
                table: "roles",
                keyColumn: "id",
                keyValue: 1,
                column: "description",
                value: null);

            migrationBuilder.UpdateData(
                table: "roles",
                keyColumn: "id",
                keyValue: 3,
                column: "description",
                value: null);

            migrationBuilder.UpdateData(
                table: "roles",
                keyColumn: "id",
                keyValue: 4,
                column: "description",
                value: null);

            migrationBuilder.UpdateData(
                table: "roles",
                keyColumn: "id",
                keyValue: 6,
                column: "description",
                value: null);
        }
    }
}
