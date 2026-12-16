using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InstallationGroundTests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "installation_ground_test_sessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ExecutionId = table.Column<Guid>(type: "uuid", nullable: false),
                    RetryOf = table.Column<Guid>(type: "uuid", nullable: true),
                    JobId = table.Column<int>(type: "integer", nullable: false),
                    TripId = table.Column<int>(type: "integer", nullable: false),
                    GatewayId = table.Column<int>(type: "integer", nullable: false),
                    TechnicianId = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    SnapshotJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CollectionEndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    SealedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    State = table.Column<string>(type: "text", nullable: false),
                    Reason = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_installation_ground_test_sessions", x => x.Id);
                    table.CheckConstraint("ck_ground_duration", "\"ExpiresAt\" > \"CreatedAt\"");
                    table.CheckConstraint("ck_ground_state", " \"State\" IN ('PREPARED','RUNNING','SYNCING','VERIFIED','FAILED','EXPIRED','CANCELLED','INVALIDATED') ");
                    table.ForeignKey(
                        name: "FK_installation_ground_test_sessions_gateways_GatewayId",
                        column: x => x.GatewayId,
                        principalTable: "gateways",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_ground_test_sessions_installation_ground_test_~",
                        column: x => x.RetryOf,
                        principalTable: "installation_ground_test_sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_ground_test_sessions_installation_jobs_JobId",
                        column: x => x.JobId,
                        principalTable: "installation_jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_ground_test_sessions_installation_trips_TripId",
                        column: x => x.TripId,
                        principalTable: "installation_trips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "installation_ground_test_batches",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<string>(type: "text", nullable: false),
                    PayloadHash = table.Column<string>(type: "text", nullable: false),
                    ReceiptJson = table.Column<string>(type: "jsonb", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_installation_ground_test_batches", x => x.Id);
                    table.UniqueConstraint("AK_installation_ground_test_batches_SessionId_RequestId", x => new { x.SessionId, x.RequestId });
                    table.ForeignKey(
                        name: "FK_installation_ground_test_batches_installation_ground_test_s~",
                        column: x => x.SessionId,
                        principalTable: "installation_ground_test_sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "installation_ground_test_records",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    RegistrationId = table.Column<int>(type: "integer", nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    SampleKey = table.Column<string>(type: "text", nullable: false),
                    PayloadHash = table.Column<string>(type: "text", nullable: false),
                    PayloadJson = table.Column<string>(type: "jsonb", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_installation_ground_test_records", x => x.Id);
                    table.CheckConstraint("ck_ground_sequence", " \"Sequence\" BETWEEN 1 AND 4294967295 ");
                    table.ForeignKey(
                        name: "FK_installation_ground_test_records_gateway_sensor_registratio~",
                        column: x => x.RegistrationId,
                        principalTable: "gateway_sensor_registrations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_ground_test_records_installation_ground_test_b~",
                        columns: x => new { x.SessionId, x.RequestId },
                        principalTable: "installation_ground_test_batches",
                        principalColumns: new[] { "SessionId", "RequestId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_installation_ground_test_records_RegistrationId_Sequence",
                table: "installation_ground_test_records",
                columns: new[] { "RegistrationId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_installation_ground_test_records_SampleKey",
                table: "installation_ground_test_records",
                column: "SampleKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_installation_ground_test_records_SessionId_RequestId",
                table: "installation_ground_test_records",
                columns: new[] { "SessionId", "RequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_installation_ground_test_sessions_ExecutionId",
                table: "installation_ground_test_sessions",
                column: "ExecutionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_installation_ground_test_sessions_GatewayId",
                table: "installation_ground_test_sessions",
                column: "GatewayId",
                unique: true,
                filter: " \"State\" IN ('PREPARED','RUNNING','SYNCING') ");

            migrationBuilder.CreateIndex(
                name: "IX_installation_ground_test_sessions_JobId_CreatedAt",
                table: "installation_ground_test_sessions",
                columns: new[] { "JobId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_installation_ground_test_sessions_RetryOf",
                table: "installation_ground_test_sessions",
                column: "RetryOf");

            migrationBuilder.CreateIndex(
                name: "IX_installation_ground_test_sessions_TripId",
                table: "installation_ground_test_sessions",
                column: "TripId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "installation_ground_test_records");

            migrationBuilder.DropTable(
                name: "installation_ground_test_batches");

            migrationBuilder.DropTable(
                name: "installation_ground_test_sessions");
        }
    }
}
