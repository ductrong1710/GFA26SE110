using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InstallationFieldWork : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TripId",
                table: "installation_stock_reports",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "FieldComplete",
                table: "installation_reports",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FieldSnapshotJson",
                table: "installation_reports",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FieldTripId",
                table: "installation_reports",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ProposedReturnVisitAt",
                table: "installation_reports",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "installation_trips",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    JobId = table.Column<int>(type: "integer", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    TechnicianId = table.Column<int>(type: "integer", nullable: false),
                    PlanJson = table.Column<string>(type: "jsonb", nullable: false),
                    DepartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ArrivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    InstallationStartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    InstallationCompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReturnStartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReturnedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ArrivalImagesJson = table.Column<string>(type: "jsonb", nullable: true),
                    ReportDraftJson = table.Column<string>(type: "jsonb", nullable: true),
                    OverrunNotified = table.Column<bool>(type: "boolean", nullable: false),
                    SupplementDelayNotified = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_installation_trips", x => x.Id);
                    table.ForeignKey(
                        name: "FK_installation_trips_installation_jobs_JobId",
                        column: x => x.JobId,
                        principalTable: "installation_jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_trips_users_TechnicianId",
                        column: x => x.TechnicianId,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "installation_device_faults",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TripId = table.Column<int>(type: "integer", nullable: false),
                    StockSerialId = table.Column<int>(type: "integer", nullable: false),
                    ReplacementStockSerialId = table.Column<int>(type: "integer", nullable: true),
                    ProposalLineId = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    ImagesJson = table.Column<string>(type: "jsonb", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SupplementRequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    SupplementReservedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_installation_device_faults", x => x.Id);
                    table.ForeignKey(
                        name: "FK_installation_device_faults_installation_stock_serials_Repla~",
                        column: x => x.ReplacementStockSerialId,
                        principalTable: "installation_stock_serials",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_device_faults_installation_stock_serials_Stock~",
                        column: x => x.StockSerialId,
                        principalTable: "installation_stock_serials",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_device_faults_installation_trips_TripId",
                        column: x => x.TripId,
                        principalTable: "installation_trips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_device_faults_proposal_lines_ProposalLineId",
                        column: x => x.ProposalLineId,
                        principalTable: "proposal_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "installation_device_setups",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    StockSerialId = table.Column<int>(type: "integer", nullable: false),
                    TripId = table.Column<int>(type: "integer", nullable: false),
                    ZoneId = table.Column<int>(type: "integer", nullable: false),
                    SensorNodeId = table.Column<int>(type: "integer", nullable: true),
                    GatewayId = table.Column<int>(type: "integer", nullable: true),
                    UavId = table.Column<int>(type: "integer", nullable: true),
                    Latitude = table.Column<decimal>(type: "numeric(10,7)", precision: 10, scale: 7, nullable: false),
                    Longitude = table.Column<decimal>(type: "numeric(10,7)", precision: 10, scale: 7, nullable: false),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    FunctionalCheck = table.Column<bool>(type: "boolean", nullable: false),
                    ConfiguredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReleasedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_installation_device_setups", x => x.Id);
                    table.CheckConstraint("ck_installation_setup_identity", "num_nonnulls(\"SensorNodeId\", \"GatewayId\", \"UavId\") = 1");
                    table.ForeignKey(
                        name: "FK_installation_device_setups_gateways_GatewayId",
                        column: x => x.GatewayId,
                        principalTable: "gateways",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_device_setups_installation_stock_serials_Stock~",
                        column: x => x.StockSerialId,
                        principalTable: "installation_stock_serials",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_device_setups_installation_trips_TripId",
                        column: x => x.TripId,
                        principalTable: "installation_trips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_device_setups_sensor_nodes_SensorNodeId",
                        column: x => x.SensorNodeId,
                        principalTable: "sensor_nodes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_device_setups_uavs_UavId",
                        column: x => x.UavId,
                        principalTable: "uavs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_device_setups_zones_ZoneId",
                        column: x => x.ZoneId,
                        principalTable: "zones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "installation_channel_bindings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SetupId = table.Column<int>(type: "integer", nullable: false),
                    SensorChannelId = table.Column<int>(type: "integer", nullable: false),
                    ReleasedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_installation_channel_bindings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_installation_channel_bindings_installation_device_setups_Se~",
                        column: x => x.SetupId,
                        principalTable: "installation_device_setups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_channel_bindings_sensor_channels_SensorChannel~",
                        column: x => x.SensorChannelId,
                        principalTable: "sensor_channels",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_installation_stock_reports_TripId",
                table: "installation_stock_reports",
                column: "TripId");

            migrationBuilder.CreateIndex(
                name: "IX_installation_reports_FieldTripId",
                table: "installation_reports",
                column: "FieldTripId");

            migrationBuilder.CreateIndex(
                name: "IX_installation_channel_bindings_SensorChannelId",
                table: "installation_channel_bindings",
                column: "SensorChannelId",
                unique: true,
                filter: "\"ReleasedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_installation_channel_bindings_SetupId",
                table: "installation_channel_bindings",
                column: "SetupId");

            migrationBuilder.CreateIndex(
                name: "IX_installation_device_faults_ProposalLineId",
                table: "installation_device_faults",
                column: "ProposalLineId");

            migrationBuilder.CreateIndex(
                name: "IX_installation_device_faults_ReplacementStockSerialId",
                table: "installation_device_faults",
                column: "ReplacementStockSerialId");

            migrationBuilder.CreateIndex(
                name: "IX_installation_device_faults_StockSerialId",
                table: "installation_device_faults",
                column: "StockSerialId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_installation_device_faults_TripId",
                table: "installation_device_faults",
                column: "TripId");

            migrationBuilder.CreateIndex(
                name: "IX_installation_device_setups_GatewayId",
                table: "installation_device_setups",
                column: "GatewayId",
                unique: true,
                filter: "\"ReleasedAt\" IS NULL AND \"GatewayId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_installation_device_setups_SensorNodeId",
                table: "installation_device_setups",
                column: "SensorNodeId");

            migrationBuilder.CreateIndex(
                name: "IX_installation_device_setups_StockSerialId",
                table: "installation_device_setups",
                column: "StockSerialId",
                unique: true,
                filter: "\"ReleasedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_installation_device_setups_TripId",
                table: "installation_device_setups",
                column: "TripId");

            migrationBuilder.CreateIndex(
                name: "IX_installation_device_setups_UavId",
                table: "installation_device_setups",
                column: "UavId",
                unique: true,
                filter: "\"ReleasedAt\" IS NULL AND \"UavId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_installation_device_setups_ZoneId",
                table: "installation_device_setups",
                column: "ZoneId");

            migrationBuilder.CreateIndex(
                name: "IX_installation_trips_JobId",
                table: "installation_trips",
                column: "JobId",
                unique: true,
                filter: "\"ReturnedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_installation_trips_JobId_Number",
                table: "installation_trips",
                columns: new[] { "JobId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_installation_trips_TechnicianId",
                table: "installation_trips",
                column: "TechnicianId",
                unique: true,
                filter: "\"DepartedAt\" IS NOT NULL AND \"ReturnedAt\" IS NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_installation_reports_installation_trips_FieldTripId",
                table: "installation_reports",
                column: "FieldTripId",
                principalTable: "installation_trips",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_installation_stock_reports_installation_trips_TripId",
                table: "installation_stock_reports",
                column: "TripId",
                principalTable: "installation_trips",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_installation_reports_installation_trips_FieldTripId",
                table: "installation_reports");

            migrationBuilder.DropForeignKey(
                name: "FK_installation_stock_reports_installation_trips_TripId",
                table: "installation_stock_reports");

            migrationBuilder.DropTable(
                name: "installation_channel_bindings");

            migrationBuilder.DropTable(
                name: "installation_device_faults");

            migrationBuilder.DropTable(
                name: "installation_device_setups");

            migrationBuilder.DropTable(
                name: "installation_trips");

            migrationBuilder.DropIndex(
                name: "IX_installation_stock_reports_TripId",
                table: "installation_stock_reports");

            migrationBuilder.DropIndex(
                name: "IX_installation_reports_FieldTripId",
                table: "installation_reports");

            migrationBuilder.DropColumn(
                name: "TripId",
                table: "installation_stock_reports");

            migrationBuilder.DropColumn(
                name: "FieldComplete",
                table: "installation_reports");

            migrationBuilder.DropColumn(
                name: "FieldSnapshotJson",
                table: "installation_reports");

            migrationBuilder.DropColumn(
                name: "FieldTripId",
                table: "installation_reports");

            migrationBuilder.DropColumn(
                name: "ProposedReturnVisitAt",
                table: "installation_reports");
        }
    }
}
