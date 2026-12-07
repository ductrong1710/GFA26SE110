using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SecureSensorProvisioning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "sensor_provisioning_receipts",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    configuration_id = table.Column<int>(type: "integer", nullable: false),
                    gateway_id = table.Column<int>(type: "integer", nullable: false),
                    sensor_gateway_id = table.Column<int>(type: "integer", nullable: false),
                    sensor_node_id = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    payload_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    error_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    acknowledged_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sensor_provisioning_receipts", x => x.id);
                    table.CheckConstraint("ck_provisioning_receipt_status", "version > 0 AND ((status = 'APPLIED' AND error_code = '') OR (status = 'ERROR' AND error_code <> ''))");
                    table.ForeignKey(
                        name: "FK_sensor_provisioning_receipts_gateways_gateway_id",
                        column: x => x.gateway_id,
                        principalTable: "gateways",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_sensor_provisioning_receipts_gateways_sensor_gateway_id",
                        column: x => x.sensor_gateway_id,
                        principalTable: "gateways",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_sensor_provisioning_receipts_sensor_configuration_revisions~",
                        column: x => x.configuration_id,
                        principalTable: "sensor_configuration_revisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_sensor_provisioning_receipts_sensor_nodes_sensor_node_id",
                        column: x => x.sensor_node_id,
                        principalTable: "sensor_nodes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_sensor_provisioning_receipts_configuration_id_gateway_id_st~",
                table: "sensor_provisioning_receipts",
                columns: new[] { "configuration_id", "gateway_id", "status", "error_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_sensor_provisioning_receipts_gateway_id",
                table: "sensor_provisioning_receipts",
                column: "gateway_id");

            migrationBuilder.CreateIndex(
                name: "IX_sensor_provisioning_receipts_sensor_gateway_id",
                table: "sensor_provisioning_receipts",
                column: "sensor_gateway_id");

            migrationBuilder.CreateIndex(
                name: "IX_sensor_provisioning_receipts_sensor_node_id",
                table: "sensor_provisioning_receipts",
                column: "sensor_node_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "sensor_provisioning_receipts");
        }
    }
}
