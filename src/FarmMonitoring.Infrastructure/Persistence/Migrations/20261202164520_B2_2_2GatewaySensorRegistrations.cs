using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B2_2_2GatewaySensorRegistrations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "gateway_sensor_registrations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UavGatewayId = table.Column<int>(type: "integer", nullable: false),
                    SensorGatewayId = table.Column<int>(type: "integer", nullable: false),
                    SensorNodeId = table.Column<int>(type: "integer", nullable: false),
                    RegisteredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RegisteredByUserId = table.Column<int>(type: "integer", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RevokedByUserId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gateway_sensor_registrations", x => x.Id);
                    table.CheckConstraint("ck_gateway_sensor_registration_distinct_gateways", "\"UavGatewayId\" <> \"SensorGatewayId\"");
                    table.ForeignKey(
                        name: "FK_gateway_sensor_registrations_gateways_SensorGatewayId",
                        column: x => x.SensorGatewayId,
                        principalTable: "gateways",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_gateway_sensor_registrations_gateways_UavGatewayId",
                        column: x => x.UavGatewayId,
                        principalTable: "gateways",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_gateway_sensor_registrations_sensor_nodes_SensorNodeId",
                        column: x => x.SensorNodeId,
                        principalTable: "sensor_nodes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_gateway_sensor_registrations_users_RegisteredByUserId",
                        column: x => x.RegisteredByUserId,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_gateway_sensor_registrations_users_RevokedByUserId",
                        column: x => x.RevokedByUserId,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_gateway_sensor_registrations_RegisteredByUserId",
                table: "gateway_sensor_registrations",
                column: "RegisteredByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_gateway_sensor_registrations_RevokedByUserId",
                table: "gateway_sensor_registrations",
                column: "RevokedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_gateway_sensor_registrations_SensorGatewayId_RevokedAt",
                table: "gateway_sensor_registrations",
                columns: new[] { "SensorGatewayId", "RevokedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_gateway_sensor_registrations_SensorNodeId_RevokedAt",
                table: "gateway_sensor_registrations",
                columns: new[] { "SensorNodeId", "RevokedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_gateway_sensor_registrations_UavGatewayId_RevokedAt_Id",
                table: "gateway_sensor_registrations",
                columns: new[] { "UavGatewayId", "RevokedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_gateway_sensor_registrations_UavGatewayId_SensorGatewayId",
                table: "gateway_sensor_registrations",
                columns: new[] { "UavGatewayId", "SensorGatewayId" },
                unique: true,
                filter: "\"RevokedAt\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "gateway_sensor_registrations");
        }
    }
}
