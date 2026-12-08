using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Mf03ServiceVisits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "visit_number",
                table: "service_material_requests",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "visit_number",
                table: "service_jobs",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "service_visits",
                columns: table => new
                {
                    job_id = table.Column<int>(type: "integer", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    technician_id = table.Column<int>(type: "integer", nullable: false),
                    departure_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    scheduled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    scheduled_end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    stopped_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_work = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    remaining_work = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    stop_reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    materials_needed = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    proposed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    returned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_visits", x => new { x.job_id, x.number });
                    table.ForeignKey(
                        name: "FK_service_visits_service_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "service_jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_visits_users_technician_id",
                        column: x => x.technician_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "service_visit_items",
                columns: table => new
                {
                    job_id = table.Column<int>(type: "integer", nullable: false),
                    visit_number = table.Column<int>(type: "integer", nullable: false),
                    device_id = table.Column<int>(type: "integer", nullable: false),
                    issue_movement_id = table.Column<int>(type: "integer", nullable: true),
                    receipt_movement_id = table.Column<int>(type: "integer", nullable: true),
                    receipt_evidence = table.Column<string>(type: "character varying(900)", maxLength: 900, nullable: true),
                    disposition = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_visit_items", x => new { x.job_id, x.visit_number, x.device_id });
                    table.ForeignKey(
                        name: "FK_service_visit_items_inventory_devices_device_id",
                        column: x => x.device_id,
                        principalTable: "inventory_devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_visit_items_service_visits_job_id_visit_number",
                        columns: x => new { x.job_id, x.visit_number },
                        principalTable: "service_visits",
                        principalColumns: new[] { "job_id", "number" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_visit_items_stock_movements_issue_movement_id",
                        column: x => x.issue_movement_id,
                        principalTable: "stock_movements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_visit_items_stock_movements_receipt_movement_id",
                        column: x => x.receipt_movement_id,
                        principalTable: "stock_movements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_service_visit_items_device_id",
                table: "service_visit_items",
                column: "device_id");

            migrationBuilder.CreateIndex(
                name: "IX_service_visit_items_issue_movement_id",
                table: "service_visit_items",
                column: "issue_movement_id");

            migrationBuilder.CreateIndex(
                name: "IX_service_visit_items_receipt_movement_id",
                table: "service_visit_items",
                column: "receipt_movement_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_service_visits_technician_id",
                table: "service_visits",
                column: "technician_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM service_visits) THEN
                        RAISE EXCEPTION 'Không thể hạ schema khi đã có lịch sử chuyến dịch vụ.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "service_visit_items");

            migrationBuilder.DropTable(
                name: "service_visits");

            migrationBuilder.DropColumn(
                name: "visit_number",
                table: "service_material_requests");

            migrationBuilder.DropColumn(
                name: "visit_number",
                table: "service_jobs");
        }
    }
}
