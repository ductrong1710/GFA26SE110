using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RentalDepositPolicies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "rental_deposit_policy_versions",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    rate_bps = table.Column<int>(type: "integer", nullable: false),
                    effective_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<int>(type: "integer", nullable: true),
                    change_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_deposit_policy_versions", x => x.id);
                    table.CheckConstraint("ck_rental_deposit_policy_rate", "rate_bps BETWEEN 1 AND 10000");
                    table.ForeignKey(
                        name: "FK_rental_deposit_policy_versions_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rental_deposits",
                columns: table => new
                {
                    hold_id = table.Column<int>(type: "integer", nullable: false),
                    policy_version_id = table.Column<int>(type: "integer", nullable: false),
                    rate_bps = table.Column<int>(type: "integer", nullable: false),
                    rental_vnd = table.Column<long>(type: "bigint", nullable: false),
                    crop_flex_fee_vnd = table.Column<long>(type: "bigint", nullable: false),
                    deposit_vnd = table.Column<long>(type: "bigint", nullable: false),
                    initial_payment_vnd = table.Column<long>(type: "bigint", nullable: false),
                    remaining_vnd = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_deposits", x => x.hold_id);
                    table.CheckConstraint("ck_rental_deposit_amounts", "rate_bps BETWEEN 1 AND 10000 AND rental_vnd >= 0 AND crop_flex_fee_vnd >= 0\nAND deposit_vnd BETWEEN 0 AND rental_vnd\nAND initial_payment_vnd = deposit_vnd + crop_flex_fee_vnd\nAND remaining_vnd = rental_vnd - deposit_vnd");
                    table.ForeignKey(
                        name: "FK_rental_deposits_rental_deposit_policy_versions_policy_versi~",
                        column: x => x.policy_version_id,
                        principalTable: "rental_deposit_policy_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_deposits_rental_stock_holds_hold_id",
                        column: x => x.hold_id,
                        principalTable: "rental_stock_holds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_rental_deposit_policy_versions_created_by_user_id",
                table: "rental_deposit_policy_versions",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_rental_deposits_policy_version_id",
                table: "rental_deposits",
                column: "policy_version_id");

            migrationBuilder.InsertData(
                table: "rental_deposit_policy_versions",
                columns: new[] { "id", "rate_bps", "effective_at", "created_by_user_id", "change_reason" },
                values: new object[] { 1, 3000, new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero), null, "Tỷ lệ đặt cọc khởi tạo" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM rental_deposits) THEN
                        RAISE EXCEPTION 'Cannot downgrade while rental deposit snapshots exist.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "rental_deposits");

            migrationBuilder.DropTable(
                name: "rental_deposit_policy_versions");
        }
    }
}
