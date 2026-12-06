using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B944InventoryThreeSheet : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "code",
                table: "stock_imports",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "workbook_hash",
                table: "stock_imports",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "category_id",
                table: "inventory_device_types",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "description",
                table: "inventory_device_types",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "inventory_categories",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inventory_categories", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_stock_imports_workbook_hash",
                table: "stock_imports",
                column: "workbook_hash");

            migrationBuilder.CreateIndex(
                name: "ux_stock_import_code",
                table: "stock_imports",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_inventory_device_types_category_id",
                table: "inventory_device_types",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ux_inventory_category_code",
                table: "inventory_categories",
                column: "code",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_inventory_device_types_inventory_categories_category_id",
                table: "inventory_device_types",
                column: "category_id",
                principalTable: "inventory_categories",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_inventory_device_types_inventory_categories_category_id",
                table: "inventory_device_types");

            migrationBuilder.DropTable(
                name: "inventory_categories");

            migrationBuilder.DropIndex(
                name: "IX_stock_imports_workbook_hash",
                table: "stock_imports");

            migrationBuilder.DropIndex(
                name: "ux_stock_import_code",
                table: "stock_imports");

            migrationBuilder.DropIndex(
                name: "IX_inventory_device_types_category_id",
                table: "inventory_device_types");

            migrationBuilder.DropColumn(
                name: "code",
                table: "stock_imports");

            migrationBuilder.DropColumn(
                name: "workbook_hash",
                table: "stock_imports");

            migrationBuilder.DropColumn(
                name: "category_id",
                table: "inventory_device_types");

            migrationBuilder.DropColumn(
                name: "description",
                table: "inventory_device_types");
        }
    }
}
