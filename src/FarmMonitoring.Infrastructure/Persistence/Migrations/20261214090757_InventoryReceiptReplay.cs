using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InventoryReceiptReplay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "request_hash",
                table: "stock_imports",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "request_id",
                table: "stock_imports",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_stock_import_actor_request",
                table: "stock_imports",
                columns: new[] { "ActorId", "request_id" },
                unique: true,
                filter: "request_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_stock_import_actor_request",
                table: "stock_imports");

            migrationBuilder.DropColumn(
                name: "request_hash",
                table: "stock_imports");

            migrationBuilder.DropColumn(
                name: "request_id",
                table: "stock_imports");
        }
    }
}
