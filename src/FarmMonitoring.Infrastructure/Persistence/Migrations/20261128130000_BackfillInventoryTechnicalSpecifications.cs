using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FarmMonitoring.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261128130000_BackfillInventoryTechnicalSpecifications")]
public sealed class BackfillInventoryTechnicalSpecifications : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE inventory_device_types AS device_type
            SET "TechnicalSpecifications" = btrim(content.technical_specifications, E' \t\r\n')
            FROM public_content AS content
            WHERE content.inventory_device_type_id = device_type."Id"
              AND NULLIF(btrim(device_type."TechnicalSpecifications", E' \t\r\n'), '') IS NULL
              AND NULLIF(btrim(content.technical_specifications, E' \t\r\n'), '') IS NOT NULL;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Preserve recovered values and any later edits when rolling back this data migration.
    }
}
