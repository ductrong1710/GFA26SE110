using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RentalAdjustments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "rental_adjustments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ConsultationId = table.Column<int>(type: "integer", nullable: false),
                    SourceProposalId = table.Column<int>(type: "integer", nullable: false),
                    SourceReportId = table.Column<int>(type: "integer", nullable: false),
                    DraftReportId = table.Column<int>(type: "integer", nullable: true),
                    RequestedBy = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    RequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rental_adjustments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_rental_adjustments_consultations_ConsultationId",
                        column: x => x.ConsultationId,
                        principalTable: "consultations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_adjustments_device_proposals_SourceProposalId",
                        column: x => x.SourceProposalId,
                        principalTable: "device_proposals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_adjustments_online_consultation_reports_DraftReportId",
                        column: x => x.DraftReportId,
                        principalTable: "online_consultation_reports",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_adjustments_online_consultation_reports_SourceReport~",
                        column: x => x.SourceReportId,
                        principalTable: "online_consultation_reports",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rental_adjustments_users_RequestedBy",
                        column: x => x.RequestedBy,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_rental_adjustments_ConsultationId",
                table: "rental_adjustments",
                column: "ConsultationId",
                unique: true,
                filter: "\"Status\" <> 'COMPLETED'");

            migrationBuilder.CreateIndex(
                name: "IX_rental_adjustments_DraftReportId",
                table: "rental_adjustments",
                column: "DraftReportId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_adjustments_RequestedBy",
                table: "rental_adjustments",
                column: "RequestedBy");

            migrationBuilder.CreateIndex(
                name: "IX_rental_adjustments_SourceProposalId",
                table: "rental_adjustments",
                column: "SourceProposalId");

            migrationBuilder.CreateIndex(
                name: "IX_rental_adjustments_SourceReportId",
                table: "rental_adjustments",
                column: "SourceReportId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "rental_adjustments");
        }
    }
}
