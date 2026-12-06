using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B97ElectronicRentalRenewals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions");

            migrationBuilder.AddColumn<int>(
                name: "RentalRenewalId",
                table: "payos_transactions",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "rental_renewal_reminders",
                columns: table => new
                {
                    RentalZoneId = table.Column<int>(type: "integer", nullable: false),
                    EndsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RecipientId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_renewal_reminders", x => new { x.RentalZoneId, x.EndsAt, x.RecipientId });
                    table.ForeignKey(
                        name: "FK_rental_renewal_reminders_electronic_rental_zones_RentalZone~",
                        column: x => x.RentalZoneId,
                        principalTable: "electronic_rental_zones",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_renewal_reminders_users_RecipientId",
                        column: x => x.RecipientId,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rental_renewals",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ElectronicRentalId = table.Column<int>(type: "integer", nullable: false),
                    RentalZoneId = table.Column<int>(type: "integer", nullable: false),
                    OwnerId = table.Column<int>(type: "integer", nullable: false),
                    CreatedById = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    OldEndsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Months = table.Column<int>(type: "integer", nullable: false),
                    Days = table.Column<int>(type: "integer", nullable: false),
                    Assisted = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    QuoteVersion = table.Column<int>(type: "integer", nullable: false),
                    QuoteJson = table.Column<string>(type: "jsonb", nullable: false),
                    QuoteHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    AmountVnd = table.Column<long>(type: "bigint", nullable: false),
                    DeadlineAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReviewedById = table.Column<int>(type: "integer", nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReviewNote = table.Column<string>(type: "text", nullable: true),
                    OwnerConfirmedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AssistedReason = table.Column<string>(type: "text", nullable: true),
                    Issue = table.Column<string>(type: "text", nullable: true),
                    CancellationRequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ResolvedById = table.Column<int>(type: "integer", nullable: true),
                    ResolutionNote = table.Column<string>(type: "text", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EffectiveFrom = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EffectiveUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AppendixPdf = table.Column<byte[]>(type: "bytea", nullable: true),
                    AppendixHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_renewals", x => x.Id);
                    table.CheckConstraint("ck_rental_renewal_completion", " (\"Status\" <> 'Completed' AND \"EffectiveFrom\" IS NULL AND \"EffectiveUntil\" IS NULL) OR (\"Status\" = 'Completed' AND \"EffectiveFrom\" IS NOT NULL AND \"EffectiveUntil\" > \"EffectiveFrom\") ");
                    table.CheckConstraint("ck_rental_renewal_duration", " \"Months\" BETWEEN 0 AND 120 AND \"Days\" BETWEEN 0 AND 366 AND (\"Months\" > 0 OR \"Days\" > 0) ");
                    table.CheckConstraint("ck_rental_renewal_payment", " \"AmountVnd\" > 0 ");
                    table.ForeignKey(
                        name: "FK_rental_renewals_electronic_rental_zones_RentalZoneId",
                        column: x => x.RentalZoneId,
                        principalTable: "electronic_rental_zones",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_renewals_electronic_rentals_ElectronicRentalId",
                        column: x => x.ElectronicRentalId,
                        principalTable: "electronic_rentals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_renewals_users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_renewals_users_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_renewals_users_ResolvedById",
                        column: x => x.ResolvedById,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_renewals_users_ReviewedById",
                        column: x => x.ReviewedById,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_payos_transactions_RentalRenewalId",
                table: "payos_transactions",
                column: "RentalRenewalId",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions",
                sql: "(\"RentalRenewalId\" IS NULL AND ((\"CropConversionId\" IS NULL AND \"CropConversionResultHash\" IS NULL AND\r\n(((\"ZoneExpansionQuoteId\" IS NULL) AND ((num_nonnulls(\"RentalSupplementQuoteId\",\"RentalSupplementFinalQuoteId\") = 0 AND (\r\n  (\"PaymentType\" = 'SITE_VISIT' AND \"ProposalId\" IS NOT NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL AND \"ElectronicRentalId\" IS NULL)\r\n  OR (\"PaymentType\" = 'RENTAL_DEPOSIT' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NOT NULL AND \"RentalStockHoldId\" IS NOT NULL AND \"ElectronicRentalId\" IS NULL)\r\n  OR (\"PaymentType\" = 'RENTAL_BALANCE' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL AND \"ElectronicRentalId\" IS NOT NULL)\r\n)) OR (num_nonnulls(\"ProposalId\",\"RentalProposalId\",\"RentalStockHoldId\",\"ElectronicRentalId\") = 0 AND (\r\n  (\"PaymentType\" = 'SUPPLEMENT_SERVICE' AND \"RentalSupplementQuoteId\" IS NOT NULL AND \"RentalSupplementFinalQuoteId\" IS NULL)\r\n  OR (\"PaymentType\" = 'SUPPLEMENT_RENT' AND \"RentalSupplementQuoteId\" IS NULL AND \"RentalSupplementFinalQuoteId\" IS NOT NULL)\r\n)))) OR (\"PaymentType\" = 'ZONE_EXPANSION_RENT' AND \"ZoneExpansionQuoteId\" IS NOT NULL AND\r\n    num_nonnulls(\"ProposalId\",\"RentalProposalId\",\"RentalStockHoldId\",\"ElectronicRentalId\",\"RentalSupplementQuoteId\",\"RentalSupplementFinalQuoteId\") = 0)))\r\nOR (\"PaymentType\" = 'CROP_CONVERSION' AND \"CropConversionId\" IS NOT NULL AND \"CropConversionResultHash\" IS NOT NULL AND\r\n    \"AmountVnd\" > 0 AND num_nonnulls(\"ProposalId\",\"RentalProposalId\",\"RentalStockHoldId\",\"ElectronicRentalId\",\"RentalSupplementQuoteId\",\"RentalSupplementFinalQuoteId\",\"ZoneExpansionQuoteId\") = 0)))\r\nOR (\"PaymentType\" = 'RENTAL_RENEWAL' AND \"RentalRenewalId\" IS NOT NULL AND \"AmountVnd\" > 0 AND\r\n    num_nonnulls(\"ProposalId\",\"RentalProposalId\",\"RentalStockHoldId\",\"ElectronicRentalId\",\"RentalSupplementQuoteId\",\"RentalSupplementFinalQuoteId\",\"ZoneExpansionQuoteId\",\"CropConversionId\",\"CropConversionResultHash\") = 0)");

            migrationBuilder.CreateIndex(
                name: "IX_rental_renewal_reminders_RecipientId",
                table: "rental_renewal_reminders",
                column: "RecipientId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_renewals_CreatedById",
                table: "rental_renewals",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_rental_renewals_ElectronicRentalId",
                table: "rental_renewals",
                column: "ElectronicRentalId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_renewals_OwnerId",
                table: "rental_renewals",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_renewals_RentalZoneId",
                table: "rental_renewals",
                column: "RentalZoneId",
                unique: true,
                filter: " \"Status\" IN ('PendingAdminApproval','PendingOwnerConfirmation','PendingPayment','PaymentReconciliation') ");

            migrationBuilder.CreateIndex(
                name: "IX_rental_renewals_RentalZoneId_EffectiveFrom",
                table: "rental_renewals",
                columns: new[] { "RentalZoneId", "EffectiveFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_rental_renewals_ResolvedById",
                table: "rental_renewals",
                column: "ResolvedById");

            migrationBuilder.CreateIndex(
                name: "IX_rental_renewals_ReviewedById",
                table: "rental_renewals",
                column: "ReviewedById");

            migrationBuilder.CreateIndex(
                name: "IX_rental_renewals_Status_DeadlineAt",
                table: "rental_renewals",
                columns: new[] { "Status", "DeadlineAt" });

            migrationBuilder.AddForeignKey(
                name: "FK_payos_transactions_rental_renewals_RentalRenewalId",
                table: "payos_transactions",
                column: "RentalRenewalId",
                principalTable: "rental_renewals",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_payos_transactions_rental_renewals_RentalRenewalId",
                table: "payos_transactions");

            migrationBuilder.DropTable(
                name: "rental_renewal_reminders");

            migrationBuilder.DropTable(
                name: "rental_renewals");

            migrationBuilder.DropIndex(
                name: "IX_payos_transactions_RentalRenewalId",
                table: "payos_transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions");

            migrationBuilder.DropColumn(
                name: "RentalRenewalId",
                table: "payos_transactions");

            migrationBuilder.AddCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions",
                sql: "(\"CropConversionId\" IS NULL AND \"CropConversionResultHash\" IS NULL AND\r\n(((\"ZoneExpansionQuoteId\" IS NULL) AND ((num_nonnulls(\"RentalSupplementQuoteId\",\"RentalSupplementFinalQuoteId\") = 0 AND (\r\n  (\"PaymentType\" = 'SITE_VISIT' AND \"ProposalId\" IS NOT NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL AND \"ElectronicRentalId\" IS NULL)\r\n  OR (\"PaymentType\" = 'RENTAL_DEPOSIT' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NOT NULL AND \"RentalStockHoldId\" IS NOT NULL AND \"ElectronicRentalId\" IS NULL)\r\n  OR (\"PaymentType\" = 'RENTAL_BALANCE' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL AND \"ElectronicRentalId\" IS NOT NULL)\r\n)) OR (num_nonnulls(\"ProposalId\",\"RentalProposalId\",\"RentalStockHoldId\",\"ElectronicRentalId\") = 0 AND (\r\n  (\"PaymentType\" = 'SUPPLEMENT_SERVICE' AND \"RentalSupplementQuoteId\" IS NOT NULL AND \"RentalSupplementFinalQuoteId\" IS NULL)\r\n  OR (\"PaymentType\" = 'SUPPLEMENT_RENT' AND \"RentalSupplementQuoteId\" IS NULL AND \"RentalSupplementFinalQuoteId\" IS NOT NULL)\r\n)))) OR (\"PaymentType\" = 'ZONE_EXPANSION_RENT' AND \"ZoneExpansionQuoteId\" IS NOT NULL AND\r\n    num_nonnulls(\"ProposalId\",\"RentalProposalId\",\"RentalStockHoldId\",\"ElectronicRentalId\",\"RentalSupplementQuoteId\",\"RentalSupplementFinalQuoteId\") = 0)))\r\nOR (\"PaymentType\" = 'CROP_CONVERSION' AND \"CropConversionId\" IS NOT NULL AND \"CropConversionResultHash\" IS NOT NULL AND\r\n    \"AmountVnd\" > 0 AND num_nonnulls(\"ProposalId\",\"RentalProposalId\",\"RentalStockHoldId\",\"ElectronicRentalId\",\"RentalSupplementQuoteId\",\"RentalSupplementFinalQuoteId\",\"ZoneExpansionQuoteId\") = 0)");
        }
    }
}
