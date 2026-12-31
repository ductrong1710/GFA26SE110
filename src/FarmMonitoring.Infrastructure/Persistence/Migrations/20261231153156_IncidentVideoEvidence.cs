using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IncidentVideoEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_evidence_image_size",
                table: "evidence_images");

            migrationBuilder.DropCheckConstraint(
                name: "ck_evidence_image_type",
                table: "evidence_images");

            migrationBuilder.AddCheckConstraint(
                name: "ck_evidence_image_size",
                table: "evidence_images",
                sql: "octet_length(content) BETWEEN 4 AND CASE WHEN content_type = 'video/mp4' THEN 10485760 ELSE 2097152 END");

            migrationBuilder.AddCheckConstraint(
                name: "ck_evidence_image_type",
                table: "evidence_images",
                sql: "content_type IN ('image/png', 'image/jpeg') OR (incident_id IS NOT NULL AND content_type = 'video/mp4')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_evidence_image_size",
                table: "evidence_images");

            migrationBuilder.DropCheckConstraint(
                name: "ck_evidence_image_type",
                table: "evidence_images");

            migrationBuilder.AddCheckConstraint(
                name: "ck_evidence_image_size",
                table: "evidence_images",
                sql: "octet_length(content) BETWEEN 4 AND 2097152");

            migrationBuilder.AddCheckConstraint(
                name: "ck_evidence_image_type",
                table: "evidence_images",
                sql: "content_type IN ('image/png', 'image/jpeg')");
        }
    }
}
