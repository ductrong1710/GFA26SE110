using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Mf03FollowUpMaterialNeeds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "service_visit_needs",
                columns: table => new
                {
                    job_id = table.Column<int>(type: "integer", nullable: false),
                    visit_number = table.Column<int>(type: "integer", nullable: false),
                    product_id = table.Column<int>(type: "integer", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_visit_needs", x => new { x.job_id, x.visit_number, x.product_id });
                    table.CheckConstraint("ck_service_visit_need_quantity", "quantity > 0");
                    table.ForeignKey(
                        name: "FK_service_visit_needs_inventory_device_types_product_id",
                        column: x => x.product_id,
                        principalTable: "inventory_device_types",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_visit_needs_service_visits_job_id_visit_number",
                        columns: x => new { x.job_id, x.visit_number },
                        principalTable: "service_visits",
                        principalColumns: new[] { "job_id", "number" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_service_visit_needs_product_id",
                table: "service_visit_needs",
                column: "product_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM service_visit_needs) THEN
                        RAISE EXCEPTION 'Không thể hạ schema khi đã có nhu cầu vật tư của chuyến dịch vụ.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "service_visit_needs");
        }
    }
}
