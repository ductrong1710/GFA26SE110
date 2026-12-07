using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B95CropConversionSettlement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_crop_conversions_ExecutionDeadlineAt", table: "crop_conversions");
            migrationBuilder.CreateIndex(name: "IX_crop_conversions_ExecutionDeadlineAt", table: "crop_conversions",
                column: "ExecutionDeadlineAt", filter: """ "Status" IN ('ReadyForFieldWork', 'ReadyWithoutFieldWork', 'AwaitingOwnerResult', 'AwaitingSettlement', 'AwaitingPayment') """);

            // Active field plans with no new equipment previously had no stock hold.
            migrationBuilder.Sql("""
                WITH eligible AS (
                    SELECT e."Id" AS estimate_id, e."ConversionId", e."AcceptedAt"
                    FROM crop_conversion_estimates e
                    JOIN crop_conversions c ON c."Id" = e."ConversionId" AND c."Status" = 'ReadyForFieldWork'
                    WHERE e."Status" = 'Accepted' AND e."HoldId" IS NULL
                      AND e."AcceptedAt" IS NOT NULL AND (e."SnapshotJson"::jsonb #>> '{plan,requiresFieldWork}') = 'true'
                      AND NOT EXISTS (SELECT 1 FROM rental_stock_holds h WHERE h.crop_conversion_id = e."ConversionId" AND h.status IN ('Temporary', 'Confirmed'))
                ), new_holds AS (
                    INSERT INTO rental_stock_holds (crop_conversion_id, status, created_at, confirmed_at)
                    SELECT "ConversionId", 'Confirmed', "AcceptedAt", "AcceptedAt" FROM eligible
                    RETURNING id, crop_conversion_id
                )
                UPDATE crop_conversion_estimates e SET "HoldId" = h.id
                FROM eligible candidate JOIN new_holds h ON h.crop_conversion_id = candidate."ConversionId"
                WHERE e."Id" = candidate.estimate_id;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_installation_stock_serial_source",
                table: "installation_stock_serials");

            migrationBuilder.DropCheckConstraint(
                name: "ck_installation_device_fault_source",
                table: "installation_device_faults");

            migrationBuilder.AddColumn<int>(
                name: "PendingCropConversionId",
                table: "sensor_nodes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PendingCropConversionId",
                table: "sensor_channels",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EffectiveAt",
                table: "rental_installed_serials",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CropConversionId",
                table: "payos_transactions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CropConversionResultHash",
                table: "payos_transactions",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CropConversionLineNo",
                table: "installation_stock_serials",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CropConversionLineNo",
                table: "installation_device_faults",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ReleasedAmountVnd",
                table: "crop_flex_allocations",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ResultAcceptedAt",
                table: "crop_conversions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "crop_conversion_settlements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ConversionId = table.Column<int>(type: "integer", nullable: false),
                    EstimateId = table.Column<int>(type: "integer", nullable: false),
                    AcceptanceId = table.Column<int>(type: "integer", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SnapshotJson = table.Column<string>(type: "text", nullable: false),
                    PublishedById = table.Column<int>(type: "integer", nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AcceptedById = table.Column<int>(type: "integer", nullable: true),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Consent = table.Column<string>(type: "text", nullable: true),
                    ConfirmationPdf = table.Column<byte[]>(type: "bytea", nullable: true),
                    PdfSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_crop_conversion_settlements", x => x.Id);
                    table.CheckConstraint("ck_crop_settlement_version", "\"Version\" > 0 AND (\"AcceptedAt\" IS NULL) = (\"AcceptedById\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_crop_conversion_settlements_crop_conversion_estimates_Estim~",
                        column: x => x.EstimateId,
                        principalTable: "crop_conversion_estimates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_crop_conversion_settlements_crop_conversions_ConversionId",
                        column: x => x.ConversionId,
                        principalTable: "crop_conversions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_crop_conversion_settlements_installation_acceptances_Accept~",
                        column: x => x.AcceptanceId,
                        principalTable: "installation_acceptances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_crop_conversion_settlements_users_AcceptedById",
                        column: x => x.AcceptedById,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_crop_conversion_settlements_users_PublishedById",
                        column: x => x.PublishedById,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_sensor_nodes_PendingCropConversionId",
                table: "sensor_nodes",
                column: "PendingCropConversionId");

            migrationBuilder.CreateIndex(
                name: "IX_sensor_channels_PendingCropConversionId",
                table: "sensor_channels",
                column: "PendingCropConversionId");

            migrationBuilder.CreateIndex(
                name: "IX_payos_transactions_CropConversionId",
                table: "payos_transactions",
                column: "CropConversionId",
                unique: true,
                filter: "\"CropConversionId\" IS NOT NULL AND \"Status\" IN ('CREATING','PENDING','RECONCILIATION_REQUIRED','SUCCEEDED')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions",
                sql: "(\"CropConversionId\" IS NULL AND \"CropConversionResultHash\" IS NULL AND\r\n(((\"ZoneExpansionQuoteId\" IS NULL) AND ((num_nonnulls(\"RentalSupplementQuoteId\",\"RentalSupplementFinalQuoteId\") = 0 AND (\r\n  (\"PaymentType\" = 'SITE_VISIT' AND \"ProposalId\" IS NOT NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL AND \"ElectronicRentalId\" IS NULL)\r\n  OR (\"PaymentType\" = 'RENTAL_DEPOSIT' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NOT NULL AND \"RentalStockHoldId\" IS NOT NULL AND \"ElectronicRentalId\" IS NULL)\r\n  OR (\"PaymentType\" = 'RENTAL_BALANCE' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL AND \"ElectronicRentalId\" IS NOT NULL)\r\n)) OR (num_nonnulls(\"ProposalId\",\"RentalProposalId\",\"RentalStockHoldId\",\"ElectronicRentalId\") = 0 AND (\r\n  (\"PaymentType\" = 'SUPPLEMENT_SERVICE' AND \"RentalSupplementQuoteId\" IS NOT NULL AND \"RentalSupplementFinalQuoteId\" IS NULL)\r\n  OR (\"PaymentType\" = 'SUPPLEMENT_RENT' AND \"RentalSupplementQuoteId\" IS NULL AND \"RentalSupplementFinalQuoteId\" IS NOT NULL)\r\n)))) OR (\"PaymentType\" = 'ZONE_EXPANSION_RENT' AND \"ZoneExpansionQuoteId\" IS NOT NULL AND\r\n    num_nonnulls(\"ProposalId\",\"RentalProposalId\",\"RentalStockHoldId\",\"ElectronicRentalId\",\"RentalSupplementQuoteId\",\"RentalSupplementFinalQuoteId\") = 0)))\r\nOR (\"PaymentType\" = 'CROP_CONVERSION' AND \"CropConversionId\" IS NOT NULL AND \"CropConversionResultHash\" IS NOT NULL AND\r\n    \"AmountVnd\" > 0 AND num_nonnulls(\"ProposalId\",\"RentalProposalId\",\"RentalStockHoldId\",\"ElectronicRentalId\",\"RentalSupplementQuoteId\",\"RentalSupplementFinalQuoteId\",\"ZoneExpansionQuoteId\") = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_installation_stock_serial_source",
                table: "installation_stock_serials",
                sql: "num_nonnulls(\"ProposalLineId\",\"RentalSupplementLineId\",\"CropConversionLineNo\") <= 1 AND (\"CropConversionLineNo\" IS NULL OR \"CropConversionLineNo\" > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_installation_device_fault_source",
                table: "installation_device_faults",
                sql: "num_nonnulls(\"ProposalLineId\",\"RentalSupplementLineId\",\"CropConversionLineNo\") = 1 AND (\"CropConversionLineNo\" IS NULL OR \"CropConversionLineNo\" > 0)");

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_settlements_AcceptanceId",
                table: "crop_conversion_settlements",
                column: "AcceptanceId");

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_settlements_AcceptedById",
                table: "crop_conversion_settlements",
                column: "AcceptedById");

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_settlements_ConversionId_Sha256",
                table: "crop_conversion_settlements",
                columns: new[] { "ConversionId", "Sha256" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_settlements_ConversionId_Version",
                table: "crop_conversion_settlements",
                columns: new[] { "ConversionId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_settlements_EstimateId",
                table: "crop_conversion_settlements",
                column: "EstimateId");

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_settlements_PublishedById",
                table: "crop_conversion_settlements",
                column: "PublishedById");

            migrationBuilder.AddForeignKey(
                name: "FK_payos_transactions_crop_conversions_CropConversionId",
                table: "payos_transactions",
                column: "CropConversionId",
                principalTable: "crop_conversions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_sensor_channels_crop_conversions_PendingCropConversionId",
                table: "sensor_channels",
                column: "PendingCropConversionId",
                principalTable: "crop_conversions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_sensor_nodes_crop_conversions_PendingCropConversionId",
                table: "sensor_nodes",
                column: "PendingCropConversionId",
                principalTable: "crop_conversions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM crop_conversion_settlements)
                        OR EXISTS (SELECT 1 FROM payos_transactions WHERE "CropConversionId" IS NOT NULL)
                        OR EXISTS (SELECT 1 FROM installation_stock_serials WHERE "CropConversionLineNo" IS NOT NULL)
                        OR EXISTS (SELECT 1 FROM sensor_nodes WHERE "PendingCropConversionId" IS NOT NULL)
                        OR EXISTS (SELECT 1 FROM sensor_channels WHERE "PendingCropConversionId" IS NOT NULL) THEN
                        RAISE EXCEPTION 'B9.5 settlement, payment or equipment history would be lost by this downgrade';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropIndex(name: "IX_crop_conversions_ExecutionDeadlineAt", table: "crop_conversions");
            migrationBuilder.CreateIndex(name: "IX_crop_conversions_ExecutionDeadlineAt", table: "crop_conversions",
                column: "ExecutionDeadlineAt", filter: """ "Status" IN ('ReadyForFieldWork', 'ReadyWithoutFieldWork', 'AwaitingOwnerResult') """);
            migrationBuilder.DropForeignKey(
                name: "FK_payos_transactions_crop_conversions_CropConversionId",
                table: "payos_transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_sensor_channels_crop_conversions_PendingCropConversionId",
                table: "sensor_channels");

            migrationBuilder.DropForeignKey(
                name: "FK_sensor_nodes_crop_conversions_PendingCropConversionId",
                table: "sensor_nodes");

            migrationBuilder.DropTable(
                name: "crop_conversion_settlements");

            migrationBuilder.DropIndex(
                name: "IX_sensor_nodes_PendingCropConversionId",
                table: "sensor_nodes");

            migrationBuilder.DropIndex(
                name: "IX_sensor_channels_PendingCropConversionId",
                table: "sensor_channels");

            migrationBuilder.DropIndex(
                name: "IX_payos_transactions_CropConversionId",
                table: "payos_transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_installation_stock_serial_source",
                table: "installation_stock_serials");

            migrationBuilder.DropCheckConstraint(
                name: "ck_installation_device_fault_source",
                table: "installation_device_faults");

            migrationBuilder.DropColumn(
                name: "PendingCropConversionId",
                table: "sensor_nodes");

            migrationBuilder.DropColumn(
                name: "PendingCropConversionId",
                table: "sensor_channels");

            migrationBuilder.DropColumn(
                name: "EffectiveAt",
                table: "rental_installed_serials");

            migrationBuilder.DropColumn(
                name: "CropConversionId",
                table: "payos_transactions");

            migrationBuilder.DropColumn(
                name: "CropConversionResultHash",
                table: "payos_transactions");

            migrationBuilder.DropColumn(
                name: "CropConversionLineNo",
                table: "installation_stock_serials");

            migrationBuilder.DropColumn(
                name: "CropConversionLineNo",
                table: "installation_device_faults");

            migrationBuilder.DropColumn(
                name: "ReleasedAmountVnd",
                table: "crop_flex_allocations");

            migrationBuilder.DropColumn(
                name: "ResultAcceptedAt",
                table: "crop_conversions");

            migrationBuilder.AddCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions",
                sql: "((\"ZoneExpansionQuoteId\" IS NULL) AND ((num_nonnulls(\"RentalSupplementQuoteId\",\"RentalSupplementFinalQuoteId\") = 0 AND (\r\n  (\"PaymentType\" = 'SITE_VISIT' AND \"ProposalId\" IS NOT NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL AND \"ElectronicRentalId\" IS NULL)\r\n  OR (\"PaymentType\" = 'RENTAL_DEPOSIT' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NOT NULL AND \"RentalStockHoldId\" IS NOT NULL AND \"ElectronicRentalId\" IS NULL)\r\n  OR (\"PaymentType\" = 'RENTAL_BALANCE' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL AND \"ElectronicRentalId\" IS NOT NULL)\r\n)) OR (num_nonnulls(\"ProposalId\",\"RentalProposalId\",\"RentalStockHoldId\",\"ElectronicRentalId\") = 0 AND (\r\n  (\"PaymentType\" = 'SUPPLEMENT_SERVICE' AND \"RentalSupplementQuoteId\" IS NOT NULL AND \"RentalSupplementFinalQuoteId\" IS NULL)\r\n  OR (\"PaymentType\" = 'SUPPLEMENT_RENT' AND \"RentalSupplementQuoteId\" IS NULL AND \"RentalSupplementFinalQuoteId\" IS NOT NULL)\r\n)))) OR (\"PaymentType\" = 'ZONE_EXPANSION_RENT' AND \"ZoneExpansionQuoteId\" IS NOT NULL AND\r\n    num_nonnulls(\"ProposalId\",\"RentalProposalId\",\"RentalStockHoldId\",\"ElectronicRentalId\",\"RentalSupplementQuoteId\",\"RentalSupplementFinalQuoteId\") = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_installation_stock_serial_source",
                table: "installation_stock_serials",
                sql: "num_nonnulls(\"ProposalLineId\",\"RentalSupplementLineId\") <= 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_installation_device_fault_source",
                table: "installation_device_faults",
                sql: "num_nonnulls(\"ProposalLineId\",\"RentalSupplementLineId\") = 1");
        }
    }
}
