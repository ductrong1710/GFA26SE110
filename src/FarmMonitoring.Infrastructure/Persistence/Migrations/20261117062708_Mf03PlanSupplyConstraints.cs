using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Mf03PlanSupplyConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_service_device_replacements_service_plans_plan_id",
                table: "service_device_replacements");

            migrationBuilder.DropForeignKey(
                name: "FK_service_plans_service_plans_supersedes_id",
                table: "service_plans");

            migrationBuilder.DropForeignKey(
                name: "FK_service_reports_service_plans_plan_id",
                table: "service_reports");

            migrationBuilder.DropForeignKey(
                name: "FK_service_supply_requests_service_plans_plan_id",
                table: "service_supply_requests");

            migrationBuilder.DropIndex(
                name: "IX_service_reports_plan_id",
                table: "service_reports");

            migrationBuilder.DropIndex(
                name: "IX_service_plans_supersedes_id",
                table: "service_plans");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_service_plans_id_job_id",
                table: "service_plans",
                columns: new[] { "id", "job_id" });

            migrationBuilder.CreateIndex(
                name: "IX_service_supply_requests_plan_id_job_id",
                table: "service_supply_requests",
                columns: new[] { "plan_id", "job_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_service_supply_revision",
                table: "service_supply_requests",
                sql: "revision > 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_service_supply_status",
                table: "service_supply_requests",
                sql: "status IN ('REQUESTED','APPROVED','RECEIVED','CONSUMED','REJECTED','CANCELLED','RETURNED')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_service_supply_line_number",
                table: "service_supply_lines",
                sql: "plan_line_number >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_service_reports_plan_id_job_id",
                table: "service_reports",
                columns: new[] { "plan_id", "job_id" });

            migrationBuilder.CreateIndex(
                name: "IX_service_plans_supersedes_id_job_id",
                table: "service_plans",
                columns: new[] { "supersedes_id", "job_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_service_plan_handling",
                table: "service_plans",
                sql: "handling_type IN ('MAINTENANCE','REPAIR','REPLACEMENT')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_service_plan_owner_decision",
                table: "service_plans",
                sql: "(owner_approved_by_id IS NULL) = (owner_approved_at IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_service_plan_supersedes",
                table: "service_plans",
                sql: "supersedes_id IS NULL OR supersedes_id <> id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_service_plan_target",
                table: "service_plans",
                sql: "num_nonnulls(sensor_node_id, uav_id, gateway_id) <= 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_service_plan_total",
                table: "service_plans",
                sql: "total_vnd >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_service_plan_version",
                table: "service_plans",
                sql: "version > 0");

            migrationBuilder.CreateIndex(
                name: "IX_service_device_replacements_plan_id_job_id",
                table: "service_device_replacements",
                columns: new[] { "plan_id", "job_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_service_device_replacements_service_plans_plan_id_job_id",
                table: "service_device_replacements",
                columns: new[] { "plan_id", "job_id" },
                principalTable: "service_plans",
                principalColumns: new[] { "id", "job_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_service_plans_service_plans_supersedes_id_job_id",
                table: "service_plans",
                columns: new[] { "supersedes_id", "job_id" },
                principalTable: "service_plans",
                principalColumns: new[] { "id", "job_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_service_reports_service_plans_plan_id_job_id",
                table: "service_reports",
                columns: new[] { "plan_id", "job_id" },
                principalTable: "service_plans",
                principalColumns: new[] { "id", "job_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_service_supply_requests_service_plans_plan_id_job_id",
                table: "service_supply_requests",
                columns: new[] { "plan_id", "job_id" },
                principalTable: "service_plans",
                principalColumns: new[] { "id", "job_id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_service_device_replacements_service_plans_plan_id_job_id",
                table: "service_device_replacements");

            migrationBuilder.DropForeignKey(
                name: "FK_service_plans_service_plans_supersedes_id_job_id",
                table: "service_plans");

            migrationBuilder.DropForeignKey(
                name: "FK_service_reports_service_plans_plan_id_job_id",
                table: "service_reports");

            migrationBuilder.DropForeignKey(
                name: "FK_service_supply_requests_service_plans_plan_id_job_id",
                table: "service_supply_requests");

            migrationBuilder.DropIndex(
                name: "IX_service_supply_requests_plan_id_job_id",
                table: "service_supply_requests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_service_supply_revision",
                table: "service_supply_requests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_service_supply_status",
                table: "service_supply_requests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_service_supply_line_number",
                table: "service_supply_lines");

            migrationBuilder.DropIndex(
                name: "IX_service_reports_plan_id_job_id",
                table: "service_reports");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_service_plans_id_job_id",
                table: "service_plans");

            migrationBuilder.DropIndex(
                name: "IX_service_plans_supersedes_id_job_id",
                table: "service_plans");

            migrationBuilder.DropCheckConstraint(
                name: "ck_service_plan_handling",
                table: "service_plans");

            migrationBuilder.DropCheckConstraint(
                name: "ck_service_plan_owner_decision",
                table: "service_plans");

            migrationBuilder.DropCheckConstraint(
                name: "ck_service_plan_supersedes",
                table: "service_plans");

            migrationBuilder.DropCheckConstraint(
                name: "ck_service_plan_target",
                table: "service_plans");

            migrationBuilder.DropCheckConstraint(
                name: "ck_service_plan_total",
                table: "service_plans");

            migrationBuilder.DropCheckConstraint(
                name: "ck_service_plan_version",
                table: "service_plans");

            migrationBuilder.DropIndex(
                name: "IX_service_device_replacements_plan_id_job_id",
                table: "service_device_replacements");

            migrationBuilder.CreateIndex(
                name: "IX_service_reports_plan_id",
                table: "service_reports",
                column: "plan_id");

            migrationBuilder.CreateIndex(
                name: "IX_service_plans_supersedes_id",
                table: "service_plans",
                column: "supersedes_id");

            migrationBuilder.AddForeignKey(
                name: "FK_service_device_replacements_service_plans_plan_id",
                table: "service_device_replacements",
                column: "plan_id",
                principalTable: "service_plans",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_service_plans_service_plans_supersedes_id",
                table: "service_plans",
                column: "supersedes_id",
                principalTable: "service_plans",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_service_reports_service_plans_plan_id",
                table: "service_reports",
                column: "plan_id",
                principalTable: "service_plans",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_service_supply_requests_service_plans_plan_id",
                table: "service_supply_requests",
                column: "plan_id",
                principalTable: "service_plans",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
