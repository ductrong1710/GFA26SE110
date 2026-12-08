using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Mf03ServiceInvitations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "departure_at",
                table: "service_jobs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "response_deadline_at",
                table: "service_jobs",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM service_jobs WHERE departure_at IS NOT NULL OR response_deadline_at IS NOT NULL)
                        OR EXISTS (SELECT 1 FROM service_job_history WHERE action IN ('INVITED', 'ACCEPTED', 'DECLINED', 'INVITATION_EXPIRED')) THEN
                        RAISE EXCEPTION 'Service invitation history requires the current schema.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropColumn(
                name: "departure_at",
                table: "service_jobs");

            migrationBuilder.DropColumn(
                name: "response_deadline_at",
                table: "service_jobs");
        }
    }
}
