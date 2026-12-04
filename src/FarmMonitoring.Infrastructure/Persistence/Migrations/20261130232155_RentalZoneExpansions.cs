using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RentalZoneExpansions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions");

            migrationBuilder.AddColumn<int>(
                name: "ZoneExpansionQuoteId",
                table: "payos_transactions",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "rental_zone_expansions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ConsultationId = table.Column<int>(type: "integer", nullable: false),
                    ElectronicRentalId = table.Column<int>(type: "integer", nullable: false),
                    ProposalId = table.Column<int>(type: "integer", nullable: true),
                    ZoneId = table.Column<int>(type: "integer", nullable: true),
                    AcceptanceId = table.Column<int>(type: "integer", nullable: true),
                    RequestedMonths = table.Column<int>(type: "integer", nullable: false),
                    RequestedDays = table.Column<int>(type: "integer", nullable: false),
                    ZoneName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ActivatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    WarrantyEndsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_zone_expansions", x => x.Id);
                    table.CheckConstraint("ck_zone_expansion_duration", " \"RequestedMonths\" >= 0 AND \"RequestedDays\" >= 0 AND (\"RequestedMonths\" > 0 OR \"RequestedDays\" > 0) ");
                    table.ForeignKey(
                        name: "FK_rental_zone_expansions_consultations_ConsultationId",
                        column: x => x.ConsultationId,
                        principalTable: "consultations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_zone_expansions_device_proposals_ProposalId",
                        column: x => x.ProposalId,
                        principalTable: "device_proposals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_zone_expansions_electronic_rentals_ElectronicRentalId",
                        column: x => x.ElectronicRentalId,
                        principalTable: "electronic_rentals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_zone_expansions_installation_acceptances_AcceptanceId",
                        column: x => x.AcceptanceId,
                        principalTable: "installation_acceptances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_zone_expansions_zones_ZoneId",
                        column: x => x.ZoneId,
                        principalTable: "zones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rental_zone_expansion_quotes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ExpansionId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    ProposalId = table.Column<int>(type: "integer", nullable: false),
                    HoldId = table.Column<int>(type: "integer", nullable: true),
                    AcceptanceId = table.Column<int>(type: "integer", nullable: true),
                    TermsVersionId = table.Column<int>(type: "integer", nullable: false),
                    RentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    AmountVnd = table.Column<long>(type: "bigint", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SnapshotJson = table.Column<string>(type: "jsonb", nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    AcceptedById = table.Column<int>(type: "integer", nullable: true),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Consent = table.Column<string>(type: "text", nullable: true),
                    PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AppendixPdf = table.Column<byte[]>(type: "bytea", nullable: true),
                    AppendixSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_zone_expansion_quotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_rental_zone_expansion_quotes_device_proposals_ProposalId",
                        column: x => x.ProposalId,
                        principalTable: "device_proposals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_zone_expansion_quotes_installation_acceptances_Accep~",
                        column: x => x.AcceptanceId,
                        principalTable: "installation_acceptances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_zone_expansion_quotes_rental_stock_holds_HoldId",
                        column: x => x.HoldId,
                        principalTable: "rental_stock_holds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_zone_expansion_quotes_rental_terms_versions_TermsVer~",
                        column: x => x.TermsVersionId,
                        principalTable: "rental_terms_versions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_zone_expansion_quotes_rental_zone_expansions_Expansi~",
                        column: x => x.ExpansionId,
                        principalTable: "rental_zone_expansions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_zone_expansion_quotes_users_AcceptedById",
                        column: x => x.AcceptedById,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_payos_transactions_ZoneExpansionQuoteId",
                table: "payos_transactions",
                column: "ZoneExpansionQuoteId",
                unique: true,
                filter: "\"Status\" IN ('CREATING','PENDING','RECONCILIATION_REQUIRED','SUCCEEDED')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions",
                sql: "((\"ZoneExpansionQuoteId\" IS NULL) AND ((num_nonnulls(\"RentalSupplementQuoteId\",\"RentalSupplementFinalQuoteId\") = 0 AND (\n  (\"PaymentType\" = 'SITE_VISIT' AND \"ProposalId\" IS NOT NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL AND \"ElectronicRentalId\" IS NULL)\n  OR (\"PaymentType\" = 'RENTAL_DEPOSIT' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NOT NULL AND \"RentalStockHoldId\" IS NOT NULL AND \"ElectronicRentalId\" IS NULL)\n  OR (\"PaymentType\" = 'RENTAL_BALANCE' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL AND \"ElectronicRentalId\" IS NOT NULL)\n)) OR (num_nonnulls(\"ProposalId\",\"RentalProposalId\",\"RentalStockHoldId\",\"ElectronicRentalId\") = 0 AND (\n  (\"PaymentType\" = 'SUPPLEMENT_SERVICE' AND \"RentalSupplementQuoteId\" IS NOT NULL AND \"RentalSupplementFinalQuoteId\" IS NULL)\n  OR (\"PaymentType\" = 'SUPPLEMENT_RENT' AND \"RentalSupplementQuoteId\" IS NULL AND \"RentalSupplementFinalQuoteId\" IS NOT NULL)\n)))) OR (\"PaymentType\" = 'ZONE_EXPANSION_RENT' AND \"ZoneExpansionQuoteId\" IS NOT NULL AND\n    num_nonnulls(\"ProposalId\",\"RentalProposalId\",\"RentalStockHoldId\",\"ElectronicRentalId\",\"RentalSupplementQuoteId\",\"RentalSupplementFinalQuoteId\") = 0)");

            migrationBuilder.CreateIndex(
                name: "IX_rental_zone_expansion_quotes_AcceptanceId",
                table: "rental_zone_expansion_quotes",
                column: "AcceptanceId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_zone_expansion_quotes_AcceptedById",
                table: "rental_zone_expansion_quotes",
                column: "AcceptedById");

            migrationBuilder.CreateIndex(
                name: "IX_rental_zone_expansion_quotes_ExpansionId_Kind_Version",
                table: "rental_zone_expansion_quotes",
                columns: new[] { "ExpansionId", "Kind", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_rental_zone_expansion_quotes_HoldId",
                table: "rental_zone_expansion_quotes",
                column: "HoldId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_zone_expansion_quotes_ProposalId",
                table: "rental_zone_expansion_quotes",
                column: "ProposalId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_zone_expansion_quotes_TermsVersionId",
                table: "rental_zone_expansion_quotes",
                column: "TermsVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_zone_expansions_AcceptanceId",
                table: "rental_zone_expansions",
                column: "AcceptanceId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_zone_expansions_ConsultationId",
                table: "rental_zone_expansions",
                column: "ConsultationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_rental_zone_expansions_ElectronicRentalId",
                table: "rental_zone_expansions",
                column: "ElectronicRentalId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_zone_expansions_ProposalId",
                table: "rental_zone_expansions",
                column: "ProposalId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_rental_zone_expansions_ZoneId",
                table: "rental_zone_expansions",
                column: "ZoneId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_payos_transactions_rental_zone_expansion_quotes_ZoneExpansi~",
                table: "payos_transactions",
                column: "ZoneExpansionQuoteId",
                principalTable: "rental_zone_expansion_quotes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_payos_transactions_rental_zone_expansion_quotes_ZoneExpansi~",
                table: "payos_transactions");

            migrationBuilder.DropTable(
                name: "rental_zone_expansion_quotes");

            migrationBuilder.DropTable(
                name: "rental_zone_expansions");

            migrationBuilder.DropIndex(
                name: "IX_payos_transactions_ZoneExpansionQuoteId",
                table: "payos_transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions");

            migrationBuilder.DropColumn(
                name: "ZoneExpansionQuoteId",
                table: "payos_transactions");

            migrationBuilder.AddCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions",
                sql: "(num_nonnulls(\"RentalSupplementQuoteId\",\"RentalSupplementFinalQuoteId\") = 0 AND (\n  (\"PaymentType\" = 'SITE_VISIT' AND \"ProposalId\" IS NOT NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL AND \"ElectronicRentalId\" IS NULL)\n  OR (\"PaymentType\" = 'RENTAL_DEPOSIT' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NOT NULL AND \"RentalStockHoldId\" IS NOT NULL AND \"ElectronicRentalId\" IS NULL)\n  OR (\"PaymentType\" = 'RENTAL_BALANCE' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL AND \"ElectronicRentalId\" IS NOT NULL)\n)) OR (num_nonnulls(\"ProposalId\",\"RentalProposalId\",\"RentalStockHoldId\",\"ElectronicRentalId\") = 0 AND (\n  (\"PaymentType\" = 'SUPPLEMENT_SERVICE' AND \"RentalSupplementQuoteId\" IS NOT NULL AND \"RentalSupplementFinalQuoteId\" IS NULL)\n  OR (\"PaymentType\" = 'SUPPLEMENT_RENT' AND \"RentalSupplementQuoteId\" IS NULL AND \"RentalSupplementFinalQuoteId\" IS NOT NULL)\n))");
        }
    }
}
