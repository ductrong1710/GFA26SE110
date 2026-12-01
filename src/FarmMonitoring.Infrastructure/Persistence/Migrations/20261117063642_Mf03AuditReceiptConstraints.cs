using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Mf03AuditReceiptConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_maintenance_schedule_history_schedule_id",
                table: "maintenance_schedule_history");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "departure_at",
                table: "service_job_history",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "return_at",
                table: "service_job_history",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "previous_snapshot_json",
                table: "maintenance_schedule_history",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "original_job_revision",
                table: "job_reschedule_requests",
                type: "integer",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_mf03_receipt_hash",
                table: "mf03_command_receipts",
                sql: "payload_hash ~ '^[0-9A-Fa-f]{64}$'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_mf03_receipt_key",
                table: "mf03_command_receipts",
                sql: "length(request_key) BETWEEN 8 AND 100 AND request_key !~ '[[:cntrl:]]' AND length(btrim(operation)) > 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_mf03_receipt_success",
                table: "mf03_command_receipts",
                sql: "status_code BETWEEN 200 AND 299");

            migrationBuilder.CreateIndex(
                name: "IX_maintenance_schedule_history_schedule_id_id",
                table: "maintenance_schedule_history",
                columns: new[] { "schedule_id", "id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_reschedule_new_schedule",
                table: "job_reschedule_requests",
                sql: "(status <> 'APPROVED' AND scheduled_at IS NULL AND scheduled_end_at IS NULL AND departure_at IS NULL AND return_at IS NULL) OR (status = 'APPROVED' AND scheduled_at IS NOT NULL AND scheduled_end_at IS NOT NULL AND scheduled_at >= earliest_at AND scheduled_at < scheduled_end_at AND (departure_at IS NULL OR departure_at <= scheduled_at) AND (return_at IS NULL OR return_at >= scheduled_end_at))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reschedule_old_schedule",
                table: "job_reschedule_requests",
                sql: "old_scheduled_at < old_scheduled_end_at AND (old_departure_at IS NULL OR old_departure_at <= old_scheduled_at) AND (old_return_at IS NULL OR old_return_at >= old_scheduled_end_at)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reschedule_reason",
                table: "job_reschedule_requests",
                sql: "length(btrim(reason)) > 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reschedule_review",
                table: "job_reschedule_requests",
                sql: "status IN ('PENDING','APPROVED','REJECTED') AND ((status = 'PENDING' AND reviewed_by_id IS NULL AND reviewed_at IS NULL) OR (status <> 'PENDING' AND reviewed_by_id IS NOT NULL AND reviewed_at IS NOT NULL AND reviewed_at >= created_at AND review_note IS NOT NULL AND length(btrim(review_note)) > 0))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reschedule_revision",
                table: "job_reschedule_requests",
                sql: "revision > 0 AND (original_job_revision IS NULL OR original_job_revision > 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_mf03_receipt_hash",
                table: "mf03_command_receipts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_mf03_receipt_key",
                table: "mf03_command_receipts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_mf03_receipt_success",
                table: "mf03_command_receipts");

            migrationBuilder.DropIndex(
                name: "IX_maintenance_schedule_history_schedule_id_id",
                table: "maintenance_schedule_history");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reschedule_new_schedule",
                table: "job_reschedule_requests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reschedule_old_schedule",
                table: "job_reschedule_requests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reschedule_reason",
                table: "job_reschedule_requests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reschedule_review",
                table: "job_reschedule_requests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reschedule_revision",
                table: "job_reschedule_requests");

            migrationBuilder.DropColumn(
                name: "departure_at",
                table: "service_job_history");

            migrationBuilder.DropColumn(
                name: "return_at",
                table: "service_job_history");

            migrationBuilder.DropColumn(
                name: "previous_snapshot_json",
                table: "maintenance_schedule_history");

            migrationBuilder.DropColumn(
                name: "original_job_revision",
                table: "job_reschedule_requests");

            migrationBuilder.CreateIndex(
                name: "IX_maintenance_schedule_history_schedule_id",
                table: "maintenance_schedule_history",
                column: "schedule_id");
        }
    }
}
