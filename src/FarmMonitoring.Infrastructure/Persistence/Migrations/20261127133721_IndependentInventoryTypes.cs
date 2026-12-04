using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IndependentInventoryTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_inventory_devices_public_content_ProductId",
                table: "inventory_devices");

            migrationBuilder.AddColumn<int>(
                name: "inventory_device_type_id",
                table: "public_content",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "inventory_device_types",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Sku = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    MeasurementsJson = table.Column<string>(type: "jsonb", nullable: true),
                    Image = table.Column<byte[]>(type: "bytea", nullable: true),
                    ImageType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inventory_device_types", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_public_content_inventory_device_type_id",
                table: "public_content",
                column: "inventory_device_type_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_inventory_type_sku",
                table: "inventory_device_types",
                column: "Sku",
                unique: true);

            migrationBuilder.Sql("""
                INSERT INTO inventory_device_types ("Id", "Sku", "Title", "MeasurementsJson", "Image", "ImageType", "Active")
                SELECT id, sku, title, measurements_json, image, image_type, true
                FROM public_content
                WHERE kind = 'DEVICE' OR EXISTS (
                    SELECT 1 FROM inventory_devices d WHERE d."ProductId" = public_content.id
                );
                UPDATE public_content SET inventory_device_type_id = id WHERE kind = 'DEVICE';
                SELECT setval(pg_get_serial_sequence('inventory_device_types', 'Id'),
                    COALESCE(MAX("Id"), 1), COUNT(*) > 0) FROM inventory_device_types;
                """);

            migrationBuilder.AddForeignKey(
                name: "FK_inventory_devices_inventory_device_types_ProductId",
                table: "inventory_devices",
                column: "ProductId",
                principalTable: "inventory_device_types",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_public_content_inventory_device_types_inventory_device_type~",
                table: "public_content",
                column: "inventory_device_type_id",
                principalTable: "inventory_device_types",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM inventory_device_types t
                        WHERE NOT EXISTS (SELECT 1 FROM public_content p WHERE p.id = t."Id" AND p.inventory_device_type_id = t."Id"))
                    THEN RAISE EXCEPTION 'Independent inventory types cannot be represented in the previous schema';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_inventory_devices_inventory_device_types_ProductId",
                table: "inventory_devices");

            migrationBuilder.DropForeignKey(
                name: "FK_public_content_inventory_device_types_inventory_device_type~",
                table: "public_content");

            migrationBuilder.DropTable(
                name: "inventory_device_types");

            migrationBuilder.DropIndex(
                name: "IX_public_content_inventory_device_type_id",
                table: "public_content");

            migrationBuilder.DropColumn(
                name: "inventory_device_type_id",
                table: "public_content");

            migrationBuilder.AddForeignKey(
                name: "FK_inventory_devices_public_content_ProductId",
                table: "inventory_devices",
                column: "ProductId",
                principalTable: "public_content",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
