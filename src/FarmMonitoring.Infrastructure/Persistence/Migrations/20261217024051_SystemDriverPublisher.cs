using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SystemDriverPublisher : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "published_by_user_id",
                table: "driver_manifest_releases",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddCheckConstraint(
                name: "ck_driver_release_publisher",
                table: "driver_manifest_releases",
                sql: "published_by_user_id IS NOT NULL OR (board_type = 'ESP8266' AND firmware_version = '1.3.0' AND source = 'ESP6288@e39cd204ff004db4505205542e839b47ac6f80b9/nodemcuv2_physical' AND manifest_hash = '1562c5d678bff2d4c73118af507667ec9bcfff75296ac075f0249478ff13ff63')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM driver_manifest_releases WHERE published_by_user_id IS NULL) THEN
                        RAISE EXCEPTION 'Cannot downgrade while system-published firmware releases exist.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_driver_release_publisher",
                table: "driver_manifest_releases");

            migrationBuilder.AlterColumn<int>(
                name: "published_by_user_id",
                table: "driver_manifest_releases",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
