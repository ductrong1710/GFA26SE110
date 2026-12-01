using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Mf03AssignmentConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_service_job_assignments_job_id_technician_id",
                table: "service_job_assignments",
                columns: new[] { "job_id", "technician_id" },
                filter: "decision = 'REJECTED'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_service_assignment_decision",
                table: "service_job_assignments",
                sql: "decision IN ('PENDING','ACCEPTED','REJECTED','SUPERSEDED','LEGACY') AND (NOT is_current OR decision IN ('PENDING','ACCEPTED','LEGACY'))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_service_assignment_response",
                table: "service_job_assignments",
                sql: "(decision NOT IN ('ACCEPTED','REJECTED') OR (decided_at IS NOT NULL AND decided_at >= assigned_at)) AND (decision <> 'REJECTED' OR length(btrim(note)) > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_service_assignment_schedule",
                table: "service_job_assignments",
                sql: "scheduled_at < scheduled_end_at AND (departure_at IS NULL OR departure_at <= scheduled_at) AND (return_at IS NULL OR return_at >= scheduled_end_at)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_service_assignment_sequence",
                table: "service_job_assignments",
                sql: "sequence > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_service_job_assignments_job_id_technician_id",
                table: "service_job_assignments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_service_assignment_decision",
                table: "service_job_assignments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_service_assignment_response",
                table: "service_job_assignments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_service_assignment_schedule",
                table: "service_job_assignments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_service_assignment_sequence",
                table: "service_job_assignments");
        }
    }
}
