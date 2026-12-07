using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DynamicSensorConfiguration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "sensor_configuration_revisions",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    job_id = table.Column<int>(type: "integer", nullable: false),
                    sensor_gateway_setup_id = table.Column<int>(type: "integer", nullable: false),
                    sensor_node_id = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    payload_json = table.Column<string>(type: "jsonb", nullable: false),
                    payload_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    saved_by_user_id = table.Column<int>(type: "integer", nullable: false),
                    saved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sensor_configuration_revisions", x => x.id);
                    table.CheckConstraint("ck_sensor_configuration_version", "version > 0");
                    table.ForeignKey(
                        name: "FK_sensor_configuration_revisions_installation_device_setups_s~",
                        column: x => x.sensor_gateway_setup_id,
                        principalTable: "installation_device_setups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_sensor_configuration_revisions_installation_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "installation_jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_sensor_configuration_revisions_sensor_nodes_sensor_node_id",
                        column: x => x.sensor_node_id,
                        principalTable: "sensor_nodes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_sensor_configuration_revisions_users_saved_by_user_id",
                        column: x => x.saved_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_sensor_configuration_revisions_job_id_sensor_gateway_setup_~",
                table: "sensor_configuration_revisions",
                columns: new[] { "job_id", "sensor_gateway_setup_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_sensor_configuration_revisions_saved_by_user_id",
                table: "sensor_configuration_revisions",
                column: "saved_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_sensor_configuration_revisions_sensor_gateway_setup_id",
                table: "sensor_configuration_revisions",
                column: "sensor_gateway_setup_id");

            migrationBuilder.CreateIndex(
                name: "IX_sensor_configuration_revisions_sensor_node_id",
                table: "sensor_configuration_revisions",
                column: "sensor_node_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "sensor_configuration_revisions");
        }
    }
}
