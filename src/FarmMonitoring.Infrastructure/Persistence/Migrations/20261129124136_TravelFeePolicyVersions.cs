using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TravelFeePolicyVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "pricing_snapshot_json",
                table: "site_visit_proposals",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "travel_fee_policy_versions",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    free_below_km = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    first_tier_through_km = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    base_through_km = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    first_tier_vnd = table.Column<long>(type: "bigint", nullable: false),
                    base_vnd = table.Column<long>(type: "bigint", nullable: false),
                    extra_vnd_per_km = table.Column<long>(type: "bigint", nullable: false),
                    effective_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<int>(type: "integer", nullable: true),
                    change_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_travel_fee_policy_versions", x => x.id);
                    table.CheckConstraint("ck_travel_fee_amounts", "first_tier_vnd >= 0 AND base_vnd >= first_tier_vnd AND extra_vnd_per_km >= 0");
                    table.CheckConstraint("ck_travel_fee_thresholds", "free_below_km > 0 AND first_tier_through_km > free_below_km AND base_through_km > first_tier_through_km");
                    table.ForeignKey(
                        name: "FK_travel_fee_policy_versions_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("""
                INSERT INTO travel_fee_policy_versions
                    (id, free_below_km, first_tier_through_km, base_through_km, first_tier_vnd,
                     base_vnd, extra_vnd_per_km, effective_from, change_reason)
                VALUES (1, 40, 65, 100, 100000, 200000, 3000, CURRENT_TIMESTAMP, 'Biểu phí mặc định ROAD-40-65-100-v3');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_travel_fee_policy_versions_created_by",
                table: "travel_fee_policy_versions",
                column: "created_by");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "travel_fee_policy_versions");

            migrationBuilder.DropColumn(
                name: "pricing_snapshot_json",
                table: "site_visit_proposals");
        }
    }
}
