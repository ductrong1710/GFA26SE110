using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeviceMediaUploads : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "uploaded_by_id",
                table: "uav_service_videos",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "uploaded_by_gateway_id",
                table: "uav_service_videos",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "device_media_uploads",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    gateway_id = table.Column<int>(type: "integer", nullable: false),
                    mission_id = table.Column<int>(type: "integer", nullable: false),
                    service_id = table.Column<int>(type: "integer", nullable: false),
                    plan_revision = table.Column<int>(type: "integer", nullable: false),
                    client_media_id = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    manifest_json = table.Column<string>(type: "text", nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    total_bytes = table.Column<long>(type: "bigint", nullable: false),
                    uploaded_bytes = table.Column<long>(type: "bigint", nullable: false),
                    video_id = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_device_media_uploads", x => x.id);
                    table.ForeignKey(
                        name: "FK_device_media_uploads_gateways_gateway_id",
                        column: x => x.gateway_id,
                        principalTable: "gateways",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_device_media_uploads_missions_mission_id",
                        column: x => x.mission_id,
                        principalTable: "missions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_device_media_uploads_uav_service_requests_service_id",
                        column: x => x.service_id,
                        principalTable: "uav_service_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_device_media_uploads_uav_service_videos_video_id",
                        column: x => x.video_id,
                        principalTable: "uav_service_videos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "device_media_chunks",
                columns: table => new
                {
                    upload_id = table.Column<int>(type: "integer", nullable: false),
                    offset = table.Column<long>(type: "bigint", nullable: false),
                    content = table.Column<byte[]>(type: "bytea", nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_device_media_chunks", x => new { x.upload_id, x.offset });
                    table.ForeignKey(
                        name: "FK_device_media_chunks_device_media_uploads_upload_id",
                        column: x => x.upload_id,
                        principalTable: "device_media_uploads",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_uav_service_videos_uploaded_by_gateway_id",
                table: "uav_service_videos",
                column: "uploaded_by_gateway_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_video_upload_actor",
                table: "uav_service_videos",
                sql: "(uploaded_by_id IS NOT NULL) <> (uploaded_by_gateway_id IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_device_media_uploads_gateway_id_mission_id_client_media_id",
                table: "device_media_uploads",
                columns: new[] { "gateway_id", "mission_id", "client_media_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_device_media_uploads_mission_id",
                table: "device_media_uploads",
                column: "mission_id");

            migrationBuilder.CreateIndex(
                name: "IX_device_media_uploads_service_id",
                table: "device_media_uploads",
                column: "service_id");

            migrationBuilder.CreateIndex(
                name: "IX_device_media_uploads_video_id",
                table: "device_media_uploads",
                column: "video_id",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_uav_service_videos_gateways_uploaded_by_gateway_id",
                table: "uav_service_videos",
                column: "uploaded_by_gateway_id",
                principalTable: "gateways",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DO $$ BEGIN IF EXISTS (SELECT 1 FROM uav_service_videos WHERE uploaded_by_gateway_id IS NOT NULL) THEN RAISE EXCEPTION 'Reconcile device-authored videos before downgrading; no human actor can be invented.'; END IF; END $$;");
            migrationBuilder.DropForeignKey(
                name: "FK_uav_service_videos_gateways_uploaded_by_gateway_id",
                table: "uav_service_videos");

            migrationBuilder.DropTable(
                name: "device_media_chunks");

            migrationBuilder.DropTable(
                name: "device_media_uploads");

            migrationBuilder.DropIndex(
                name: "IX_uav_service_videos_uploaded_by_gateway_id",
                table: "uav_service_videos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_video_upload_actor",
                table: "uav_service_videos");

            migrationBuilder.DropColumn(
                name: "uploaded_by_gateway_id",
                table: "uav_service_videos");

            migrationBuilder.AlterColumn<int>(
                name: "uploaded_by_id",
                table: "uav_service_videos",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
