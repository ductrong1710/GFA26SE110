using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Mf02AssetsAndUavServices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "commissioned_at",
                table: "uavs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "manufacturer",
                table: "uavs",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "serial_number",
                table: "uavs",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "warranty_notes",
                table: "uavs",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "warranty_until",
                table: "uavs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "commissioned_at",
                table: "sensor_nodes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "manufacturer",
                table: "sensor_nodes",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "serial_number",
                table: "sensor_nodes",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "warranty_notes",
                table: "sensor_nodes",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "warranty_until",
                table: "sensor_nodes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "commissioned_at",
                table: "gateways",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "manufacturer",
                table: "gateways",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "serial_number",
                table: "gateways",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "warranty_notes",
                table: "gateways",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "warranty_until",
                table: "gateways",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "asset_history",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    sensor_node_id = table.Column<int>(type: "integer", nullable: true),
                    uav_id = table.Column<int>(type: "integer", nullable: true),
                    gateway_id = table.Column<int>(type: "integer", nullable: true),
                    actor_id = table.Column<int>(type: "integer", nullable: false),
                    action = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_asset_history", x => x.id);
                    table.CheckConstraint("ck_asset_history_identity", "num_nonnulls(sensor_node_id,uav_id,gateway_id) = 1");
                    table.ForeignKey(
                        name: "FK_asset_history_gateways_gateway_id",
                        column: x => x.gateway_id,
                        principalTable: "gateways",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_asset_history_sensor_nodes_sensor_node_id",
                        column: x => x.sensor_node_id,
                        principalTable: "sensor_nodes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_asset_history_uavs_uav_id",
                        column: x => x.uav_id,
                        principalTable: "uavs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_asset_history_users_actor_id",
                        column: x => x.actor_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "uav_service_requests",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    farm_id = table.Column<int>(type: "integer", nullable: false),
                    zone_id = table.Column<int>(type: "integer", nullable: true),
                    requested_by_id = table.Column<int>(type: "integer", nullable: false),
                    type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    desired_start_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    desired_end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    covered_contract_id = table.Column<int>(type: "integer", nullable: true),
                    coverage_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    operator_id = table.Column<int>(type: "integer", nullable: true),
                    scheduled_by_id = table.Column<int>(type: "integer", nullable: true),
                    mission_id = table.Column<int>(type: "integer", nullable: true),
                    uav_id = table.Column<int>(type: "integer", nullable: true),
                    gateway_id = table.Column<int>(type: "integer", nullable: true),
                    start_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    flight_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    flight_note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    upload_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    acceptance_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    acceptance_reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_uav_service_requests", x => x.id);
                    table.ForeignKey(
                        name: "FK_uav_service_requests_farms_farm_id",
                        column: x => x.farm_id,
                        principalTable: "farms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_uav_service_requests_gateways_gateway_id",
                        column: x => x.gateway_id,
                        principalTable: "gateways",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_uav_service_requests_missions_mission_id",
                        column: x => x.mission_id,
                        principalTable: "missions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_uav_service_requests_rental_contracts_covered_contract_id",
                        column: x => x.covered_contract_id,
                        principalTable: "rental_contracts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_uav_service_requests_uavs_uav_id",
                        column: x => x.uav_id,
                        principalTable: "uavs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_uav_service_requests_users_operator_id",
                        column: x => x.operator_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_uav_service_requests_users_requested_by_id",
                        column: x => x.requested_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_uav_service_requests_users_scheduled_by_id",
                        column: x => x.scheduled_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_uav_service_requests_zones_zone_id",
                        column: x => x.zone_id,
                        principalTable: "zones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "uav_service_history",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    request_id = table.Column<int>(type: "integer", nullable: false),
                    action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    actor_id = table.Column<int>(type: "integer", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_uav_service_history", x => x.id);
                    table.ForeignKey(
                        name: "FK_uav_service_history_uav_service_requests_request_id",
                        column: x => x.request_id,
                        principalTable: "uav_service_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_uav_service_history_users_actor_id",
                        column: x => x.actor_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "uav_service_quotes",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    request_id = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    scope = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    flight_minutes = table.Column<int>(type: "integer", nullable: false),
                    lines_json = table.Column<string>(type: "jsonb", nullable: false),
                    total_vnd = table.Column<long>(type: "bigint", nullable: false),
                    created_by_id = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    accepted_by_id = table.Column<int>(type: "integer", nullable: true),
                    accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_uav_service_quotes", x => x.id);
                    table.ForeignKey(
                        name: "FK_uav_service_quotes_uav_service_requests_request_id",
                        column: x => x.request_id,
                        principalTable: "uav_service_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_uav_service_quotes_users_accepted_by_id",
                        column: x => x.accepted_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_uav_service_quotes_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "uav_service_videos",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    request_id = table.Column<int>(type: "integer", nullable: false),
                    storage_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    bytes = table.Column<long>(type: "bigint", nullable: false),
                    duration_seconds = table.Column<double>(type: "double precision", nullable: false),
                    uploaded_by_id = table.Column<int>(type: "integer", nullable: false),
                    uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    retain_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_uav_service_videos", x => x.id);
                    table.ForeignKey(
                        name: "FK_uav_service_videos_uav_service_requests_request_id",
                        column: x => x.request_id,
                        principalTable: "uav_service_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_uav_service_videos_users_uploaded_by_id",
                        column: x => x.uploaded_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "uav_service_payments",
                columns: table => new
                {
                    quote_id = table.Column<int>(type: "integer", nullable: false),
                    amount_vnd = table.Column<long>(type: "bigint", nullable: false),
                    paid_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    evidence_json = table.Column<string>(type: "jsonb", nullable: false),
                    verified_by_id = table.Column<int>(type: "integer", nullable: false),
                    verified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_uav_service_payments", x => x.quote_id);
                    table.ForeignKey(
                        name: "FK_uav_service_payments_uav_service_quotes_quote_id",
                        column: x => x.quote_id,
                        principalTable: "uav_service_quotes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_uav_service_payments_users_verified_by_id",
                        column: x => x.verified_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_asset_history_actor_id",
                table: "asset_history",
                column: "actor_id");

            migrationBuilder.CreateIndex(
                name: "IX_asset_history_gateway_id_created_at",
                table: "asset_history",
                columns: new[] { "gateway_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_asset_history_sensor_node_id_created_at",
                table: "asset_history",
                columns: new[] { "sensor_node_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_asset_history_uav_id_created_at",
                table: "asset_history",
                columns: new[] { "uav_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_history_actor_id",
                table: "uav_service_history",
                column: "actor_id");

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_history_request_id",
                table: "uav_service_history",
                column: "request_id");

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_payments_verified_by_id",
                table: "uav_service_payments",
                column: "verified_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_quotes_accepted_by_id",
                table: "uav_service_quotes",
                column: "accepted_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_quotes_created_by_id",
                table: "uav_service_quotes",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_quotes_request_id_version",
                table: "uav_service_quotes",
                columns: new[] { "request_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_requests_covered_contract_id",
                table: "uav_service_requests",
                column: "covered_contract_id");

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_requests_farm_id",
                table: "uav_service_requests",
                column: "farm_id");

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_requests_gateway_id",
                table: "uav_service_requests",
                column: "gateway_id");

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_requests_mission_id",
                table: "uav_service_requests",
                column: "mission_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_requests_operator_id",
                table: "uav_service_requests",
                column: "operator_id");

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_requests_requested_by_id",
                table: "uav_service_requests",
                column: "requested_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_requests_scheduled_by_id",
                table: "uav_service_requests",
                column: "scheduled_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_requests_start_at_end_at",
                table: "uav_service_requests",
                columns: new[] { "start_at", "end_at" });

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_requests_uav_id",
                table: "uav_service_requests",
                column: "uav_id");

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_requests_zone_id",
                table: "uav_service_requests",
                column: "zone_id");

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_videos_request_id",
                table: "uav_service_videos",
                column: "request_id");

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_videos_storage_key",
                table: "uav_service_videos",
                column: "storage_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_videos_uploaded_by_id",
                table: "uav_service_videos",
                column: "uploaded_by_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "asset_history");

            migrationBuilder.DropTable(
                name: "uav_service_history");

            migrationBuilder.DropTable(
                name: "uav_service_payments");

            migrationBuilder.DropTable(
                name: "uav_service_videos");

            migrationBuilder.DropTable(
                name: "uav_service_quotes");

            migrationBuilder.DropTable(
                name: "uav_service_requests");

            migrationBuilder.DropColumn(
                name: "commissioned_at",
                table: "uavs");

            migrationBuilder.DropColumn(
                name: "manufacturer",
                table: "uavs");

            migrationBuilder.DropColumn(
                name: "serial_number",
                table: "uavs");

            migrationBuilder.DropColumn(
                name: "warranty_notes",
                table: "uavs");

            migrationBuilder.DropColumn(
                name: "warranty_until",
                table: "uavs");

            migrationBuilder.DropColumn(
                name: "commissioned_at",
                table: "sensor_nodes");

            migrationBuilder.DropColumn(
                name: "manufacturer",
                table: "sensor_nodes");

            migrationBuilder.DropColumn(
                name: "serial_number",
                table: "sensor_nodes");

            migrationBuilder.DropColumn(
                name: "warranty_notes",
                table: "sensor_nodes");

            migrationBuilder.DropColumn(
                name: "warranty_until",
                table: "sensor_nodes");

            migrationBuilder.DropColumn(
                name: "commissioned_at",
                table: "gateways");

            migrationBuilder.DropColumn(
                name: "manufacturer",
                table: "gateways");

            migrationBuilder.DropColumn(
                name: "serial_number",
                table: "gateways");

            migrationBuilder.DropColumn(
                name: "warranty_notes",
                table: "gateways");

            migrationBuilder.DropColumn(
                name: "warranty_until",
                table: "gateways");
        }
    }
}
