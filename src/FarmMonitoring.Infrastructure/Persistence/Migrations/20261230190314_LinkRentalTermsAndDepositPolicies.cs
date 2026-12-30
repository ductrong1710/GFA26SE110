using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LinkRentalTermsAndDepositPolicies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "deposit_policy_version_id",
                table: "rental_terms_versions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "terms_version_id",
                table: "rental_deposits",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_rental_terms_versions_deposit_policy_version_id",
                table: "rental_terms_versions",
                column: "deposit_policy_version_id");

            migrationBuilder.CreateIndex(
                name: "IX_rental_deposits_terms_version_id",
                table: "rental_deposits",
                column: "terms_version_id");

            migrationBuilder.AddForeignKey(
                name: "FK_rental_deposits_rental_terms_versions_terms_version_id",
                table: "rental_deposits",
                column: "terms_version_id",
                principalTable: "rental_terms_versions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_rental_terms_versions_rental_deposit_policy_versions_deposi~",
                table: "rental_terms_versions",
                column: "deposit_policy_version_id",
                principalTable: "rental_deposit_policy_versions",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // A document proves which terms were used, even if it was published after the deposit.
            // Leave revoked, ambiguous or unreconciled histories unlinked for manual review.
            migrationBuilder.Sql("""
                WITH evidence AS (
                    SELECT d.hold_id, d.policy_version_id, v."TermsVersionId" AS terms_id
                    FROM rental_deposits d
                    JOIN rental_deposit_policy_versions policy
                      ON policy.id = d.policy_version_id AND policy.rate_bps = d.rate_bps
                    JOIN rental_stock_holds h ON h.id = d.hold_id AND h.status = 'Confirmed'
                    JOIN payos_transactions p ON p."RentalStockHoldId" = h.id
                      AND p."RentalProposalId" = h.device_proposal_id
                    JOIN electronic_rentals r ON r."DepositTransactionId" = p."Id"
                      AND r."ProposalId" = h.device_proposal_id
                    JOIN rental_documents v ON v."ElectronicRentalId" = r.id
                    WHERE p."PaymentType" = 'RENTAL_DEPOSIT' AND p."Status" = 'SUCCEEDED'
                      AND p."PaidAt" IS NOT NULL AND p."VerifiedAt" IS NOT NULL
                      AND p."AmountVnd" = d.initial_payment_vnd AND p."ProviderAmountVnd" = p."AmountVnd"
                      AND (r."RentalVnd", r."DepositVnd", r."CropFlexVnd", r."BalanceVnd") =
                          (d.rental_vnd, d.deposit_vnd, d.crop_flex_fee_vnd, d.remaining_vnd)
                      AND v."RevokedAt" IS NULL AND octet_length(v."Pdf") > 0
                      AND upper(encode(sha256(v."Pdf"), 'hex')) = v."Sha256"
                      AND NOT EXISTS (
                          SELECT 1 FROM rental_documents other
                          WHERE other."ElectronicRentalId" = r.id AND other."Id" <> v."Id")
                      AND NOT EXISTS (
                          SELECT 1 FROM payos_transactions other
                          WHERE other."RentalProposalId" = r."ProposalId" AND other."Id" <> p."Id"
                            AND other."PaymentType" = 'RENTAL_DEPOSIT'
                            AND other."Status" IN ('SUCCEEDED','CREATING','PENDING','RECONCILIATION_REQUIRED'))
                ), linked AS (
                    UPDATE rental_deposits d SET terms_version_id = e.terms_id
                    FROM evidence e WHERE d.hold_id = e.hold_id AND d.terms_version_id IS NULL
                    RETURNING d.terms_version_id, d.policy_version_id
                )
                UPDATE rental_terms_versions t SET deposit_policy_version_id = verified.policy_id
                FROM (
                    SELECT terms_version_id, min(policy_version_id) AS policy_id
                    FROM linked GROUP BY terms_version_id
                    HAVING count(DISTINCT policy_version_id) = 1
                       AND count(*) = (SELECT count(*) FROM rental_documents v
                                       WHERE v."TermsVersionId" = linked.terms_version_id)
                ) verified
                WHERE t."Id" = verified.terms_version_id AND t.deposit_policy_version_id IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_rental_deposits_rental_terms_versions_terms_version_id",
                table: "rental_deposits");

            migrationBuilder.DropForeignKey(
                name: "FK_rental_terms_versions_rental_deposit_policy_versions_deposi~",
                table: "rental_terms_versions");

            migrationBuilder.DropIndex(
                name: "IX_rental_terms_versions_deposit_policy_version_id",
                table: "rental_terms_versions");

            migrationBuilder.DropIndex(
                name: "IX_rental_deposits_terms_version_id",
                table: "rental_deposits");

            migrationBuilder.DropColumn(
                name: "deposit_policy_version_id",
                table: "rental_terms_versions");

            migrationBuilder.DropColumn(
                name: "terms_version_id",
                table: "rental_deposits");
        }
    }
}
