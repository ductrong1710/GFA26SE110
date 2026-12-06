using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B98RentalZoneRetrieval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "rental_retrieval_id",
                table: "missions",
                type: "integer",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "JobId",
                table: "installation_trips",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "RentalRetrievalId",
                table: "installation_trips",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "rental_zone_retrievals",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RentalId = table.Column<int>(type: "integer", nullable: false),
                    FarmId = table.Column<int>(type: "integer", nullable: false),
                    OwnerId = table.Column<int>(type: "integer", nullable: false),
                    CreatedById = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AppointmentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    TripStartAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    TripEndAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    FollowUp = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_zone_retrievals", x => x.Id);
                    table.CheckConstraint("ck_retrieval_schedule", "\"TripStartAt\" <= \"AppointmentAt\" AND \"AppointmentAt\" < \"TripEndAt\"");
                    table.ForeignKey(
                        name: "FK_rental_zone_retrievals_electronic_rentals_RentalId",
                        column: x => x.RentalId,
                        principalTable: "electronic_rentals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_zone_retrievals_farms_FarmId",
                        column: x => x.FarmId,
                        principalTable: "farms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_zone_retrievals_users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_zone_retrievals_users_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rental_retrieval_events",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RetrievalId = table.Column<int>(type: "integer", nullable: false),
                    ActorId = table.Column<int>(type: "integer", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    Action = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PayloadJson = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_retrieval_events", x => x.Id);
                    table.ForeignKey(
                        name: "FK_rental_retrieval_events_rental_zone_retrievals_RetrievalId",
                        column: x => x.RetrievalId,
                        principalTable: "rental_zone_retrievals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_retrieval_events_users_ActorId",
                        column: x => x.ActorId,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rental_retrieval_items",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RetrievalId = table.Column<int>(type: "integer", nullable: false),
                    SetupId = table.Column<int>(type: "integer", nullable: false),
                    ZoneId = table.Column<int>(type: "integer", nullable: true),
                    Open = table.Column<bool>(type: "boolean", nullable: false),
                    Outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ImagesJson = table.Column<string>(type: "jsonb", nullable: true),
                    RemovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Inspection = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    InspectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    StockMovementId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_retrieval_items", x => x.Id);
                    table.ForeignKey(
                        name: "FK_rental_retrieval_items_installation_device_setups_SetupId",
                        column: x => x.SetupId,
                        principalTable: "installation_device_setups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_retrieval_items_rental_zone_retrievals_RetrievalId",
                        column: x => x.RetrievalId,
                        principalTable: "rental_zone_retrievals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_retrieval_items_stock_movements_StockMovementId",
                        column: x => x.StockMovementId,
                        principalTable: "stock_movements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_retrieval_items_zones_ZoneId",
                        column: x => x.ZoneId,
                        principalTable: "zones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_missions_rental_retrieval_id",
                table: "missions",
                column: "rental_retrieval_id");

            migrationBuilder.CreateIndex(
                name: "IX_installation_trips_RentalRetrievalId",
                table: "installation_trips",
                column: "RentalRetrievalId",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_installation_trip_source",
                table: "installation_trips",
                sql: "num_nonnulls(\"JobId\", \"RentalRetrievalId\") = 1");

            migrationBuilder.CreateIndex(
                name: "IX_rental_retrieval_events_ActorId",
                table: "rental_retrieval_events",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_retrieval_events_RetrievalId_Revision",
                table: "rental_retrieval_events",
                columns: new[] { "RetrievalId", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_rental_retrieval_items_RetrievalId_SetupId",
                table: "rental_retrieval_items",
                columns: new[] { "RetrievalId", "SetupId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_rental_retrieval_items_SetupId",
                table: "rental_retrieval_items",
                column: "SetupId",
                unique: true,
                filter: "\"Open\"");

            migrationBuilder.CreateIndex(
                name: "IX_rental_retrieval_items_StockMovementId",
                table: "rental_retrieval_items",
                column: "StockMovementId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_rental_retrieval_items_ZoneId",
                table: "rental_retrieval_items",
                column: "ZoneId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_zone_retrievals_CreatedById",
                table: "rental_zone_retrievals",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_rental_zone_retrievals_FarmId",
                table: "rental_zone_retrievals",
                column: "FarmId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_zone_retrievals_OwnerId",
                table: "rental_zone_retrievals",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_zone_retrievals_RentalId_Status",
                table: "rental_zone_retrievals",
                columns: new[] { "RentalId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_rental_zone_retrievals_Status_AppointmentAt",
                table: "rental_zone_retrievals",
                columns: new[] { "Status", "AppointmentAt" });

            migrationBuilder.AddForeignKey(
                name: "FK_installation_trips_rental_zone_retrievals_RentalRetrievalId",
                table: "installation_trips",
                column: "RentalRetrievalId",
                principalTable: "rental_zone_retrievals",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_missions_rental_zone_retrievals_rental_retrieval_id",
                table: "missions",
                column: "rental_retrieval_id",
                principalTable: "rental_zone_retrievals",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM rental_zone_retrievals) THEN
                        RAISE EXCEPTION 'B9.8 retrieval history cannot be represented by the previous schema';
                    END IF;
                END
                $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_installation_trips_rental_zone_retrievals_RentalRetrievalId",
                table: "installation_trips");

            migrationBuilder.DropForeignKey(
                name: "FK_missions_rental_zone_retrievals_rental_retrieval_id",
                table: "missions");

            migrationBuilder.DropTable(
                name: "rental_retrieval_events");

            migrationBuilder.DropTable(
                name: "rental_retrieval_items");

            migrationBuilder.DropTable(
                name: "rental_zone_retrievals");

            migrationBuilder.DropIndex(
                name: "IX_missions_rental_retrieval_id",
                table: "missions");

            migrationBuilder.DropIndex(
                name: "IX_installation_trips_RentalRetrievalId",
                table: "installation_trips");

            migrationBuilder.DropCheckConstraint(
                name: "ck_installation_trip_source",
                table: "installation_trips");

            migrationBuilder.DropColumn(
                name: "rental_retrieval_id",
                table: "missions");

            migrationBuilder.DropColumn(
                name: "RentalRetrievalId",
                table: "installation_trips");

            migrationBuilder.AlterColumn<int>(
                name: "JobId",
                table: "installation_trips",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
