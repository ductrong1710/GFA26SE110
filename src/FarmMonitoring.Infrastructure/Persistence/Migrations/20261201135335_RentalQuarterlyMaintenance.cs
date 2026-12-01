using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RentalQuarterlyMaintenance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_maintenance_schedules_rental_device_assignment_id",
                table: "maintenance_schedules");

            migrationBuilder.AddColumn<bool>(
                name: "is_rental_managed",
                table: "maintenance_schedules",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ux_maintenance_rental_managed_assignment",
                table: "maintenance_schedules",
                column: "rental_device_assignment_id",
                unique: true,
                filter: "is_rental_managed = TRUE");

            migrationBuilder.AddCheckConstraint(
                name: "ck_maintenance_rental_managed_scope",
                table: "maintenance_schedules",
                sql: "NOT is_rental_managed OR rental_device_assignment_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DO $$ BEGIN IF EXISTS (SELECT 1 FROM maintenance_schedules WHERE is_rental_managed) THEN RAISE EXCEPTION 'Cannot downgrade while rental-managed maintenance schedules exist'; END IF; END $$;");
            migrationBuilder.DropIndex(
                name: "ux_maintenance_rental_managed_assignment",
                table: "maintenance_schedules");

            migrationBuilder.DropCheckConstraint(
                name: "ck_maintenance_rental_managed_scope",
                table: "maintenance_schedules");

            migrationBuilder.DropColumn(
                name: "is_rental_managed",
                table: "maintenance_schedules");

            migrationBuilder.CreateIndex(
                name: "IX_maintenance_schedules_rental_device_assignment_id",
                table: "maintenance_schedules",
                column: "rental_device_assignment_id");
        }
    }
}
