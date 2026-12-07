using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SensorDriverCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "driver_catalog_audits",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    actor_user_id = table.Column<int>(type: "integer", nullable: true),
                    gateway_id = table.Column<int>(type: "integer", nullable: true),
                    source_gateway_id = table.Column<int>(type: "integer", nullable: true),
                    board_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    firmware_version = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    driver_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    manifest_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    snapshot_json = table.Column<string>(type: "jsonb", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_driver_catalog_audits", x => x.id);
                    table.ForeignKey(
                        name: "FK_driver_catalog_audits_gateways_gateway_id",
                        column: x => x.gateway_id,
                        principalTable: "gateways",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_driver_catalog_audits_gateways_source_gateway_id",
                        column: x => x.source_gateway_id,
                        principalTable: "gateways",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_driver_catalog_audits_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "driver_manifest_releases",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    board_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    firmware_version = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    manifest_json = table.Column<string>(type: "jsonb", nullable: false),
                    manifest_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    source = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    published_by_user_id = table.Column<int>(type: "integer", nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_driver_manifest_releases", x => x.id);
                    table.ForeignKey(
                        name: "FK_driver_manifest_releases_users_published_by_user_id",
                        column: x => x.published_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "gateway_driver_reports",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    gateway_id = table.Column<int>(type: "integer", nullable: false),
                    source_gateway_id = table.Column<int>(type: "integer", nullable: false),
                    board_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    firmware_version = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    manifest_json = table.Column<string>(type: "jsonb", nullable: false),
                    manifest_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    demo_mode = table.Column<bool>(type: "boolean", nullable: false),
                    last_reported_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gateway_driver_reports", x => x.id);
                    table.ForeignKey(
                        name: "FK_gateway_driver_reports_gateways_gateway_id",
                        column: x => x.gateway_id,
                        principalTable: "gateways",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_gateway_driver_reports_gateways_source_gateway_id",
                        column: x => x.source_gateway_id,
                        principalTable: "gateways",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sensor_driver_definitions",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    release_id = table.Column<int>(type: "integer", nullable: false),
                    driver_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    driver_version = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    display_name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    interface_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    definition_json = table.Column<string>(type: "jsonb", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sensor_driver_definitions", x => x.id);
                    table.CheckConstraint("ck_sensor_driver_revision", "revision > 0");
                    table.CheckConstraint("ck_sensor_driver_status", "status IN ('ACTIVE','DEPRECATED')");
                    table.ForeignKey(
                        name: "FK_sensor_driver_definitions_driver_manifest_releases_release_~",
                        column: x => x.release_id,
                        principalTable: "driver_manifest_releases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_driver_catalog_audits_actor_user_id",
                table: "driver_catalog_audits",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_driver_catalog_audits_at",
                table: "driver_catalog_audits",
                column: "at");

            migrationBuilder.CreateIndex(
                name: "IX_driver_catalog_audits_gateway_id",
                table: "driver_catalog_audits",
                column: "gateway_id");

            migrationBuilder.CreateIndex(
                name: "IX_driver_catalog_audits_source_gateway_id",
                table: "driver_catalog_audits",
                column: "source_gateway_id");

            migrationBuilder.CreateIndex(
                name: "IX_driver_manifest_releases_board_type_firmware_version",
                table: "driver_manifest_releases",
                columns: new[] { "board_type", "firmware_version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_driver_manifest_releases_published_by_user_id",
                table: "driver_manifest_releases",
                column: "published_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_gateway_driver_reports_board_type_firmware_version_manifest~",
                table: "gateway_driver_reports",
                columns: new[] { "board_type", "firmware_version", "manifest_hash" });

            migrationBuilder.CreateIndex(
                name: "IX_gateway_driver_reports_gateway_id_source_gateway_id_board_t~",
                table: "gateway_driver_reports",
                columns: new[] { "gateway_id", "source_gateway_id", "board_type" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_gateway_driver_reports_source_gateway_id",
                table: "gateway_driver_reports",
                column: "source_gateway_id");

            migrationBuilder.CreateIndex(
                name: "IX_sensor_driver_definitions_driver_code",
                table: "sensor_driver_definitions",
                column: "driver_code");

            migrationBuilder.CreateIndex(
                name: "IX_sensor_driver_definitions_release_id_driver_code",
                table: "sensor_driver_definitions",
                columns: new[] { "release_id", "driver_code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "driver_catalog_audits");

            migrationBuilder.DropTable(
                name: "gateway_driver_reports");

            migrationBuilder.DropTable(
                name: "sensor_driver_definitions");

            migrationBuilder.DropTable(
                name: "driver_manifest_releases");
        }
    }
}
