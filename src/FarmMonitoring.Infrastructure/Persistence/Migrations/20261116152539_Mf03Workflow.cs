using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Mf03Workflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_service_plans_gateway_id",
                table: "service_plans");

            migrationBuilder.DropIndex(
                name: "IX_service_plans_job_id",
                table: "service_plans");

            migrationBuilder.DropIndex(
                name: "IX_service_plans_sensor_node_id",
                table: "service_plans");

            migrationBuilder.DropIndex(
                name: "IX_service_plans_uav_id",
                table: "service_plans");

            migrationBuilder.AddColumn<int>(
                name: "plan_id",
                table: "service_reports",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "contract_snapshot_json",
                table: "service_plans",
                type: "jsonb",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "executed_at",
                table: "service_plans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "handling_type",
                table: "service_plans",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "owner_approved_at",
                table: "service_plans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "owner_approved_by_id",
                table: "service_plans",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "supersedes_id",
                table: "service_plans",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "version",
                table: "service_plans",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "warranty_evidence_json",
                table: "service_plans",
                type: "jsonb",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AlterColumn<int>(
                name: "technician_id",
                table: "service_jobs",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "scheduled_end_at",
                table: "service_jobs",
                type: "timestamp with time zone",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "scheduled_at",
                table: "service_jobs",
                type: "timestamp with time zone",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "departure_at",
                table: "service_jobs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "resume_status",
                table: "service_jobs",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "return_at",
                table: "service_jobs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "technician_id",
                table: "service_job_history",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "scheduled_end_at",
                table: "service_job_history",
                type: "timestamp with time zone",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "scheduled_at",
                table: "service_job_history",
                type: "timestamp with time zone",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone");

            migrationBuilder.AddColumn<int>(
                name: "plan_id",
                table: "service_device_replacements",
                type: "integer",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "technician_id",
                table: "maintenance_schedules",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "departure_at",
                table: "installation_jobs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "return_at",
                table: "installation_jobs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "departure_at",
                table: "installation_job_history",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "return_at",
                table: "installation_job_history",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "job_reschedule_requests",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    service_job_id = table.Column<int>(type: "integer", nullable: true),
                    installation_job_id = table.Column<int>(type: "integer", nullable: true),
                    technician_id = table.Column<int>(type: "integer", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    reason = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    evidence_json = table.Column<string>(type: "jsonb", nullable: false),
                    earliest_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    old_scheduled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    old_scheduled_end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    old_departure_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    old_return_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    scheduled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    scheduled_end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    departure_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    return_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reviewed_by_id = table.Column<int>(type: "integer", nullable: true),
                    review_note = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_job_reschedule_requests", x => x.id);
                    table.CheckConstraint("ck_job_reschedule_requests", "(service_job_id IS NULL) <> (installation_job_id IS NULL)");
                    table.ForeignKey(
                        name: "FK_job_reschedule_requests_installation_jobs_installation_job_~",
                        column: x => x.installation_job_id,
                        principalTable: "installation_jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_job_reschedule_requests_service_jobs_service_job_id",
                        column: x => x.service_job_id,
                        principalTable: "service_jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_job_reschedule_requests_users_reviewed_by_id",
                        column: x => x.reviewed_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_job_reschedule_requests_users_technician_id",
                        column: x => x.technician_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "maintenance_schedule_history",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    schedule_id = table.Column<int>(type: "integer", nullable: false),
                    user_id = table.Column<int>(type: "integer", nullable: false),
                    action = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    snapshot_json = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_maintenance_schedule_history", x => x.id);
                    table.ForeignKey(
                        name: "FK_maintenance_schedule_history_maintenance_schedules_schedule~",
                        column: x => x.schedule_id,
                        principalTable: "maintenance_schedules",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_maintenance_schedule_history_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "mf03_command_receipts",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    actor_id = table.Column<int>(type: "integer", nullable: false),
                    operation = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    request_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    payload_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    reference = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    role_signature = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    status_code = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mf03_command_receipts", x => x.id);
                    table.ForeignKey(
                        name: "FK_mf03_command_receipts_users_actor_id",
                        column: x => x.actor_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "service_job_assignments",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    job_id = table.Column<int>(type: "integer", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    technician_id = table.Column<int>(type: "integer", nullable: false),
                    is_current = table.Column<bool>(type: "boolean", nullable: false),
                    decision = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    assigned_by_id = table.Column<int>(type: "integer", nullable: false),
                    assigned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    note = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    scheduled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    scheduled_end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    departure_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    return_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_job_assignments", x => x.id);
                    table.ForeignKey(
                        name: "FK_service_job_assignments_service_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "service_jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_job_assignments_users_assigned_by_id",
                        column: x => x.assigned_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_job_assignments_users_technician_id",
                        column: x => x.technician_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "service_plan_decisions",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    plan_id = table.Column<int>(type: "integer", nullable: false),
                    user_id = table.Column<int>(type: "integer", nullable: false),
                    action = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    note = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_plan_decisions", x => x.id);
                    table.ForeignKey(
                        name: "FK_service_plan_decisions_service_plans_plan_id",
                        column: x => x.plan_id,
                        principalTable: "service_plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_plan_decisions_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "service_supply_requests",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    job_id = table.Column<int>(type: "integer", nullable: false),
                    plan_id = table.Column<int>(type: "integer", nullable: false),
                    technician_id = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    note = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    review_note = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    reviewed_by_id = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    returned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_supply_requests", x => x.id);
                    table.ForeignKey(
                        name: "FK_service_supply_requests_service_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "service_jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_supply_requests_service_plans_plan_id",
                        column: x => x.plan_id,
                        principalTable: "service_plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_supply_requests_users_reviewed_by_id",
                        column: x => x.reviewed_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_supply_requests_users_technician_id",
                        column: x => x.technician_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "service_supply_lines",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    request_id = table.Column<int>(type: "integer", nullable: false),
                    plan_line_number = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    requested = table.Column<int>(type: "integer", nullable: false),
                    approved = table.Column<int>(type: "integer", nullable: false),
                    received = table.Column<int>(type: "integer", nullable: false),
                    used = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_supply_lines", x => x.id);
                    table.CheckConstraint("ck_service_supply_lines", "requested > 0 AND approved >= 0 AND received >= 0 AND used >= 0 AND used <= received AND received <= approved AND approved <= requested");
                    table.ForeignKey(
                        name: "FK_service_supply_lines_service_supply_requests_request_id",
                        column: x => x.request_id,
                        principalTable: "service_supply_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_service_reports_plan_id",
                table: "service_reports",
                column: "plan_id");

            migrationBuilder.CreateIndex(
                name: "IX_service_plans_gateway_id",
                table: "service_plans",
                column: "gateway_id");

            migrationBuilder.CreateIndex(
                name: "IX_service_plans_job_id",
                table: "service_plans",
                column: "job_id",
                unique: true,
                filter: "status IN ('PROPOSED','AWAITING_OWNER','APPROVED')");

            migrationBuilder.CreateIndex(
                name: "IX_service_plans_job_id_version",
                table: "service_plans",
                columns: new[] { "job_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_service_plans_owner_approved_by_id",
                table: "service_plans",
                column: "owner_approved_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_service_plans_sensor_node_id",
                table: "service_plans",
                column: "sensor_node_id");

            migrationBuilder.CreateIndex(
                name: "IX_service_plans_supersedes_id",
                table: "service_plans",
                column: "supersedes_id");

            migrationBuilder.CreateIndex(
                name: "IX_service_plans_uav_id",
                table: "service_plans",
                column: "uav_id");

            migrationBuilder.CreateIndex(
                name: "IX_service_device_replacements_plan_id",
                table: "service_device_replacements",
                column: "plan_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_job_reschedule_requests_installation_job_id",
                table: "job_reschedule_requests",
                column: "installation_job_id",
                unique: true,
                filter: "status = 'PENDING' AND installation_job_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_job_reschedule_requests_reviewed_by_id",
                table: "job_reschedule_requests",
                column: "reviewed_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_job_reschedule_requests_service_job_id",
                table: "job_reschedule_requests",
                column: "service_job_id",
                unique: true,
                filter: "status = 'PENDING' AND service_job_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_job_reschedule_requests_technician_id",
                table: "job_reschedule_requests",
                column: "technician_id");

            migrationBuilder.CreateIndex(
                name: "IX_maintenance_schedule_history_schedule_id",
                table: "maintenance_schedule_history",
                column: "schedule_id");

            migrationBuilder.CreateIndex(
                name: "IX_maintenance_schedule_history_user_id",
                table: "maintenance_schedule_history",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_mf03_command_receipts_actor_id_operation_request_key",
                table: "mf03_command_receipts",
                columns: new[] { "actor_id", "operation", "request_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_service_job_assignments_assigned_by_id",
                table: "service_job_assignments",
                column: "assigned_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_service_job_assignments_job_id",
                table: "service_job_assignments",
                column: "job_id",
                unique: true,
                filter: "is_current");

            migrationBuilder.CreateIndex(
                name: "IX_service_job_assignments_job_id_sequence",
                table: "service_job_assignments",
                columns: new[] { "job_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_service_job_assignments_technician_id",
                table: "service_job_assignments",
                column: "technician_id");

            migrationBuilder.CreateIndex(
                name: "IX_service_plan_decisions_plan_id",
                table: "service_plan_decisions",
                column: "plan_id");

            migrationBuilder.CreateIndex(
                name: "IX_service_plan_decisions_user_id",
                table: "service_plan_decisions",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_service_supply_lines_request_id_plan_line_number",
                table: "service_supply_lines",
                columns: new[] { "request_id", "plan_line_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_service_supply_requests_job_id",
                table: "service_supply_requests",
                column: "job_id");

            migrationBuilder.CreateIndex(
                name: "IX_service_supply_requests_plan_id",
                table: "service_supply_requests",
                column: "plan_id",
                unique: true,
                filter: "status IN ('REQUESTED','APPROVED','RECEIVED')");

            migrationBuilder.CreateIndex(
                name: "IX_service_supply_requests_reviewed_by_id",
                table: "service_supply_requests",
                column: "reviewed_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_service_supply_requests_technician_id",
                table: "service_supply_requests",
                column: "technician_id");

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
                name: "FK_service_plans_users_owner_approved_by_id",
                table: "service_plans",
                column: "owner_approved_by_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_service_reports_service_plans_plan_id",
                table: "service_reports",
                column: "plan_id",
                principalTable: "service_plans",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_service_device_replacements_service_plans_plan_id",
                table: "service_device_replacements");

            migrationBuilder.DropForeignKey(
                name: "FK_service_plans_service_plans_supersedes_id",
                table: "service_plans");

            migrationBuilder.DropForeignKey(
                name: "FK_service_plans_users_owner_approved_by_id",
                table: "service_plans");

            migrationBuilder.DropForeignKey(
                name: "FK_service_reports_service_plans_plan_id",
                table: "service_reports");

            migrationBuilder.DropTable(
                name: "job_reschedule_requests");

            migrationBuilder.DropTable(
                name: "maintenance_schedule_history");

            migrationBuilder.DropTable(
                name: "mf03_command_receipts");

            migrationBuilder.DropTable(
                name: "service_job_assignments");

            migrationBuilder.DropTable(
                name: "service_plan_decisions");

            migrationBuilder.DropTable(
                name: "service_supply_lines");

            migrationBuilder.DropTable(
                name: "service_supply_requests");

            migrationBuilder.DropIndex(
                name: "IX_service_reports_plan_id",
                table: "service_reports");

            migrationBuilder.DropIndex(
                name: "IX_service_plans_gateway_id",
                table: "service_plans");

            migrationBuilder.DropIndex(
                name: "IX_service_plans_job_id",
                table: "service_plans");

            migrationBuilder.DropIndex(
                name: "IX_service_plans_job_id_version",
                table: "service_plans");

            migrationBuilder.DropIndex(
                name: "IX_service_plans_owner_approved_by_id",
                table: "service_plans");

            migrationBuilder.DropIndex(
                name: "IX_service_plans_sensor_node_id",
                table: "service_plans");

            migrationBuilder.DropIndex(
                name: "IX_service_plans_supersedes_id",
                table: "service_plans");

            migrationBuilder.DropIndex(
                name: "IX_service_plans_uav_id",
                table: "service_plans");

            migrationBuilder.DropIndex(
                name: "IX_service_device_replacements_plan_id",
                table: "service_device_replacements");

            migrationBuilder.DropColumn(
                name: "plan_id",
                table: "service_reports");

            migrationBuilder.DropColumn(
                name: "contract_snapshot_json",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "executed_at",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "handling_type",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "owner_approved_at",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "owner_approved_by_id",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "supersedes_id",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "version",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "warranty_evidence_json",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "departure_at",
                table: "service_jobs");

            migrationBuilder.DropColumn(
                name: "resume_status",
                table: "service_jobs");

            migrationBuilder.DropColumn(
                name: "return_at",
                table: "service_jobs");

            migrationBuilder.DropColumn(
                name: "plan_id",
                table: "service_device_replacements");

            migrationBuilder.DropColumn(
                name: "departure_at",
                table: "installation_jobs");

            migrationBuilder.DropColumn(
                name: "return_at",
                table: "installation_jobs");

            migrationBuilder.DropColumn(
                name: "departure_at",
                table: "installation_job_history");

            migrationBuilder.DropColumn(
                name: "return_at",
                table: "installation_job_history");

            migrationBuilder.AlterColumn<int>(
                name: "technician_id",
                table: "service_jobs",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "scheduled_end_at",
                table: "service_jobs",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "scheduled_at",
                table: "service_jobs",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "technician_id",
                table: "service_job_history",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "scheduled_end_at",
                table: "service_job_history",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "scheduled_at",
                table: "service_job_history",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "technician_id",
                table: "maintenance_schedules",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_service_plans_gateway_id",
                table: "service_plans",
                column: "gateway_id",
                unique: true,
                filter: "status IN ('PROPOSED','APPROVED','EXECUTED') AND gateway_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_service_plans_job_id",
                table: "service_plans",
                column: "job_id",
                unique: true,
                filter: "status IN ('PROPOSED','APPROVED','EXECUTED')");

            migrationBuilder.CreateIndex(
                name: "IX_service_plans_sensor_node_id",
                table: "service_plans",
                column: "sensor_node_id",
                unique: true,
                filter: "status IN ('PROPOSED','APPROVED','EXECUTED') AND sensor_node_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_service_plans_uav_id",
                table: "service_plans",
                column: "uav_id",
                unique: true,
                filter: "status IN ('PROPOSED','APPROVED','EXECUTED') AND uav_id IS NOT NULL");
        }
    }
}
