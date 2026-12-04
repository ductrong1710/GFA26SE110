using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B913FarmStockQuantityApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "installation_stock_spare_quantities",
                columns: table => new
                {
                    ReportId = table.Column<int>(type: "integer", nullable: false),
                    TypeId = table.Column<int>(type: "integer", nullable: false),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_installation_stock_spare_quantities", x => new { x.ReportId, x.TypeId });
                    table.CheckConstraint("ck_installation_stock_spare_quantity", "\"Quantity\" > 0");
                    table.ForeignKey(
                        name: "FK_installation_stock_spare_quantities_installation_stock_repo~",
                        column: x => x.ReportId,
                        principalTable: "installation_stock_reports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_stock_spare_quantities_inventory_device_types_~",
                        column: x => x.TypeId,
                        principalTable: "inventory_device_types",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_installation_stock_spare_quantities_TypeId",
                table: "installation_stock_spare_quantities",
                column: "TypeId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM installation_stock_reports
                        WHERE "Status" IN ('QuantityPending', 'QuantityApproved', 'QuantityReturned')) THEN
                        RAISE EXCEPTION 'Stock quantity approval downgrade would discard request history';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "installation_stock_spare_quantities");
        }
    }
}
