using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TechnicalFeePolicyVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "technical_fee_policy_versions",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    version_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    removal_unit_price_vnd = table.Column<long>(type: "bigint", nullable: false),
                    installation_unit_price_vnd = table.Column<long>(type: "bigint", nullable: false),
                    relocation_unit_price_vnd = table.Column<long>(type: "bigint", nullable: false),
                    configuration_unit_price_vnd = table.Column<long>(type: "bigint", nullable: false),
                    effective_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<int>(type: "integer", nullable: true),
                    change_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_technical_fee_policy_versions", x => x.id);
                    table.CheckConstraint("ck_technical_fee_amounts", "removal_unit_price_vnd BETWEEN 0 AND 9007199254740991 AND installation_unit_price_vnd BETWEEN 0 AND 9007199254740991 AND relocation_unit_price_vnd BETWEEN 0 AND 9007199254740991 AND configuration_unit_price_vnd BETWEEN 0 AND 9007199254740991");
                    table.ForeignKey(
                        name: "FK_technical_fee_policy_versions_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_technical_fee_policy_versions_created_by_user_id",
                table: "technical_fee_policy_versions",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_technical_fee_policy_versions_version_code",
                table: "technical_fee_policy_versions",
                column: "version_code",
                unique: true);

            migrationBuilder.Sql("""
                INSERT INTO technical_fee_policy_versions
                    (id, version_code, removal_unit_price_vnd, installation_unit_price_vnd, relocation_unit_price_vnd,
                     configuration_unit_price_vnd, effective_at, created_at, change_reason)
                VALUES (1, 'TECH-1', 15000, 30000, 25000, 50000, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP,
                        'Khởi tạo biểu phí kỹ thuật mặc định');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "technical_fee_policy_versions");
        }
    }
}
