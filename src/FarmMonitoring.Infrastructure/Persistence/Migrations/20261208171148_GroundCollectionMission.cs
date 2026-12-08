using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GroundCollectionMission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<DateTimeOffset>(name: "started_at", table: "collection_attempts",
                type: "timestamp with time zone", nullable: true, oldClrType: typeof(DateTimeOffset), oldType: "timestamp with time zone");
            migrationBuilder.AddColumn<int>(
                name: "downloaded_plan_revision",
                table: "missions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "execution_mode",
                table: "missions",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "UAV_FLIGHT");

            migrationBuilder.AddCheckConstraint(
                name: "CK_missions_execution_mode",
                table: "missions",
                sql: "execution_mode IN ('UAV_FLIGHT','GROUND_COLLECTION')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM missions WHERE execution_mode = 'GROUND_COLLECTION') THEN
                        RAISE EXCEPTION 'Ground collection history cannot be downgraded into UAV flights.';
                    END IF;
                END $$;
                """);
            migrationBuilder.AlterColumn<DateTimeOffset>(name: "started_at", table: "collection_attempts",
                type: "timestamp with time zone", nullable: false, oldClrType: typeof(DateTimeOffset), oldType: "timestamp with time zone", oldNullable: true);
            migrationBuilder.DropCheckConstraint(
                name: "CK_missions_execution_mode",
                table: "missions");

            migrationBuilder.DropColumn(
                name: "downloaded_plan_revision",
                table: "missions");

            migrationBuilder.DropColumn(
                name: "execution_mode",
                table: "missions");
        }
    }
}
