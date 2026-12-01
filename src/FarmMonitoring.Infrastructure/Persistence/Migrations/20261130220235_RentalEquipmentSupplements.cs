using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RentalEquipmentSupplements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions");

            migrationBuilder.AddColumn<int>(
                name: "PendingRentalSupplementId",
                table: "sensor_nodes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PendingRentalSupplementId",
                table: "sensor_channels",
                type: "integer",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "device_proposal_id",
                table: "rental_stock_holds",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "rental_supplement_id",
                table: "rental_stock_holds",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RentalSupplementId",
                table: "rental_installed_serials",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RentalSupplementFinalQuoteId",
                table: "payos_transactions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RentalSupplementQuoteId",
                table: "payos_transactions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RentalSupplementLineId",
                table: "installation_stock_serials",
                type: "integer",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "proposal_id",
                table: "installation_requests",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "rental_supplement_id",
                table: "installation_requests",
                type: "integer",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "ProposalLineId",
                table: "installation_device_faults",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "RentalSupplementLineId",
                table: "installation_device_faults",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "rental_supplements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RentalZoneId = table.Column<int>(type: "integer", nullable: false),
                    OwnerId = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    ReviewReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AcceptanceId = table.Column<int>(type: "integer", nullable: true),
                    ActivatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    WarrantyEndsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_supplements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_rental_supplements_electronic_rental_zones_RentalZoneId",
                        column: x => x.RentalZoneId,
                        principalTable: "electronic_rental_zones",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_supplements_installation_acceptances_AcceptanceId",
                        column: x => x.AcceptanceId,
                        principalTable: "installation_acceptances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_supplements_users_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rental_supplement_final_quotes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RequestId = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    AcceptanceId = table.Column<int>(type: "integer", nullable: false),
                    RentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AmountVnd = table.Column<long>(type: "bigint", nullable: false),
                    SnapshotJson = table.Column<string>(type: "jsonb", nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    AcceptedById = table.Column<int>(type: "integer", nullable: true),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Consent = table.Column<string>(type: "text", nullable: true),
                    ConfirmationPdf = table.Column<byte[]>(type: "bytea", nullable: true),
                    PdfSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_supplement_final_quotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_rental_supplement_final_quotes_installation_acceptances_Acc~",
                        column: x => x.AcceptanceId,
                        principalTable: "installation_acceptances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_supplement_final_quotes_rental_supplements_RequestId",
                        column: x => x.RequestId,
                        principalTable: "rental_supplements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_rental_supplement_final_quotes_users_AcceptedById",
                        column: x => x.AcceptedById,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rental_supplement_lines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RequestId = table.Column<int>(type: "integer", nullable: false),
                    ProductId = table.Column<int>(type: "integer", nullable: false),
                    Quantity = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_supplement_lines", x => x.Id);
                    table.CheckConstraint("ck_rental_supplement_quantity", "\"Quantity\" > 0");
                    table.ForeignKey(
                        name: "FK_rental_supplement_lines_public_content_ProductId",
                        column: x => x.ProductId,
                        principalTable: "public_content",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_supplement_lines_rental_supplements_RequestId",
                        column: x => x.RequestId,
                        principalTable: "rental_supplements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "rental_supplement_quotes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RequestId = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    HoldId = table.Column<int>(type: "integer", nullable: false),
                    TermsVersionId = table.Column<int>(type: "integer", nullable: false),
                    SnapshotJson = table.Column<string>(type: "jsonb", nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AcceptedById = table.Column<int>(type: "integer", nullable: true),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Consent = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_supplement_quotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_rental_supplement_quotes_rental_stock_holds_HoldId",
                        column: x => x.HoldId,
                        principalTable: "rental_stock_holds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_supplement_quotes_rental_supplements_RequestId",
                        column: x => x.RequestId,
                        principalTable: "rental_supplements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_rental_supplement_quotes_rental_terms_versions_TermsVersion~",
                        column: x => x.TermsVersionId,
                        principalTable: "rental_terms_versions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_supplement_quotes_users_AcceptedById",
                        column: x => x.AcceptedById,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_sensor_nodes_PendingRentalSupplementId",
                table: "sensor_nodes",
                column: "PendingRentalSupplementId");

            migrationBuilder.CreateIndex(
                name: "IX_sensor_channels_PendingRentalSupplementId",
                table: "sensor_channels",
                column: "PendingRentalSupplementId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_stock_holds_rental_supplement_id",
                table: "rental_stock_holds",
                column: "rental_supplement_id",
                unique: true,
                filter: "status IN ('Temporary', 'Confirmed')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_rental_stock_hold_source",
                table: "rental_stock_holds",
                sql: "(device_proposal_id IS NULL) <> (rental_supplement_id IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_rental_installed_serials_RentalSupplementId",
                table: "rental_installed_serials",
                column: "RentalSupplementId");

            migrationBuilder.CreateIndex(
                name: "IX_payos_transactions_RentalSupplementFinalQuoteId",
                table: "payos_transactions",
                column: "RentalSupplementFinalQuoteId",
                unique: true,
                filter: "\"Status\" IN ('CREATING','PENDING','RECONCILIATION_REQUIRED','SUCCEEDED')");

            migrationBuilder.CreateIndex(
                name: "IX_payos_transactions_RentalSupplementQuoteId",
                table: "payos_transactions",
                column: "RentalSupplementQuoteId",
                unique: true,
                filter: "\"Status\" IN ('CREATING','PENDING','RECONCILIATION_REQUIRED','SUCCEEDED')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions",
                sql: "(num_nonnulls(\"RentalSupplementQuoteId\",\"RentalSupplementFinalQuoteId\") = 0 AND (\n  (\"PaymentType\" = 'SITE_VISIT' AND \"ProposalId\" IS NOT NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL AND \"ElectronicRentalId\" IS NULL)\n  OR (\"PaymentType\" = 'RENTAL_DEPOSIT' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NOT NULL AND \"RentalStockHoldId\" IS NOT NULL AND \"ElectronicRentalId\" IS NULL)\n  OR (\"PaymentType\" = 'RENTAL_BALANCE' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL AND \"ElectronicRentalId\" IS NOT NULL)\n)) OR (num_nonnulls(\"ProposalId\",\"RentalProposalId\",\"RentalStockHoldId\",\"ElectronicRentalId\") = 0 AND (\n  (\"PaymentType\" = 'SUPPLEMENT_SERVICE' AND \"RentalSupplementQuoteId\" IS NOT NULL AND \"RentalSupplementFinalQuoteId\" IS NULL)\n  OR (\"PaymentType\" = 'SUPPLEMENT_RENT' AND \"RentalSupplementQuoteId\" IS NULL AND \"RentalSupplementFinalQuoteId\" IS NOT NULL)\n))");

            migrationBuilder.CreateIndex(
                name: "IX_installation_stock_serials_RentalSupplementLineId",
                table: "installation_stock_serials",
                column: "RentalSupplementLineId");

            migrationBuilder.AddCheckConstraint(
                name: "ck_installation_stock_serial_source",
                table: "installation_stock_serials",
                sql: "num_nonnulls(\"ProposalLineId\",\"RentalSupplementLineId\") <= 1");

            migrationBuilder.CreateIndex(
                name: "IX_installation_requests_rental_supplement_id",
                table: "installation_requests",
                column: "rental_supplement_id",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_installation_request_source",
                table: "installation_requests",
                sql: "(proposal_id IS NULL) <> (rental_supplement_id IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_installation_device_faults_RentalSupplementLineId",
                table: "installation_device_faults",
                column: "RentalSupplementLineId");

            migrationBuilder.AddCheckConstraint(
                name: "ck_installation_device_fault_source",
                table: "installation_device_faults",
                sql: "num_nonnulls(\"ProposalLineId\",\"RentalSupplementLineId\") = 1");

            migrationBuilder.CreateIndex(
                name: "IX_rental_supplement_final_quotes_AcceptanceId",
                table: "rental_supplement_final_quotes",
                column: "AcceptanceId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_supplement_final_quotes_AcceptedById",
                table: "rental_supplement_final_quotes",
                column: "AcceptedById");

            migrationBuilder.CreateIndex(
                name: "IX_rental_supplement_final_quotes_RequestId_Version",
                table: "rental_supplement_final_quotes",
                columns: new[] { "RequestId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_rental_supplement_lines_ProductId",
                table: "rental_supplement_lines",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_supplement_lines_RequestId_ProductId",
                table: "rental_supplement_lines",
                columns: new[] { "RequestId", "ProductId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_rental_supplement_quotes_AcceptedById",
                table: "rental_supplement_quotes",
                column: "AcceptedById");

            migrationBuilder.CreateIndex(
                name: "IX_rental_supplement_quotes_HoldId",
                table: "rental_supplement_quotes",
                column: "HoldId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_supplement_quotes_RequestId_Version",
                table: "rental_supplement_quotes",
                columns: new[] { "RequestId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_rental_supplement_quotes_TermsVersionId",
                table: "rental_supplement_quotes",
                column: "TermsVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_supplements_AcceptanceId",
                table: "rental_supplements",
                column: "AcceptanceId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_supplements_OwnerId",
                table: "rental_supplements",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_supplements_RentalZoneId",
                table: "rental_supplements",
                column: "RentalZoneId",
                unique: true,
                filter: "\"Status\" NOT IN ('Rejected','Cancelled','Activated')");

            migrationBuilder.AddForeignKey(
                name: "FK_installation_device_faults_rental_supplement_lines_RentalSu~",
                table: "installation_device_faults",
                column: "RentalSupplementLineId",
                principalTable: "rental_supplement_lines",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_installation_requests_rental_supplements_rental_supplement_~",
                table: "installation_requests",
                column: "rental_supplement_id",
                principalTable: "rental_supplements",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_installation_stock_serials_rental_supplement_lines_RentalSu~",
                table: "installation_stock_serials",
                column: "RentalSupplementLineId",
                principalTable: "rental_supplement_lines",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_payos_transactions_rental_supplement_final_quotes_RentalSup~",
                table: "payos_transactions",
                column: "RentalSupplementFinalQuoteId",
                principalTable: "rental_supplement_final_quotes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_payos_transactions_rental_supplement_quotes_RentalSupplemen~",
                table: "payos_transactions",
                column: "RentalSupplementQuoteId",
                principalTable: "rental_supplement_quotes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_rental_installed_serials_rental_supplements_RentalSupplemen~",
                table: "rental_installed_serials",
                column: "RentalSupplementId",
                principalTable: "rental_supplements",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_rental_stock_holds_rental_supplements_rental_supplement_id",
                table: "rental_stock_holds",
                column: "rental_supplement_id",
                principalTable: "rental_supplements",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_sensor_channels_rental_supplements_PendingRentalSupplementId",
                table: "sensor_channels",
                column: "PendingRentalSupplementId",
                principalTable: "rental_supplements",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_sensor_nodes_rental_supplements_PendingRentalSupplementId",
                table: "sensor_nodes",
                column: "PendingRentalSupplementId",
                principalTable: "rental_supplements",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM rental_supplements) THEN
                        RAISE EXCEPTION 'Cannot downgrade while rental supplement business records exist.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_installation_device_faults_rental_supplement_lines_RentalSu~",
                table: "installation_device_faults");

            migrationBuilder.DropForeignKey(
                name: "FK_installation_requests_rental_supplements_rental_supplement_~",
                table: "installation_requests");

            migrationBuilder.DropForeignKey(
                name: "FK_installation_stock_serials_rental_supplement_lines_RentalSu~",
                table: "installation_stock_serials");

            migrationBuilder.DropForeignKey(
                name: "FK_payos_transactions_rental_supplement_final_quotes_RentalSup~",
                table: "payos_transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_payos_transactions_rental_supplement_quotes_RentalSupplemen~",
                table: "payos_transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_rental_installed_serials_rental_supplements_RentalSupplemen~",
                table: "rental_installed_serials");

            migrationBuilder.DropForeignKey(
                name: "FK_rental_stock_holds_rental_supplements_rental_supplement_id",
                table: "rental_stock_holds");

            migrationBuilder.DropForeignKey(
                name: "FK_sensor_channels_rental_supplements_PendingRentalSupplementId",
                table: "sensor_channels");

            migrationBuilder.DropForeignKey(
                name: "FK_sensor_nodes_rental_supplements_PendingRentalSupplementId",
                table: "sensor_nodes");

            migrationBuilder.DropTable(
                name: "rental_supplement_final_quotes");

            migrationBuilder.DropTable(
                name: "rental_supplement_lines");

            migrationBuilder.DropTable(
                name: "rental_supplement_quotes");

            migrationBuilder.DropTable(
                name: "rental_supplements");

            migrationBuilder.DropIndex(
                name: "IX_sensor_nodes_PendingRentalSupplementId",
                table: "sensor_nodes");

            migrationBuilder.DropIndex(
                name: "IX_sensor_channels_PendingRentalSupplementId",
                table: "sensor_channels");

            migrationBuilder.DropIndex(
                name: "IX_rental_stock_holds_rental_supplement_id",
                table: "rental_stock_holds");

            migrationBuilder.DropCheckConstraint(
                name: "ck_rental_stock_hold_source",
                table: "rental_stock_holds");

            migrationBuilder.DropIndex(
                name: "IX_rental_installed_serials_RentalSupplementId",
                table: "rental_installed_serials");

            migrationBuilder.DropIndex(
                name: "IX_payos_transactions_RentalSupplementFinalQuoteId",
                table: "payos_transactions");

            migrationBuilder.DropIndex(
                name: "IX_payos_transactions_RentalSupplementQuoteId",
                table: "payos_transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions");

            migrationBuilder.DropIndex(
                name: "IX_installation_stock_serials_RentalSupplementLineId",
                table: "installation_stock_serials");

            migrationBuilder.DropCheckConstraint(
                name: "ck_installation_stock_serial_source",
                table: "installation_stock_serials");

            migrationBuilder.DropIndex(
                name: "IX_installation_requests_rental_supplement_id",
                table: "installation_requests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_installation_request_source",
                table: "installation_requests");

            migrationBuilder.DropIndex(
                name: "IX_installation_device_faults_RentalSupplementLineId",
                table: "installation_device_faults");

            migrationBuilder.DropCheckConstraint(
                name: "ck_installation_device_fault_source",
                table: "installation_device_faults");

            migrationBuilder.DropColumn(
                name: "PendingRentalSupplementId",
                table: "sensor_nodes");

            migrationBuilder.DropColumn(
                name: "PendingRentalSupplementId",
                table: "sensor_channels");

            migrationBuilder.DropColumn(
                name: "rental_supplement_id",
                table: "rental_stock_holds");

            migrationBuilder.DropColumn(
                name: "RentalSupplementId",
                table: "rental_installed_serials");

            migrationBuilder.DropColumn(
                name: "RentalSupplementFinalQuoteId",
                table: "payos_transactions");

            migrationBuilder.DropColumn(
                name: "RentalSupplementQuoteId",
                table: "payos_transactions");

            migrationBuilder.DropColumn(
                name: "RentalSupplementLineId",
                table: "installation_stock_serials");

            migrationBuilder.DropColumn(
                name: "rental_supplement_id",
                table: "installation_requests");

            migrationBuilder.DropColumn(
                name: "RentalSupplementLineId",
                table: "installation_device_faults");

            migrationBuilder.AlterColumn<int>(
                name: "device_proposal_id",
                table: "rental_stock_holds",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "proposal_id",
                table: "installation_requests",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "ProposalLineId",
                table: "installation_device_faults",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_payos_transaction_type_target",
                table: "payos_transactions",
                sql: "(\"PaymentType\" = 'SITE_VISIT' AND \"ProposalId\" IS NOT NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL AND \"ElectronicRentalId\" IS NULL)\nOR (\"PaymentType\" = 'RENTAL_DEPOSIT' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NOT NULL AND \"RentalStockHoldId\" IS NOT NULL AND \"ElectronicRentalId\" IS NULL)\nOR (\"PaymentType\" = 'RENTAL_BALANCE' AND \"ProposalId\" IS NULL AND \"RentalProposalId\" IS NULL AND \"RentalStockHoldId\" IS NULL AND \"ElectronicRentalId\" IS NOT NULL)");
        }
    }
}
