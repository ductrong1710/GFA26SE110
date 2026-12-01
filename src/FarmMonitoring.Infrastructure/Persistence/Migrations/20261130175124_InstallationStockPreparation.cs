using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InstallationStockPreparation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "InstallationStockReportId",
                table: "stock_movements",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "installation_stock_reports",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    JobId = table.Column<int>(type: "integer", nullable: false),
                    HoldId = table.Column<int>(type: "integer", nullable: false),
                    TechnicianId = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    EntriesJson = table.Column<string>(type: "jsonb", nullable: false),
                    Note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReviewedById = table.Column<int>(type: "integer", nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReviewReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_installation_stock_reports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_installation_stock_reports_installation_jobs_JobId",
                        column: x => x.JobId,
                        principalTable: "installation_jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_stock_reports_rental_stock_holds_HoldId",
                        column: x => x.HoldId,
                        principalTable: "rental_stock_holds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_stock_reports_users_ReviewedById",
                        column: x => x.ReviewedById,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_stock_reports_users_TechnicianId",
                        column: x => x.TechnicianId,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "installation_stock_serials",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ReportId = table.Column<int>(type: "integer", nullable: false),
                    InventoryDeviceId = table.Column<int>(type: "integer", nullable: false),
                    ProposalLineId = table.Column<int>(type: "integer", nullable: true),
                    ReleasedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_installation_stock_serials", x => x.Id);
                    table.ForeignKey(
                        name: "FK_installation_stock_serials_installation_stock_reports_Repor~",
                        column: x => x.ReportId,
                        principalTable: "installation_stock_reports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_stock_serials_inventory_devices_InventoryDevic~",
                        column: x => x.InventoryDeviceId,
                        principalTable: "inventory_devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_stock_serials_proposal_lines_ProposalLineId",
                        column: x => x.ProposalLineId,
                        principalTable: "proposal_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_stock_movements_InstallationStockReportId",
                table: "stock_movements",
                column: "InstallationStockReportId");

            migrationBuilder.CreateIndex(
                name: "IX_installation_stock_reports_HoldId",
                table: "installation_stock_reports",
                column: "HoldId");

            migrationBuilder.CreateIndex(
                name: "IX_installation_stock_reports_JobId_Version",
                table: "installation_stock_reports",
                columns: new[] { "JobId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_installation_stock_reports_ReviewedById",
                table: "installation_stock_reports",
                column: "ReviewedById");

            migrationBuilder.CreateIndex(
                name: "IX_installation_stock_reports_Status_SubmittedAt",
                table: "installation_stock_reports",
                columns: new[] { "Status", "SubmittedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_installation_stock_reports_TechnicianId",
                table: "installation_stock_reports",
                column: "TechnicianId");

            migrationBuilder.CreateIndex(
                name: "IX_installation_stock_serials_InventoryDeviceId",
                table: "installation_stock_serials",
                column: "InventoryDeviceId",
                unique: true,
                filter: "\"ReleasedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_installation_stock_serials_ProposalLineId",
                table: "installation_stock_serials",
                column: "ProposalLineId");

            migrationBuilder.CreateIndex(
                name: "IX_installation_stock_serials_ReportId",
                table: "installation_stock_serials",
                column: "ReportId");

            migrationBuilder.AddForeignKey(
                name: "FK_stock_movements_installation_stock_reports_InstallationStoc~",
                table: "stock_movements",
                column: "InstallationStockReportId",
                principalTable: "installation_stock_reports",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_stock_movements_installation_stock_reports_InstallationStoc~",
                table: "stock_movements");

            migrationBuilder.DropTable(
                name: "installation_stock_serials");

            migrationBuilder.DropTable(
                name: "installation_stock_reports");

            migrationBuilder.DropIndex(
                name: "IX_stock_movements_InstallationStockReportId",
                table: "stock_movements");

            migrationBuilder.DropColumn(
                name: "InstallationStockReportId",
                table: "stock_movements");
        }
    }
}
