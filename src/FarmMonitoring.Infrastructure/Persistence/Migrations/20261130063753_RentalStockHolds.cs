using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RentalStockHolds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "rental_stock_holds",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    device_proposal_id = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    release_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_stock_holds", x => x.id);
                    table.CheckConstraint("ck_rental_stock_hold_status", "status IN ('Temporary', 'Confirmed', 'Released')");
                    table.ForeignKey(
                        name: "FK_rental_stock_holds_device_proposals_device_proposal_id",
                        column: x => x.device_proposal_id,
                        principalTable: "device_proposals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rental_stock_hold_lines",
                columns: table => new
                {
                    hold_id = table.Column<int>(type: "integer", nullable: false),
                    inventory_device_type_id = table.Column<int>(type: "integer", nullable: false),
                    sku = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    quantity = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_stock_hold_lines", x => new { x.hold_id, x.inventory_device_type_id });
                    table.CheckConstraint("ck_rental_stock_hold_quantity", "quantity > 0");
                    table.ForeignKey(
                        name: "FK_rental_stock_hold_lines_inventory_device_types_inventory_de~",
                        column: x => x.inventory_device_type_id,
                        principalTable: "inventory_device_types",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_stock_hold_lines_rental_stock_holds_hold_id",
                        column: x => x.hold_id,
                        principalTable: "rental_stock_holds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_rental_stock_hold_lines_inventory_device_type_id",
                table: "rental_stock_hold_lines",
                column: "inventory_device_type_id");

            migrationBuilder.CreateIndex(
                name: "IX_rental_stock_holds_device_proposal_id",
                table: "rental_stock_holds",
                column: "device_proposal_id",
                unique: true,
                filter: "status IN ('Temporary', 'Confirmed')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM rental_stock_holds) THEN
                        RAISE EXCEPTION 'Cannot downgrade while rental stock hold records exist.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "rental_stock_hold_lines");

            migrationBuilder.DropTable(
                name: "rental_stock_holds");
        }
    }
}
