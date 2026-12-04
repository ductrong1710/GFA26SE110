using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B913EquipmentScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "survey_zone_id",
                table: "proposal_lines",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<string>(
                name: "equipment_scope",
                table: "proposal_lines",
                type: "character varying(4)",
                maxLength: 4,
                nullable: false,
                defaultValue: "ZONE");

            migrationBuilder.AlterColumn<int>(
                name: "ZoneId",
                table: "installation_device_setups",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<string>(
                name: "EquipmentScope",
                table: "installation_device_setups",
                type: "character varying(4)",
                maxLength: 4,
                nullable: false,
                defaultValue: "ZONE");

            migrationBuilder.AddColumn<int>(
                name: "FarmId",
                table: "installation_device_setups",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "approved_rental_farm_json",
                table: "device_proposals",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_proposal_line_equipment_scope",
                table: "proposal_lines",
                sql: "(equipment_scope = 'ZONE' AND survey_zone_id IS NOT NULL) OR (equipment_scope = 'FARM' AND survey_zone_id IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_installation_device_setups_FarmId",
                table: "installation_device_setups",
                column: "FarmId");

            migrationBuilder.AddCheckConstraint(
                name: "ck_installation_setup_equipment_scope",
                table: "installation_device_setups",
                sql: "(\"EquipmentScope\" = 'ZONE' AND \"ZoneId\" IS NOT NULL AND \"FarmId\" IS NULL) OR (\"EquipmentScope\" = 'FARM' AND \"ZoneId\" IS NULL AND \"FarmId\" IS NOT NULL AND \"SensorNodeId\" IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_installation_device_setups_farms_FarmId",
                table: "installation_device_setups",
                column: "FarmId",
                principalTable: "farms",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM proposal_lines WHERE equipment_scope = 'FARM')
                        OR EXISTS (SELECT 1 FROM installation_device_setups WHERE "EquipmentScope" = 'FARM')
                        OR EXISTS (SELECT 1 FROM device_proposals WHERE approved_rental_farm_json IS NOT NULL) THEN
                        RAISE EXCEPTION 'Equipment-scope downgrade would discard Farm rental data';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_installation_device_setups_farms_FarmId",
                table: "installation_device_setups");

            migrationBuilder.DropCheckConstraint(
                name: "ck_proposal_line_equipment_scope",
                table: "proposal_lines");

            migrationBuilder.DropIndex(
                name: "IX_installation_device_setups_FarmId",
                table: "installation_device_setups");

            migrationBuilder.DropCheckConstraint(
                name: "ck_installation_setup_equipment_scope",
                table: "installation_device_setups");

            migrationBuilder.DropColumn(
                name: "equipment_scope",
                table: "proposal_lines");

            migrationBuilder.DropColumn(
                name: "EquipmentScope",
                table: "installation_device_setups");

            migrationBuilder.DropColumn(
                name: "FarmId",
                table: "installation_device_setups");

            migrationBuilder.DropColumn(
                name: "approved_rental_farm_json",
                table: "device_proposals");

            migrationBuilder.AlterColumn<int>(
                name: "survey_zone_id",
                table: "proposal_lines",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "ZoneId",
                table: "installation_device_setups",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
