using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ElectronicRentalAgreement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_maintenance_schedule_interval",
                table: "maintenance_schedules");

            migrationBuilder.DropCheckConstraint(
                name: "ck_maintenance_schedule_scope",
                table: "maintenance_schedules");

            migrationBuilder.AddColumn<int>(
                name: "ElectronicRentalId",
                table: "payos_transactions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "electronic_rental_zone_id",
                table: "maintenance_schedules",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "interval_months",
                table: "maintenance_schedules",
                type: "integer",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "rental_device_assignment_id",
                table: "maintenance_occurrences",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<int>(
                name: "job_id",
                table: "maintenance_occurrences",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.CreateTable(
                name: "electronic_rentals",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ProposalId = table.Column<int>(type: "integer", nullable: false),
                    DepositTransactionId = table.Column<long>(type: "bigint", nullable: false),
                    RentalVnd = table.Column<long>(type: "bigint", nullable: false),
                    DepositVnd = table.Column<long>(type: "bigint", nullable: false),
                    CropFlexVnd = table.Column<long>(type: "bigint", nullable: false),
                    BalanceVnd = table.Column<long>(type: "bigint", nullable: false),
                    SnapshotJson = table.Column<string>(type: "jsonb", nullable: false),
                    RequestId = table.Column<int>(type: "integer", nullable: true),
                    AcceptanceId = table.Column<int>(type: "integer", nullable: true),
                    RentalContractId = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    BalanceVerifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ActivatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    WarrantyEndsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ActivationPdf = table.Column<byte[]>(type: "bytea", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_electronic_rentals", x => x.id);
                    table.ForeignKey(
                        name: "FK_electronic_rentals_device_proposals_ProposalId",
                        column: x => x.ProposalId,
                        principalTable: "device_proposals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_electronic_rentals_installation_acceptances_AcceptanceId",
                        column: x => x.AcceptanceId,
                        principalTable: "installation_acceptances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_electronic_rentals_installation_requests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "installation_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_electronic_rentals_payos_transactions_DepositTransactionId",
                        column: x => x.DepositTransactionId,
                        principalTable: "payos_transactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_electronic_rentals_rental_contracts_RentalContractId",
                        column: x => x.RentalContractId,
                        principalTable: "rental_contracts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rental_terms_versions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Company = table.Column<string>(type: "text", nullable: false),
                    Address = table.Column<string>(type: "text", nullable: false),
                    TaxId = table.Column<string>(type: "text", nullable: false),
                    Representative = table.Column<string>(type: "text", nullable: false),
                    Contact = table.Column<string>(type: "text", nullable: false),
                    Terms = table.Column<string>(type: "text", nullable: false),
                    AuthorId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_terms_versions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_rental_terms_versions_users_AuthorId",
                        column: x => x.AuthorId,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "electronic_rental_zones",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ElectronicRentalId = table.Column<int>(type: "integer", nullable: false),
                    ZoneId = table.Column<int>(type: "integer", nullable: false),
                    SurveyZoneId = table.Column<int>(type: "integer", nullable: false),
                    Months = table.Column<int>(type: "integer", nullable: false),
                    StartsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CropFlexLimitVnd = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_electronic_rental_zones", x => x.Id);
                    table.ForeignKey(
                        name: "FK_electronic_rental_zones_electronic_rentals_ElectronicRental~",
                        column: x => x.ElectronicRentalId,
                        principalTable: "electronic_rentals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_electronic_rental_zones_survey_zones_SurveyZoneId",
                        column: x => x.SurveyZoneId,
                        principalTable: "survey_zones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_electronic_rental_zones_zones_ZoneId",
                        column: x => x.ZoneId,
                        principalTable: "zones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rental_documents",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ElectronicRentalId = table.Column<int>(type: "integer", nullable: false),
                    TermsVersionId = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Content = table.Column<string>(type: "text", nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Pdf = table.Column<byte[]>(type: "bytea", nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AcceptedById = table.Column<int>(type: "integer", nullable: true),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Agreement = table.Column<string>(type: "text", nullable: true),
                    ConfirmationPdf = table.Column<byte[]>(type: "bytea", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_documents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_rental_documents_electronic_rentals_ElectronicRentalId",
                        column: x => x.ElectronicRentalId,
                        principalTable: "electronic_rentals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_documents_rental_terms_versions_TermsVersionId",
                        column: x => x.TermsVersionId,
                        principalTable: "rental_terms_versions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_documents_users_AcceptedById",
                        column: x => x.AcceptedById,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rental_installed_serials",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RentalZoneId = table.Column<int>(type: "integer", nullable: false),
                    SetupId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_installed_serials", x => x.Id);
                    table.ForeignKey(
                        name: "FK_rental_installed_serials_electronic_rental_zones_RentalZone~",
                        column: x => x.RentalZoneId,
                        principalTable: "electronic_rental_zones",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_installed_serials_installation_device_setups_SetupId",
                        column: x => x.SetupId,
                        principalTable: "installation_device_setups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_payos_transactions_ElectronicRentalId",
                table: "payos_transactions",
                column: "ElectronicRentalId",
                unique: true,
                filter: "\"PaymentType\" = 'RENTAL_BALANCE' AND \"Status\" IN ('CREATING', 'PENDING', 'RECONCILIATION_REQUIRED', 'SUCCEEDED')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions",
                sql: "(\"PaymentType\" = 'SITE_VISIT' AND \"ProposalId\" IS NOT NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL AND \"ElectronicRentalId\" IS NULL)\nOR (\"PaymentType\" = 'RENTAL_DEPOSIT' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NOT NULL AND \"RentalStockHoldId\" IS NOT NULL AND \"ElectronicRentalId\" IS NULL)\nOR (\"PaymentType\" = 'RENTAL_BALANCE' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL AND \"ElectronicRentalId\" IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_maintenance_schedules_electronic_rental_zone_id",
                table: "maintenance_schedules",
                column: "electronic_rental_zone_id",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_maintenance_schedule_interval",
                table: "maintenance_schedules",
                sql: "(electronic_rental_zone_id IS NULL AND interval_months IS NULL AND interval_days BETWEEN 1 AND 3650)\r\nOR (electronic_rental_zone_id IS NOT NULL AND interval_months IS NOT NULL AND interval_months = 3 AND interval_days = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_maintenance_schedule_scope",
                table: "maintenance_schedules",
                sql: "(electronic_rental_zone_id IS NULL AND ((rental_device_assignment_id IS NOT NULL AND device_type IS NULL)\r\n    OR (rental_device_assignment_id IS NULL AND device_type IS NOT NULL AND device_type IN ('SENSOR','GATEWAY','UAV'))))\r\nOR (electronic_rental_zone_id IS NOT NULL AND rental_device_assignment_id IS NULL AND device_type IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_maintenance_occurrences_schedule_id_due_at",
                table: "maintenance_occurrences",
                columns: new[] { "schedule_id", "due_at" },
                unique: true,
                filter: "rental_device_assignment_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_electronic_rental_zones_ElectronicRentalId_ZoneId",
                table: "electronic_rental_zones",
                columns: new[] { "ElectronicRentalId", "ZoneId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_electronic_rental_zones_SurveyZoneId",
                table: "electronic_rental_zones",
                column: "SurveyZoneId");

            migrationBuilder.CreateIndex(
                name: "IX_electronic_rental_zones_ZoneId",
                table: "electronic_rental_zones",
                column: "ZoneId");

            migrationBuilder.CreateIndex(
                name: "IX_electronic_rentals_AcceptanceId",
                table: "electronic_rentals",
                column: "AcceptanceId");

            migrationBuilder.CreateIndex(
                name: "IX_electronic_rentals_DepositTransactionId",
                table: "electronic_rentals",
                column: "DepositTransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_electronic_rentals_ProposalId",
                table: "electronic_rentals",
                column: "ProposalId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_electronic_rentals_RentalContractId",
                table: "electronic_rentals",
                column: "RentalContractId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_electronic_rentals_RequestId",
                table: "electronic_rentals",
                column: "RequestId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_rental_documents_AcceptedById",
                table: "rental_documents",
                column: "AcceptedById");

            migrationBuilder.CreateIndex(
                name: "IX_rental_documents_ElectronicRentalId_Version",
                table: "rental_documents",
                columns: new[] { "ElectronicRentalId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_rental_documents_TermsVersionId",
                table: "rental_documents",
                column: "TermsVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_installed_serials_RentalZoneId",
                table: "rental_installed_serials",
                column: "RentalZoneId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_installed_serials_SetupId",
                table: "rental_installed_serials",
                column: "SetupId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_rental_terms_versions_AuthorId",
                table: "rental_terms_versions",
                column: "AuthorId");

            migrationBuilder.AddForeignKey(
                name: "FK_maintenance_schedules_electronic_rental_zones_electronic_re~",
                table: "maintenance_schedules",
                column: "electronic_rental_zone_id",
                principalTable: "electronic_rental_zones",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_payos_transactions_electronic_rentals_ElectronicRentalId",
                table: "payos_transactions",
                column: "ElectronicRentalId",
                principalTable: "electronic_rentals",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                WITH verified AS (
                    SELECT p.id AS proposal_id, t."Id" AS transaction_id, t."VerifiedAt" AS verified_at,
                           d.rental_vnd, d.deposit_vnd, d.crop_flex_fee_vnd, d.remaining_vnd,
                           i.id AS request_id,
                           jsonb_build_object(
                               'farmName', s.content_json -> 'farmName',
                               'address', s.content_json -> 'address',
                               'customerName', c.customer_name,
                               'email', c.email,
                               'zones', p.approved_rental_zones_json,
                               'surveyZones', COALESCE((
                                   SELECT jsonb_agg(jsonb_build_object('key', z -> 'key', 'crop', z -> 'crop',
                                       'declaredAreaHa', z -> 'declaredAreaHa', 'polygonAreaM2', z -> 'polygonAreaM2'))
                                     FROM jsonb_array_elements(s.content_json -> 'zones') z
                               ), '[]'::jsonb)
                           ) AS snapshot,
                           COUNT(*) OVER (PARTITION BY p.id) AS receipt_count
                      FROM device_proposals p
                      JOIN consultations c ON c.id = p.consultation_id
                      JOIN online_consultation_reports s
                        ON s.id = p.source_report_id AND s.consultation_id = c.id
                       AND s.revision = p.source_report_revision AND s.status = 'Approved'
                      JOIN payos_transactions t ON t."RentalProposalId" = p.id
                      JOIN rental_stock_holds h ON h.id = t."RentalStockHoldId" AND h.device_proposal_id = p.id
                      JOIN rental_deposits d ON d.hold_id = h.id
                      LEFT JOIN installation_requests i ON i.proposal_id = p.id AND i.survey_zone_links_json IS NOT NULL
                     WHERE ((p.status = 'DEPOSIT_CONFIRMED' AND i.id IS NULL) OR (p.status = 'SUBMITTED' AND i.id IS NOT NULL))
                       AND jsonb_array_length(p.approved_rental_zones_json) > 0
                       AND NOT EXISTS (SELECT 1 FROM jsonb_array_elements(p.approved_rental_zones_json) z
                                       WHERE COALESCE((z ->> 'rentalMonths')::integer, 0) NOT BETWEEN 1 AND 12)
                       AND d.rental_vnd = (SELECT SUM((z ->> 'rentalTotalVnd')::numeric)
                                              FROM jsonb_array_elements(p.approved_rental_zones_json) z)
                       AND d.crop_flex_fee_vnd = (SELECT SUM(COALESCE((z #>> '{cropFlex,enrollmentFeeVnd}')::bigint, 0))
                                                     FROM jsonb_array_elements(p.approved_rental_zones_json) z)
                       AND NOT EXISTS (SELECT 1 FROM device_proposals newer
                                       WHERE newer.consultation_id = p.consultation_id AND newer.revision > p.revision)
                       AND t."PaymentType" = 'RENTAL_DEPOSIT' AND t."Status" = 'SUCCEEDED'
                       AND t."PaidAt" IS NOT NULL AND t."VerifiedAt" IS NOT NULL
                       AND t."AmountVnd" = d.initial_payment_vnd AND t."ProviderAmountVnd" = t."AmountVnd"
                       AND h.status = 'Confirmed'
                       AND d.initial_payment_vnd = d.deposit_vnd + d.crop_flex_fee_vnd
                       AND d.remaining_vnd = d.rental_vnd - d.deposit_vnd AND d.remaining_vnd >= 0
                       AND NOT EXISTS (
                           SELECT 1 FROM payos_transactions other
                             JOIN device_proposals target ON target.id = other."RentalProposalId"
                            WHERE (target.id = p.id AND other."Status" IN ('PENDING','CREATING','RECONCILIATION_REQUIRED'))
                               OR (target.consultation_id = p.consultation_id AND target.status = 'SUPERSEDED'
                                   AND other."Status" = 'RECONCILIATION_REQUIRED' AND other."ProviderCode" = '00')
                       )
                )
                INSERT INTO electronic_rentals
                    ("ProposalId","DepositTransactionId","RentalVnd","DepositVnd","CropFlexVnd","BalanceVnd",
                     "SnapshotJson","RequestId","CreatedAt")
                SELECT proposal_id, transaction_id, rental_vnd, deposit_vnd, crop_flex_fee_vnd, remaining_vnd,
                       snapshot, request_id, verified_at
                  FROM verified WHERE receipt_count = 1
                ON CONFLICT ("ProposalId") DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM rental_documents)
                       OR EXISTS (SELECT 1 FROM payos_transactions WHERE "ElectronicRentalId" IS NOT NULL)
                       OR EXISTS (SELECT 1 FROM electronic_rentals WHERE "ActivatedAt" IS NOT NULL) THEN
                        RAISE EXCEPTION 'B11 rollback requires preserving published contracts, balance payments and activations.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_maintenance_schedules_electronic_rental_zones_electronic_re~",
                table: "maintenance_schedules");

            migrationBuilder.DropForeignKey(
                name: "FK_payos_transactions_electronic_rentals_ElectronicRentalId",
                table: "payos_transactions");

            migrationBuilder.DropTable(
                name: "rental_documents");

            migrationBuilder.DropTable(
                name: "rental_installed_serials");

            migrationBuilder.DropTable(
                name: "rental_terms_versions");

            migrationBuilder.DropTable(
                name: "electronic_rental_zones");

            migrationBuilder.DropTable(
                name: "electronic_rentals");

            migrationBuilder.DropIndex(
                name: "IX_payos_transactions_ElectronicRentalId",
                table: "payos_transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions");

            migrationBuilder.DropIndex(
                name: "IX_maintenance_schedules_electronic_rental_zone_id",
                table: "maintenance_schedules");

            migrationBuilder.DropCheckConstraint(
                name: "ck_maintenance_schedule_interval",
                table: "maintenance_schedules");

            migrationBuilder.DropCheckConstraint(
                name: "ck_maintenance_schedule_scope",
                table: "maintenance_schedules");

            migrationBuilder.DropIndex(
                name: "IX_maintenance_occurrences_schedule_id_due_at",
                table: "maintenance_occurrences");

            migrationBuilder.DropColumn(
                name: "ElectronicRentalId",
                table: "payos_transactions");

            migrationBuilder.DropColumn(
                name: "electronic_rental_zone_id",
                table: "maintenance_schedules");

            migrationBuilder.DropColumn(
                name: "interval_months",
                table: "maintenance_schedules");

            migrationBuilder.AlterColumn<int>(
                name: "rental_device_assignment_id",
                table: "maintenance_occurrences",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "job_id",
                table: "maintenance_occurrences",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions",
                sql: "\"PaymentType\" = 'SITE_VISIT' AND \"ProposalId\" IS NOT NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL OR \"PaymentType\" = 'RENTAL_DEPOSIT' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NOT NULL AND \"RentalStockHoldId\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_maintenance_schedule_interval",
                table: "maintenance_schedules",
                sql: "interval_days BETWEEN 1 AND 3650");

            migrationBuilder.AddCheckConstraint(
                name: "ck_maintenance_schedule_scope",
                table: "maintenance_schedules",
                sql: "(rental_device_assignment_id IS NOT NULL AND device_type IS NULL) OR (rental_device_assignment_id IS NULL AND device_type IS NOT NULL AND device_type IN ('SENSOR','GATEWAY','UAV'))");
        }
    }
}
