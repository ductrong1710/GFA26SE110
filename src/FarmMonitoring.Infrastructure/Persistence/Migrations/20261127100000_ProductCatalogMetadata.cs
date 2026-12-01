using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FarmMonitoring.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261127100000_ProductCatalogMetadata")]
public sealed class ProductCatalogMetadata : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "sku", table: "public_content", type: "character varying(64)", maxLength: 64, nullable: true);
        migrationBuilder.AddColumn<string>(name: "model", table: "public_content", type: "character varying(120)", maxLength: 120, nullable: true);
        migrationBuilder.AddColumn<string>(name: "measurements_json", table: "public_content", type: "jsonb", nullable: true);
        migrationBuilder.AddColumn<string>(name: "technical_specifications", table: "public_content", type: "character varying(2000)", maxLength: 2000, nullable: true);
        migrationBuilder.AddColumn<bool>(name: "allow_rental", table: "public_content", type: "boolean", nullable: false, defaultValue: false);
        migrationBuilder.AddColumn<bool>(name: "available", table: "public_content", type: "boolean", nullable: false, defaultValue: true);
        migrationBuilder.CreateIndex(name: "IX_public_content_sku", table: "public_content", column: "sku", unique: true,
            filter: "kind = 'DEVICE' AND sku IS NOT NULL");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_public_content_sku", table: "public_content");
        migrationBuilder.DropColumn(name: "sku", table: "public_content");
        migrationBuilder.DropColumn(name: "model", table: "public_content");
        migrationBuilder.DropColumn(name: "measurements_json", table: "public_content");
        migrationBuilder.DropColumn(name: "technical_specifications", table: "public_content");
        migrationBuilder.DropColumn(name: "allow_rental", table: "public_content");
        migrationBuilder.DropColumn(name: "available", table: "public_content");
    }
}
