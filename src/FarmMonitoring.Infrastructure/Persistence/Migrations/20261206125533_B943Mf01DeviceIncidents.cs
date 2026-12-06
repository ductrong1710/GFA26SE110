using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B943Mf01DeviceIncidents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "old_assignment_id",
                table: "service_plans",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<int>(
                name: "rental_device_assignment_id",
                table: "service_jobs",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "electronic_rental_id",
                table: "device_incidents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "installation_setup_id",
                table: "device_incidents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "installed_zone_id",
                table: "device_incidents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_service_plans_replacement_assignment",
                table: "service_plans",
                sql: "old_assignment_id IS NOT NULL OR num_nonnulls(sensor_node_id, uav_id, gateway_id) = 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_service_jobs_equipment_source",
                table: "service_jobs",
                sql: "rental_device_assignment_id IS NOT NULL OR incident_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_device_incidents_electronic_rental_id",
                table: "device_incidents",
                column: "electronic_rental_id");

            migrationBuilder.CreateIndex(
                name: "IX_device_incidents_installation_setup_id",
                table: "device_incidents",
                column: "installation_setup_id");

            migrationBuilder.CreateIndex(
                name: "IX_device_incidents_installed_zone_id",
                table: "device_incidents",
                column: "installed_zone_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_device_incidents_equipment_source",
                table: "device_incidents",
                sql: "(electronic_rental_id IS NULL AND installation_setup_id IS NULL AND installed_zone_id IS NULL) OR (electronic_rental_id IS NOT NULL AND installation_setup_id IS NOT NULL AND rental_device_assignment_id IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_device_incidents_electronic_rentals_electronic_rental_id",
                table: "device_incidents",
                column: "electronic_rental_id",
                principalTable: "electronic_rentals",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_device_incidents_installation_device_setups_installation_se~",
                table: "device_incidents",
                column: "installation_setup_id",
                principalTable: "installation_device_setups",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_device_incidents_zones_installed_zone_id",
                table: "device_incidents",
                column: "installed_zone_id",
                principalTable: "zones",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM device_incidents WHERE electronic_rental_id IS NOT NULL) THEN
                        RAISE EXCEPTION 'Cannot downgrade while electronic rental incidents exist. Preserve their history before restoring an older schema.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_device_incidents_electronic_rentals_electronic_rental_id",
                table: "device_incidents");

            migrationBuilder.DropForeignKey(
                name: "FK_device_incidents_installation_device_setups_installation_se~",
                table: "device_incidents");

            migrationBuilder.DropForeignKey(
                name: "FK_device_incidents_zones_installed_zone_id",
                table: "device_incidents");

            migrationBuilder.DropCheckConstraint(
                name: "ck_service_plans_replacement_assignment",
                table: "service_plans");

            migrationBuilder.DropCheckConstraint(
                name: "ck_service_jobs_equipment_source",
                table: "service_jobs");

            migrationBuilder.DropIndex(
                name: "IX_device_incidents_electronic_rental_id",
                table: "device_incidents");

            migrationBuilder.DropIndex(
                name: "IX_device_incidents_installation_setup_id",
                table: "device_incidents");

            migrationBuilder.DropIndex(
                name: "IX_device_incidents_installed_zone_id",
                table: "device_incidents");

            migrationBuilder.DropCheckConstraint(
                name: "ck_device_incidents_equipment_source",
                table: "device_incidents");

            migrationBuilder.DropColumn(
                name: "electronic_rental_id",
                table: "device_incidents");

            migrationBuilder.DropColumn(
                name: "installation_setup_id",
                table: "device_incidents");

            migrationBuilder.DropColumn(
                name: "installed_zone_id",
                table: "device_incidents");

            migrationBuilder.AlterColumn<int>(
                name: "old_assignment_id",
                table: "service_plans",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "rental_device_assignment_id",
                table: "service_jobs",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
