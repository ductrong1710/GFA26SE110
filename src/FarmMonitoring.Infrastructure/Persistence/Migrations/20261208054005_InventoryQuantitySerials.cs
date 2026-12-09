using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InventoryQuantitySerials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "batch_key",
                table: "inventory_devices",
                type: "text",
                nullable: true,
                computedColumnSql: "NULLIF(UPPER(BTRIM(\"BatchCode\")), '')",
                stored: true);

            migrationBuilder.CreateTable(
                name: "inventory_serial_counters",
                columns: table => new
                {
                    product_id = table.Column<int>(type: "integer", nullable: false),
                    batch_key = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    prefix = table.Column<string>(type: "character varying(116)", maxLength: 116, nullable: false),
                    last_sequence = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inventory_serial_counters", x => new { x.product_id, x.batch_key });
                    table.CheckConstraint("ck_inventory_serial_sequence", "last_sequence >= 0");
                    table.ForeignKey(
                        name: "FK_inventory_serial_counters_inventory_device_types_product_id",
                        column: x => x.product_id,
                        principalTable: "inventory_device_types",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_inventory_devices_ProductId_batch_key",
                table: "inventory_devices",
                columns: new[] { "ProductId", "batch_key" });

            migrationBuilder.CreateIndex(
                name: "ux_inventory_serial_prefix",
                table: "inventory_serial_counters",
                column: "prefix",
                unique: true);

            // Keep legacy codes untouched; ambiguous metadata pairs cannot claim a shared prefix.
            migrationBuilder.Sql("""
                WITH pairs AS (
                    SELECT DISTINCT d."ProductId" AS product_id, d.batch_key,
                        p."Sku" || '-' || d.batch_key || '-' AS prefix
                    FROM inventory_devices d JOIN inventory_device_types p ON p."Id" = d."ProductId"
                    WHERE d.batch_key IS NOT NULL AND p."Sku" IS NOT NULL AND p."Sku" <> ''
                ), owners AS (
                    SELECT *, count(*) OVER (PARTITION BY prefix) AS owner_count FROM pairs
                )
                INSERT INTO inventory_serial_counters (product_id, batch_key, prefix, last_sequence)
                SELECT o.product_id, o.batch_key, o.prefix,
                    (SELECT LEAST(COALESCE(MAX(CASE WHEN suffix ~ '^[0-9]+$' THEN suffix::numeric END), 0),
                        9223372036854775807)::bigint
                     FROM (SELECT substring(d."DeviceCode" FROM char_length(o.prefix) + 1) AS suffix
                           FROM inventory_devices d WHERE starts_with(d."DeviceCode", o.prefix)) matches)
                FROM owners o WHERE o.owner_count = 1 AND char_length(o.prefix) <= 116
                    AND char_length(o.batch_key) <= 120;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "inventory_serial_counters");

            migrationBuilder.DropIndex(
                name: "IX_inventory_devices_ProductId_batch_key",
                table: "inventory_devices");

            migrationBuilder.DropColumn(
                name: "batch_key",
                table: "inventory_devices");
        }
    }
}
