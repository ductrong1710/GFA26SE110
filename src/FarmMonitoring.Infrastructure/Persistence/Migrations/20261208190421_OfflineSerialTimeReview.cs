using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OfflineSerialTimeReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_sensor_readings_purpose_job",
                table: "sensor_readings");

            migrationBuilder.CreateTable(
                name: "serial_time_reviews",
                columns: table => new
                {
                    reading_id = table.Column<long>(type: "bigint", nullable: false),
                    removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    original_collected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    observed_rtt_ms = table.Column<int>(type: "integer", nullable: false),
                    proof = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    reviewed_by_id = table.Column<int>(type: "integer", nullable: true),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    evidence = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    approved = table.Column<bool>(type: "boolean", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_serial_time_reviews", x => x.reading_id);
                    table.CheckConstraint("ck_serial_time_review_decision", "(approved IS NULL AND reviewed_at IS NULL AND reviewed_by_id IS NULL AND evidence IS NULL) OR (approved IS NOT NULL AND reviewed_at IS NOT NULL AND reviewed_by_id IS NOT NULL AND evidence IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_serial_time_reviews_sensor_readings_reading_id",
                        column: x => x.reading_id,
                        principalTable: "sensor_readings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_serial_time_reviews_users_reviewed_by_id",
                        column: x => x.reviewed_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_sensor_readings_purpose_job",
                table: "sensor_readings",
                sql: "(purpose IS NULL AND installation_job_id IS NULL) OR (purpose = 'Operational' AND installation_job_id IS NULL) OR (purpose = 'PendingTimeReview' AND installation_job_id IS NULL AND offline_grant_id IS NOT NULL AND NOT is_valid) OR (purpose = 'InstallationTest' AND installation_job_id IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_serial_time_reviews_reviewed_by_id",
                table: "serial_time_reviews",
                column: "reviewed_by_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                LOCK TABLE serial_time_reviews IN ACCESS EXCLUSIVE MODE;
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM serial_time_reviews) THEN
                        RAISE EXCEPTION 'Không thể hạ phiên bản khi đã có hồ sơ đối soát thời điểm thu.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "serial_time_reviews");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sensor_readings_purpose_job",
                table: "sensor_readings");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sensor_readings_purpose_job",
                table: "sensor_readings",
                sql: "(purpose IS NULL AND installation_job_id IS NULL) OR (purpose = 'Operational' AND installation_job_id IS NULL) OR (purpose = 'InstallationTest' AND installation_job_id IS NOT NULL)");
        }
    }
}
