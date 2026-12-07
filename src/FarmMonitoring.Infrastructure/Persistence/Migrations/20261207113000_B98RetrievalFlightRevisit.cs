using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B98RetrievalFlightRevisit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_installation_trips_RentalRetrievalId",
                table: "installation_trips");

            migrationBuilder.AddColumn<int>(
                name: "ActiveTripId",
                table: "rental_zone_retrievals",
                type: "integer",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE rental_zone_retrievals AS work SET "ActiveTripId" = trip."Id"
                FROM installation_trips AS trip WHERE trip."RentalRetrievalId" = work."Id";
                """);

            migrationBuilder.CreateIndex(
                name: "IX_rental_zone_retrievals_ActiveTripId",
                table: "rental_zone_retrievals",
                column: "ActiveTripId");

            migrationBuilder.CreateIndex(
                name: "IX_installation_trips_RentalRetrievalId_Number",
                table: "installation_trips",
                columns: new[] { "RentalRetrievalId", "Number" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_rental_zone_retrievals_installation_trips_ActiveTripId",
                table: "rental_zone_retrievals",
                column: "ActiveTripId",
                principalTable: "installation_trips",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM installation_trips WHERE "RentalRetrievalId" IS NOT NULL AND "Number" > 1) THEN
                        RAISE EXCEPTION 'B9.8 repeat visit history cannot be represented by the previous schema';
                    END IF;
                END
                $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_rental_zone_retrievals_installation_trips_ActiveTripId",
                table: "rental_zone_retrievals");

            migrationBuilder.DropIndex(
                name: "IX_rental_zone_retrievals_ActiveTripId",
                table: "rental_zone_retrievals");

            migrationBuilder.DropIndex(
                name: "IX_installation_trips_RentalRetrievalId_Number",
                table: "installation_trips");

            migrationBuilder.DropColumn(
                name: "ActiveTripId",
                table: "rental_zone_retrievals");

            migrationBuilder.CreateIndex(
                name: "IX_installation_trips_RentalRetrievalId",
                table: "installation_trips",
                column: "RentalRetrievalId",
                unique: true);
        }
    }
}
