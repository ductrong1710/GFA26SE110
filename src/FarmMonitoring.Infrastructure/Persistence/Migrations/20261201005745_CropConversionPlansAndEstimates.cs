using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CropConversionPlansAndEstimates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_rental_stock_hold_source",
                table: "rental_stock_holds");

            migrationBuilder.DropCheckConstraint(
                name: "ck_installation_request_source",
                table: "installation_requests");

            migrationBuilder.AddColumn<int>(
                name: "crop_conversion_id",
                table: "rental_stock_holds",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "crop_conversion_estimate_id",
                table: "installation_requests",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CancellationReason",
                table: "crop_conversions",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CancelledAt",
                table: "crop_conversions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CancelledById",
                table: "crop_conversions",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "crop_conversion_plans",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ConversionId = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    AuthorId = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    SurveyReportId = table.Column<int>(type: "integer", nullable: false),
                    SnapshotJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReviewedById = table.Column<int>(type: "integer", nullable: true),
                    ReviewReason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_crop_conversion_plans", x => x.Id);
                    table.ForeignKey(
                        name: "FK_crop_conversion_plans_crop_conversions_ConversionId",
                        column: x => x.ConversionId,
                        principalTable: "crop_conversions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_crop_conversion_plans_online_consultation_reports_SurveyRep~",
                        column: x => x.SurveyReportId,
                        principalTable: "online_consultation_reports",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_crop_conversion_plans_users_AuthorId",
                        column: x => x.AuthorId,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_crop_conversion_plans_users_ReviewedById",
                        column: x => x.ReviewedById,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "crop_conversion_estimates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ConversionId = table.Column<int>(type: "integer", nullable: false),
                    PlanId = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    HoldId = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SnapshotJson = table.Column<string>(type: "text", nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    AcceptedById = table.Column<int>(type: "integer", nullable: true),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Consent = table.Column<string>(type: "text", nullable: true),
                    CloseReason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_crop_conversion_estimates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_crop_conversion_estimates_crop_conversion_plans_PlanId",
                        column: x => x.PlanId,
                        principalTable: "crop_conversion_plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_crop_conversion_estimates_crop_conversions_ConversionId",
                        column: x => x.ConversionId,
                        principalTable: "crop_conversions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_crop_conversion_estimates_rental_stock_holds_HoldId",
                        column: x => x.HoldId,
                        principalTable: "rental_stock_holds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_crop_conversion_estimates_users_AcceptedById",
                        column: x => x.AcceptedById,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_rental_stock_holds_crop_conversion_id",
                table: "rental_stock_holds",
                column: "crop_conversion_id",
                unique: true,
                filter: "status IN ('Temporary', 'Confirmed')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_rental_stock_hold_source",
                table: "rental_stock_holds",
                sql: "num_nonnulls(device_proposal_id, rental_supplement_id, crop_conversion_id) = 1");

            migrationBuilder.CreateIndex(
                name: "IX_installation_requests_crop_conversion_estimate_id",
                table: "installation_requests",
                column: "crop_conversion_estimate_id",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_installation_request_source",
                table: "installation_requests",
                sql: "num_nonnulls(proposal_id, rental_supplement_id, crop_conversion_estimate_id) = 1");

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversions_CancelledById",
                table: "crop_conversions",
                column: "CancelledById");

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_estimates_AcceptedById",
                table: "crop_conversion_estimates",
                column: "AcceptedById");

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_estimates_ConversionId",
                table: "crop_conversion_estimates",
                column: "ConversionId",
                unique: true,
                filter: " \"Status\" IN ('Offered', 'Accepted') ");

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_estimates_ConversionId_Version",
                table: "crop_conversion_estimates",
                columns: new[] { "ConversionId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_estimates_ExpiresAt",
                table: "crop_conversion_estimates",
                column: "ExpiresAt",
                filter: " \"Status\" = 'Offered' ");

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_estimates_HoldId",
                table: "crop_conversion_estimates",
                column: "HoldId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_estimates_PlanId",
                table: "crop_conversion_estimates",
                column: "PlanId");

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_plans_AuthorId",
                table: "crop_conversion_plans",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_plans_ConversionId_Version",
                table: "crop_conversion_plans",
                columns: new[] { "ConversionId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_plans_ReviewedById",
                table: "crop_conversion_plans",
                column: "ReviewedById");

            migrationBuilder.CreateIndex(
                name: "IX_crop_conversion_plans_SurveyReportId",
                table: "crop_conversion_plans",
                column: "SurveyReportId");

            migrationBuilder.AddForeignKey(
                name: "FK_crop_conversions_users_CancelledById",
                table: "crop_conversions",
                column: "CancelledById",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_installation_requests_crop_conversion_estimates_crop_conver~",
                table: "installation_requests",
                column: "crop_conversion_estimate_id",
                principalTable: "crop_conversion_estimates",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_rental_stock_holds_crop_conversions_crop_conversion_id",
                table: "rental_stock_holds",
                column: "crop_conversion_id",
                principalTable: "crop_conversions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_crop_conversions_users_CancelledById",
                table: "crop_conversions");

            migrationBuilder.DropForeignKey(
                name: "FK_installation_requests_crop_conversion_estimates_crop_conver~",
                table: "installation_requests");

            migrationBuilder.DropForeignKey(
                name: "FK_rental_stock_holds_crop_conversions_crop_conversion_id",
                table: "rental_stock_holds");

            migrationBuilder.DropTable(
                name: "crop_conversion_estimates");

            migrationBuilder.DropTable(
                name: "crop_conversion_plans");

            migrationBuilder.DropIndex(
                name: "IX_rental_stock_holds_crop_conversion_id",
                table: "rental_stock_holds");

            migrationBuilder.DropCheckConstraint(
                name: "ck_rental_stock_hold_source",
                table: "rental_stock_holds");

            migrationBuilder.DropIndex(
                name: "IX_installation_requests_crop_conversion_estimate_id",
                table: "installation_requests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_installation_request_source",
                table: "installation_requests");

            migrationBuilder.DropIndex(
                name: "IX_crop_conversions_CancelledById",
                table: "crop_conversions");

            migrationBuilder.DropColumn(
                name: "crop_conversion_id",
                table: "rental_stock_holds");

            migrationBuilder.DropColumn(
                name: "crop_conversion_estimate_id",
                table: "installation_requests");

            migrationBuilder.DropColumn(
                name: "CancellationReason",
                table: "crop_conversions");

            migrationBuilder.DropColumn(
                name: "CancelledAt",
                table: "crop_conversions");

            migrationBuilder.DropColumn(
                name: "CancelledById",
                table: "crop_conversions");

            migrationBuilder.AddCheckConstraint(
                name: "ck_rental_stock_hold_source",
                table: "rental_stock_holds",
                sql: "(device_proposal_id IS NULL) <> (rental_supplement_id IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_installation_request_source",
                table: "installation_requests",
                sql: "(proposal_id IS NULL) <> (rental_supplement_id IS NULL)");
        }
    }
}
