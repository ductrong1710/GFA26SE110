using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CropFlexPolicyVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "crop_flex_policy_versions",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    version_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    basic_package_rate_bps = table.Column<int>(type: "integer", nullable: false),
                    basic_support_rate_bps = table.Column<int>(type: "integer", nullable: false),
                    basic_support_multiplier = table.Column<int>(type: "integer", nullable: false),
                    standard_package_rate_bps = table.Column<int>(type: "integer", nullable: false),
                    standard_support_rate_bps = table.Column<int>(type: "integer", nullable: false),
                    standard_support_multiplier = table.Column<int>(type: "integer", nullable: false),
                    premium_package_rate_bps = table.Column<int>(type: "integer", nullable: false),
                    premium_support_rate_bps = table.Column<int>(type: "integer", nullable: false),
                    premium_support_multiplier = table.Column<int>(type: "integer", nullable: false),
                    effective_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<int>(type: "integer", nullable: true),
                    change_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_crop_flex_policy_versions", x => x.id);
                    table.CheckConstraint("ck_crop_flex_terms", "basic_package_rate_bps BETWEEN 1 AND 10000\nAND basic_support_rate_bps BETWEEN 1 AND 10000\nAND basic_support_multiplier > 0\nAND standard_package_rate_bps BETWEEN 1 AND 10000\nAND standard_support_rate_bps BETWEEN 1 AND 10000\nAND standard_support_multiplier > 0\nAND premium_package_rate_bps BETWEEN 1 AND 10000\nAND premium_support_rate_bps BETWEEN 1 AND 10000\nAND premium_support_multiplier > 0\nAND basic_package_rate_bps < standard_package_rate_bps\nAND standard_package_rate_bps < premium_package_rate_bps\nAND basic_support_rate_bps < standard_support_rate_bps\nAND standard_support_rate_bps < premium_support_rate_bps\nAND basic_support_multiplier <= standard_support_multiplier\nAND standard_support_multiplier <= premium_support_multiplier");
                    table.ForeignKey(
                        name: "FK_crop_flex_policy_versions_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_crop_flex_policy_versions_created_by_user_id",
                table: "crop_flex_policy_versions",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_crop_flex_policy_versions_version_code",
                table: "crop_flex_policy_versions",
                column: "version_code",
                unique: true);

            migrationBuilder.Sql("""
                INSERT INTO crop_flex_policy_versions (
                    id, version_code, basic_package_rate_bps, basic_support_rate_bps, basic_support_multiplier,
                    standard_package_rate_bps, standard_support_rate_bps, standard_support_multiplier,
                    premium_package_rate_bps, premium_support_rate_bps, premium_support_multiplier,
                    effective_at, created_at, change_reason)
                VALUES (1, 'CROPFLEX-1', 500, 2000, 2, 1000, 5000, 3, 1500, 10000, 3,
                    CURRENT_TIMESTAMP, CURRENT_TIMESTAMP, 'Khởi tạo chính sách CropFlex mặc định');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "crop_flex_policy_versions");
        }
    }
}
