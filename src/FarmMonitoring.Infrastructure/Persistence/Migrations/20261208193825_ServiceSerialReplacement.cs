using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ServiceSerialReplacement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CheckedAt",
                table: "service_plans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FieldVerification",
                table: "service_plans",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "InstalledAt",
                table: "service_plans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MaterialSerialId",
                table: "service_plans",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RemovalNote",
                table: "service_plans",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RemovedAt",
                table: "service_plans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SpareCode",
                table: "service_plans",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VerifiedById",
                table: "service_plans",
                type: "integer",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "InstallationJobId",
                table: "installation_test_attempts",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "ServicePlanId",
                table: "installation_test_attempts",
                type: "integer",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "ReportId",
                table: "installation_stock_serials",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "ServiceMaterialSerialId",
                table: "installation_stock_serials",
                type: "integer",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "JobId",
                table: "installation_gateway_configurations",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "ServicePlanId",
                table: "installation_gateway_configurations",
                type: "integer",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "TripId",
                table: "installation_device_setups",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "ServicePlanId",
                table: "installation_device_setups",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EffectiveAt",
                table: "electronic_rental_farm_serials",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_service_plans_MaterialSerialId",
                table: "service_plans",
                column: "MaterialSerialId",
                unique: true,
                filter: "status IN ('PROPOSED','APPROVED','EXECUTED')");

            migrationBuilder.CreateIndex(
                name: "IX_service_plans_VerifiedById",
                table: "service_plans",
                column: "VerifiedById");

            migrationBuilder.CreateIndex(
                name: "IX_installation_test_attempts_ServicePlanId_Number",
                table: "installation_test_attempts",
                columns: new[] { "ServicePlanId", "Number" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_test_attempt_work_source",
                table: "installation_test_attempts",
                sql: "num_nonnulls(\"InstallationJobId\",\"ServicePlanId\") = 1");

            migrationBuilder.CreateIndex(
                name: "IX_installation_stock_serials_ServiceMaterialSerialId",
                table: "installation_stock_serials",
                column: "ServiceMaterialSerialId",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_serial_issue_owner",
                table: "installation_stock_serials",
                sql: "num_nonnulls(\"ReportId\",\"ServiceMaterialSerialId\") = 1");

            migrationBuilder.CreateIndex(
                name: "IX_installation_gateway_configurations_ServicePlanId",
                table: "installation_gateway_configurations",
                column: "ServicePlanId",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_gateway_config_work_source",
                table: "installation_gateway_configurations",
                sql: "num_nonnulls(\"JobId\",\"ServicePlanId\") = 1");

            migrationBuilder.CreateIndex(
                name: "IX_installation_device_setups_ServicePlanId",
                table: "installation_device_setups",
                column: "ServicePlanId",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_setup_work_source",
                table: "installation_device_setups",
                sql: "num_nonnulls(\"TripId\",\"ServicePlanId\") = 1");

            migrationBuilder.AddForeignKey(
                name: "FK_installation_device_setups_service_plans_ServicePlanId",
                table: "installation_device_setups",
                column: "ServicePlanId",
                principalTable: "service_plans",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_installation_gateway_configurations_service_plans_ServicePl~",
                table: "installation_gateway_configurations",
                column: "ServicePlanId",
                principalTable: "service_plans",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_installation_stock_serials_service_material_serials_Service~",
                table: "installation_stock_serials",
                column: "ServiceMaterialSerialId",
                principalTable: "service_material_serials",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_installation_test_attempts_service_plans_ServicePlanId",
                table: "installation_test_attempts",
                column: "ServicePlanId",
                principalTable: "service_plans",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_service_plans_service_material_serials_MaterialSerialId",
                table: "service_plans",
                column: "MaterialSerialId",
                principalTable: "service_material_serials",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_service_plans_users_VerifiedById",
                table: "service_plans",
                column: "VerifiedById",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM service_plans WHERE "MaterialSerialId" IS NOT NULL) THEN
                        RAISE EXCEPTION 'Không thể hạ schema khi đã có phương án thay serial dịch vụ.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_installation_device_setups_service_plans_ServicePlanId",
                table: "installation_device_setups");

            migrationBuilder.DropForeignKey(
                name: "FK_installation_gateway_configurations_service_plans_ServicePl~",
                table: "installation_gateway_configurations");

            migrationBuilder.DropForeignKey(
                name: "FK_installation_stock_serials_service_material_serials_Service~",
                table: "installation_stock_serials");

            migrationBuilder.DropForeignKey(
                name: "FK_installation_test_attempts_service_plans_ServicePlanId",
                table: "installation_test_attempts");

            migrationBuilder.DropForeignKey(
                name: "FK_service_plans_service_material_serials_MaterialSerialId",
                table: "service_plans");

            migrationBuilder.DropForeignKey(
                name: "FK_service_plans_users_VerifiedById",
                table: "service_plans");

            migrationBuilder.DropIndex(
                name: "IX_service_plans_MaterialSerialId",
                table: "service_plans");

            migrationBuilder.DropIndex(
                name: "IX_service_plans_VerifiedById",
                table: "service_plans");

            migrationBuilder.DropIndex(
                name: "IX_installation_test_attempts_ServicePlanId_Number",
                table: "installation_test_attempts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_test_attempt_work_source",
                table: "installation_test_attempts");

            migrationBuilder.DropIndex(
                name: "IX_installation_stock_serials_ServiceMaterialSerialId",
                table: "installation_stock_serials");

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_serial_issue_owner",
                table: "installation_stock_serials");

            migrationBuilder.DropIndex(
                name: "IX_installation_gateway_configurations_ServicePlanId",
                table: "installation_gateway_configurations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_gateway_config_work_source",
                table: "installation_gateway_configurations");

            migrationBuilder.DropIndex(
                name: "IX_installation_device_setups_ServicePlanId",
                table: "installation_device_setups");

            migrationBuilder.DropCheckConstraint(
                name: "ck_setup_work_source",
                table: "installation_device_setups");

            migrationBuilder.DropColumn(
                name: "CheckedAt",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "FieldVerification",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "InstalledAt",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "MaterialSerialId",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "RemovalNote",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "RemovedAt",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "SpareCode",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "VerifiedById",
                table: "service_plans");

            migrationBuilder.DropColumn(
                name: "ServicePlanId",
                table: "installation_test_attempts");

            migrationBuilder.DropColumn(
                name: "ServiceMaterialSerialId",
                table: "installation_stock_serials");

            migrationBuilder.DropColumn(
                name: "ServicePlanId",
                table: "installation_gateway_configurations");

            migrationBuilder.DropColumn(
                name: "ServicePlanId",
                table: "installation_device_setups");

            migrationBuilder.DropColumn(
                name: "EffectiveAt",
                table: "electronic_rental_farm_serials");

            migrationBuilder.AlterColumn<int>(
                name: "InstallationJobId",
                table: "installation_test_attempts",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "ReportId",
                table: "installation_stock_serials",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "JobId",
                table: "installation_gateway_configurations",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "TripId",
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
