using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RentalDepositPayOs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "ProposalId",
                table: "payos_transactions",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<string>(
                name: "PaymentType",
                table: "payos_transactions",
                type: "character varying(24)",
                maxLength: 24,
                nullable: false,
                defaultValue: "SITE_VISIT");

            migrationBuilder.AddColumn<int>(
                name: "RentalProposalId",
                table: "payos_transactions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RentalStockHoldId",
                table: "payos_transactions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions",
                sql: "\"PaymentType\" = 'SITE_VISIT' AND \"ProposalId\" IS NOT NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL OR \"PaymentType\" = 'RENTAL_DEPOSIT' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NOT NULL AND \"RentalStockHoldId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_payos_transactions_RentalProposalId_Status",
                table: "payos_transactions",
                columns: new[] { "RentalProposalId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_payos_transactions_RentalProposalId",
                table: "payos_transactions",
                column: "RentalProposalId",
                unique: true,
                filter: "\"PaymentType\" = 'RENTAL_DEPOSIT' AND \"Status\" IN ('CREATING', 'PENDING', 'RECONCILIATION_REQUIRED')");
            migrationBuilder.CreateIndex(
                name: "IX_payos_transactions_RentalStockHoldId",
                table: "payos_transactions",
                column: "RentalStockHoldId");

            migrationBuilder.AddForeignKey(
                name: "FK_payos_transactions_device_proposals_RentalProposalId",
                table: "payos_transactions",
                column: "RentalProposalId",
                principalTable: "device_proposals",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_payos_transactions_rental_stock_holds_RentalStockHoldId",
                table: "payos_transactions",
                column: "RentalStockHoldId",
                principalTable: "rental_stock_holds",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM payos_transactions WHERE "PaymentType" = 'RENTAL_DEPOSIT') THEN
                        RAISE EXCEPTION 'Cannot downgrade while rental deposit payment transactions exist.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropCheckConstraint(name: "ck_payos_transaction_type_target", table: "payos_transactions");
            migrationBuilder.DropForeignKey(
                name: "FK_payos_transactions_device_proposals_RentalProposalId",
                table: "payos_transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_payos_transactions_rental_stock_holds_RentalStockHoldId",
                table: "payos_transactions");

            migrationBuilder.DropIndex(
                name: "IX_payos_transactions_RentalProposalId_Status",
                table: "payos_transactions");

            migrationBuilder.DropIndex(
                name: "IX_payos_transactions_RentalProposalId",
                table: "payos_transactions");

            migrationBuilder.DropIndex(
                name: "IX_payos_transactions_RentalStockHoldId",
                table: "payos_transactions");

            migrationBuilder.DropColumn(
                name: "PaymentType",
                table: "payos_transactions");

            migrationBuilder.DropColumn(
                name: "RentalProposalId",
                table: "payos_transactions");

            migrationBuilder.DropColumn(
                name: "RentalStockHoldId",
                table: "payos_transactions");

            migrationBuilder.AlterColumn<int>(
                name: "ProposalId",
                table: "payos_transactions",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
