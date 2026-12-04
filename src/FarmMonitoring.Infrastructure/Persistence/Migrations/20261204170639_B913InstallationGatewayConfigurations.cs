using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B913InstallationGatewayConfigurations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_installation_setup_identity",
                table: "installation_device_setups");

            migrationBuilder.CreateTable(
                name: "installation_gateway_configurations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    JobId = table.Column<int>(type: "integer", nullable: false),
                    RegistrationId = table.Column<int>(type: "integer", nullable: false),
                    SensorGatewaySetupId = table.Column<int>(type: "integer", nullable: false),
                    UavGatewaySetupId = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    PayloadJson = table.Column<string>(type: "jsonb", nullable: false),
                    PayloadHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SavedByUserId = table.Column<int>(type: "integer", nullable: false),
                    SavedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SupersededAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UavGatewayAcknowledgedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    SensorGatewayAcknowledgedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_installation_gateway_configurations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_installation_gateway_configurations_gateway_sensor_registra~",
                        column: x => x.RegistrationId,
                        principalTable: "gateway_sensor_registrations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_gateway_configurations_installation_device_set~",
                        column: x => x.SensorGatewaySetupId,
                        principalTable: "installation_device_setups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_gateway_configurations_installation_device_se~1",
                        column: x => x.UavGatewaySetupId,
                        principalTable: "installation_device_setups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_gateway_configurations_installation_jobs_JobId",
                        column: x => x.JobId,
                        principalTable: "installation_jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_gateway_configurations_users_SavedByUserId",
                        column: x => x.SavedByUserId,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_installation_setup_identity",
                table: "installation_device_setups",
                sql: "num_nonnulls(\"SensorNodeId\", \"GatewayId\", \"UavId\") = 1 OR (\"EquipmentScope\" = 'ZONE' AND NOT \"FunctionalCheck\" AND num_nonnulls(\"SensorNodeId\", \"GatewayId\", \"UavId\") = 0)");

            migrationBuilder.CreateIndex(
                name: "IX_installation_gateway_configurations_JobId_RegistrationId",
                table: "installation_gateway_configurations",
                columns: new[] { "JobId", "RegistrationId" },
                unique: true,
                filter: "\"SupersededAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_installation_gateway_configurations_JobId_SensorGatewaySetu~",
                table: "installation_gateway_configurations",
                columns: new[] { "JobId", "SensorGatewaySetupId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_installation_gateway_configurations_RegistrationId",
                table: "installation_gateway_configurations",
                column: "RegistrationId");

            migrationBuilder.CreateIndex(
                name: "IX_installation_gateway_configurations_SavedByUserId",
                table: "installation_gateway_configurations",
                column: "SavedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_installation_gateway_configurations_SensorGatewaySetupId",
                table: "installation_gateway_configurations",
                column: "SensorGatewaySetupId");

            migrationBuilder.CreateIndex(
                name: "IX_installation_gateway_configurations_UavGatewaySetupId",
                table: "installation_gateway_configurations",
                column: "UavGatewaySetupId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "installation_gateway_configurations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_installation_setup_identity",
                table: "installation_device_setups");

            migrationBuilder.AddCheckConstraint(
                name: "ck_installation_setup_identity",
                table: "installation_device_setups",
                sql: "num_nonnulls(\"SensorNodeId\", \"GatewayId\", \"UavId\") = 1");
        }
    }
}
