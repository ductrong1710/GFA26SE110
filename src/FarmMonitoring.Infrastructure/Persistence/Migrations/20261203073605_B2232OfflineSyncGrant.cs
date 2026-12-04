using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B2232OfflineSyncGrant : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "collection_elapsed_ms",
                table: "sensor_readings",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "offline_grant_id",
                table: "sensor_readings",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "time_proof_hash",
                table: "sensor_readings",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "time_uncertainty_ms",
                table: "sensor_readings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "time_verification_status",
                table: "sensor_readings",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "offline_collection_grants",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gateway_id = table.Column<int>(type: "integer", nullable: false),
                    mission_id = table.Column<int>(type: "integer", nullable: false),
                    farm_id = table.Column<int>(type: "integer", nullable: false),
                    boot_session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    time_anchor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    anchor_server_received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    anchor_server_sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    anchor_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    plan_revision = table.Column<int>(type: "integer", nullable: false),
                    launch_session = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    scope_json = table.Column<string>(type: "text", nullable: false),
                    scope_revocations_json = table.Column<string>(type: "text", nullable: false),
                    key_nonce = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offline_collection_grants", x => x.id);
                    table.CheckConstraint("ck_offline_grants_plan_revision", "plan_revision >= 0");
                    table.CheckConstraint("ck_offline_grants_time", "issued_at <= expires_at AND anchor_utc <= issued_at");
                    table.ForeignKey(
                        name: "FK_offline_collection_grants_gateways_gateway_id",
                        column: x => x.gateway_id,
                        principalTable: "gateways",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_offline_collection_grants_missions_mission_id",
                        column: x => x.mission_id,
                        principalTable: "missions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_sensor_readings_offline_grant_id_collection_elapsed_ms",
                table: "sensor_readings",
                columns: new[] { "offline_grant_id", "collection_elapsed_ms" });

            migrationBuilder.CreateIndex(
                name: "IX_offline_collection_grants_expires_at",
                table: "offline_collection_grants",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "IX_offline_collection_grants_gateway_id_boot_session_id_missio~",
                table: "offline_collection_grants",
                columns: new[] { "gateway_id", "boot_session_id", "mission_id", "time_anchor_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_offline_collection_grants_mission_id_issued_at",
                table: "offline_collection_grants",
                columns: new[] { "mission_id", "issued_at" });

            migrationBuilder.AddForeignKey(
                name: "FK_sensor_readings_offline_collection_grants_offline_grant_id",
                table: "sensor_readings",
                column: "offline_grant_id",
                principalTable: "offline_collection_grants",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_sensor_readings_offline_collection_grants_offline_grant_id",
                table: "sensor_readings");

            migrationBuilder.DropTable(
                name: "offline_collection_grants");

            migrationBuilder.DropIndex(
                name: "IX_sensor_readings_offline_grant_id_collection_elapsed_ms",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "collection_elapsed_ms",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "offline_grant_id",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "time_proof_hash",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "time_uncertainty_ms",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "time_verification_status",
                table: "sensor_readings");
        }
    }
}
