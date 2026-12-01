using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CropConversion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "crop_conversions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RentalZoneId = table.Column<int>(type: "integer", nullable: false),
                    ZoneId = table.Column<int>(type: "integer", nullable: false),
                    ConsultationId = table.Column<int>(type: "integer", nullable: false),
                    OwnerId = table.Column<int>(type: "integer", nullable: false),
                    PreviousCrop = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    RequestedCrop = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    RequestedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_crop_conversions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_crop_conversions_consultations_ConsultationId",
                        column: x => x.ConsultationId,
                        principalTable: "consultations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_crop_conversions_electronic_rental_zones_RentalZoneId",
                        column: x => x.RentalZoneId,
                        principalTable: "electronic_rental_zones",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_crop_conversions_users_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_crop_conversions_zones_ZoneId",
                        column: x => x.ZoneId,
                        principalTable: "zones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "crop_flex_allocations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ConversionId = table.Column<int>(type: "integer", nullable: false),
                    QuoteVersion = table.Column<int>(type: "integer", nullable: false),
                    AmountVnd = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SettledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_crop_flex_allocations", x => x.Id);
                    table.CheckConstraint("ck_crop_flex_allocation_amount_version", " \"AmountVnd\" > 0 AND \"QuoteVersion\" > 0 ");
                    table.ForeignKey(
                        name: "FK_crop_flex_allocations_crop_conversions_ConversionId",
                        column: x => x.ConversionId,
                        principalTable: "crop_conversions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversions_ConsultationId",
                table: "crop_conversions",
                column: "ConsultationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversions_OwnerId",
                table: "crop_conversions",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversions_RentalZoneId",
                table: "crop_conversions",
                column: "RentalZoneId");

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversions_ZoneId",
                table: "crop_conversions",
                column: "ZoneId",
                unique: true,
                filter: " \"Status\" NOT IN ('Completed', 'Cancelled') ");

            migrationBuilder.CreateIndex(
                name: "IX_crop_flex_allocations_ConversionId",
                table: "crop_flex_allocations",
                column: "ConversionId",
                unique: true,
                filter: " \"Status\" IN ('Held', 'Consumed') ");

            migrationBuilder.CreateIndex(
                name: "IX_crop_flex_allocations_ConversionId_QuoteVersion",
                table: "crop_flex_allocations",
                columns: new[] { "ConversionId", "QuoteVersion" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "crop_flex_allocations");

            migrationBuilder.DropTable(
                name: "crop_conversions");
        }
    }
}
