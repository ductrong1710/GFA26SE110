using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Mf03ServiceMaterials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "service_material_serial_id",
                table: "stock_movements",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "service_material_requests",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    job_id = table.Column<int>(type: "integer", nullable: false),
                    client_request_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_material_requests", x => x.id);
                    table.CheckConstraint("ck_service_material_request", "revision > 0 AND btrim(client_request_id) <> ''");
                    table.ForeignKey(
                        name: "FK_service_material_requests_service_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "service_jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "service_material_versions",
                columns: table => new
                {
                    request_id = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    submitted_by_id = table.Column<int>(type: "integer", nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_material_versions", x => new { x.request_id, x.version });
                    table.CheckConstraint("ck_service_material_version", "version > 0 AND btrim(reason) <> ''");
                    table.ForeignKey(
                        name: "FK_service_material_versions_service_material_requests_request~",
                        column: x => x.request_id,
                        principalTable: "service_material_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_material_versions_users_submitted_by_id",
                        column: x => x.submitted_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "service_material_decisions",
                columns: table => new
                {
                    request_id = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    stage = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    approved = table.Column<bool>(type: "boolean", nullable: false),
                    note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    reviewed_by_id = table.Column<int>(type: "integer", nullable: false),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_material_decisions", x => new { x.request_id, x.version, x.stage });
                    table.CheckConstraint("ck_service_material_review", "stage IN ('Quantity', 'Issue') AND (approved OR btrim(note) <> '')");
                    table.ForeignKey(
                        name: "FK_service_material_decisions_service_material_versions_reques~",
                        columns: x => new { x.request_id, x.version },
                        principalTable: "service_material_versions",
                        principalColumns: new[] { "request_id", "version" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_material_decisions_users_reviewed_by_id",
                        column: x => x.reviewed_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "service_material_lines",
                columns: table => new
                {
                    request_id = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    product_id = table.Column<int>(type: "integer", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_material_lines", x => new { x.request_id, x.version, x.product_id });
                    table.CheckConstraint("ck_service_material_quantity", "quantity > 0");
                    table.ForeignKey(
                        name: "FK_service_material_lines_inventory_device_types_product_id",
                        column: x => x.product_id,
                        principalTable: "inventory_device_types",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_material_lines_service_material_versions_request_id~",
                        columns: x => new { x.request_id, x.version },
                        principalTable: "service_material_versions",
                        principalColumns: new[] { "request_id", "version" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "service_material_serials",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    request_id = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    product_id = table.Column<int>(type: "integer", nullable: false),
                    inventory_device_id = table.Column<int>(type: "integer", nullable: false),
                    selected_by_id = table.Column<int>(type: "integer", nullable: false),
                    selected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_material_serials", x => x.id);
                    table.UniqueConstraint("AK_service_material_serials_id_inventory_device_id", x => new { x.id, x.inventory_device_id });
                    table.ForeignKey(
                        name: "FK_service_material_serials_inventory_devices_inventory_device~",
                        column: x => x.inventory_device_id,
                        principalTable: "inventory_devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_material_serials_service_material_lines_request_id_~",
                        columns: x => new { x.request_id, x.version, x.product_id },
                        principalTable: "service_material_lines",
                        principalColumns: new[] { "request_id", "version", "product_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_material_serials_users_selected_by_id",
                        column: x => x.selected_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_stock_movements_service_material_serial_id_DeviceId",
                table: "stock_movements",
                columns: new[] { "service_material_serial_id", "DeviceId" });

            migrationBuilder.CreateIndex(
                name: "ux_service_material_issue_movement",
                table: "stock_movements",
                column: "service_material_serial_id",
                unique: true,
                filter: "service_material_serial_id IS NOT NULL AND \"Status\" = 'Issued'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_movement_source",
                table: "stock_movements",
                sql: "num_nonnulls(\"InstallationStockReportId\", service_material_serial_id) <= 1");

            migrationBuilder.CreateIndex(
                name: "IX_service_material_decisions_reviewed_by_id",
                table: "service_material_decisions",
                column: "reviewed_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_service_material_lines_product_id",
                table: "service_material_lines",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "IX_service_material_requests_job_id_client_request_id",
                table: "service_material_requests",
                columns: new[] { "job_id", "client_request_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_service_material_serials_request_id_version_inventory_devic~",
                table: "service_material_serials",
                columns: new[] { "request_id", "version", "inventory_device_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_service_material_serials_request_id_version_product_id",
                table: "service_material_serials",
                columns: new[] { "request_id", "version", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_service_material_serials_selected_by_id",
                table: "service_material_serials",
                column: "selected_by_id");

            migrationBuilder.CreateIndex(
                name: "ux_service_material_active_serial",
                table: "service_material_serials",
                column: "inventory_device_id",
                unique: true,
                filter: "released_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_service_material_versions_submitted_by_id",
                table: "service_material_versions",
                column: "submitted_by_id");

            migrationBuilder.AddForeignKey(
                name: "FK_stock_movements_service_material_serials_service_material_s~",
                table: "stock_movements",
                columns: new[] { "service_material_serial_id", "DeviceId" },
                principalTable: "service_material_serials",
                principalColumns: new[] { "id", "inventory_device_id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM service_material_requests) THEN
                        RAISE EXCEPTION 'Cannot downgrade while service material requests exist.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_stock_movements_service_material_serials_service_material_s~",
                table: "stock_movements");

            migrationBuilder.DropTable(
                name: "service_material_decisions");

            migrationBuilder.DropTable(
                name: "service_material_serials");

            migrationBuilder.DropTable(
                name: "service_material_lines");

            migrationBuilder.DropTable(
                name: "service_material_versions");

            migrationBuilder.DropTable(
                name: "service_material_requests");

            migrationBuilder.DropIndex(
                name: "IX_stock_movements_service_material_serial_id_DeviceId",
                table: "stock_movements");

            migrationBuilder.DropIndex(
                name: "ux_service_material_issue_movement",
                table: "stock_movements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_movement_source",
                table: "stock_movements");

            migrationBuilder.DropColumn(
                name: "service_material_serial_id",
                table: "stock_movements");
        }
    }
}
