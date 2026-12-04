using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InstallationCustomerAcceptance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "installation_acceptances",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    JobId = table.Column<int>(type: "integer", nullable: false),
                    ReportId = table.Column<int>(type: "integer", nullable: false),
                    ReportRevision = table.Column<int>(type: "integer", nullable: false),
                    OpenedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    DecidedById = table.Column<int>(type: "integer", nullable: true),
                    DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ConfirmationText = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CustomerNote = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    OtherIssue = table.Column<bool>(type: "boolean", nullable: false),
                    AffectedSerialIds = table.Column<int[]>(type: "integer[]", nullable: false),
                    ImagesJson = table.Column<string>(type: "jsonb", nullable: true),
                    Resolution = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    ResolvedById = table.Column<int>(type: "integer", nullable: true),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ResolutionNote = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_installation_acceptances", x => x.Id);
                    table.CheckConstraint("ck_installation_acceptance_decision", "(\"Outcome\" = 'Open' AND \"DecidedAt\" IS NULL AND \"DecidedById\" IS NULL) OR (\"Outcome\" IN ('Accepted', 'Disputed') AND \"DecidedAt\" IS NOT NULL AND \"DecidedById\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_installation_acceptances_installation_jobs_JobId",
                        column: x => x.JobId,
                        principalTable: "installation_jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_acceptances_installation_reports_ReportId",
                        column: x => x.ReportId,
                        principalTable: "installation_reports",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_acceptances_users_DecidedById",
                        column: x => x.DecidedById,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_acceptances_users_ResolvedById",
                        column: x => x.ResolvedById,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_installation_acceptances_DecidedById",
                table: "installation_acceptances",
                column: "DecidedById");

            migrationBuilder.CreateIndex(
                name: "IX_installation_acceptances_JobId",
                table: "installation_acceptances",
                column: "JobId",
                unique: true,
                filter: "\"Outcome\" = 'Open'");

            migrationBuilder.CreateIndex(
                name: "IX_installation_acceptances_ReportId",
                table: "installation_acceptances",
                column: "ReportId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_installation_acceptances_ResolvedById",
                table: "installation_acceptances",
                column: "ResolvedById");

            // Keep reports already approved under B09 eligible after upgrade.
            migrationBuilder.Sql("""
                WITH opened AS (
                    INSERT INTO installation_acceptances ("JobId", "ReportId", "ReportRevision", "OpenedAt", "Outcome", "OtherIssue", "AffectedSerialIds")
                    SELECT j.id, r.id, r.revision, r.reviewed_at, 'Open', false, ARRAY[]::integer[]
                    FROM installation_jobs j
                    JOIN installation_requests i ON i.id = j.installation_request_id
                    JOIN LATERAL (
                        SELECT * FROM installation_reports WHERE job_id = j.id ORDER BY revision DESC LIMIT 1
                    ) r ON true
                    WHERE j.status = 'AWAITING_CUSTOMER_ACCEPTANCE' AND i.survey_zone_links_json IS NOT NULL
                        AND r."FieldTripId" IS NOT NULL AND r."FieldComplete" AND r.approved
                        AND r.reviewed_at IS NOT NULL AND r."FieldSnapshotJson" IS NOT NULL
                    RETURNING "JobId"
                )
                INSERT INTO notifications (user_id, channel, subject, message, status, created_at)
                SELECT i.owner_id, 'WEB', 'Mời nghiệm thu lắp đặt',
                    'Nhiệm vụ lắp đặt #' || j.id || ': Mời bạn kiểm tra kết quả lắp đặt và nghiệm thu.', 'UNREAD', CURRENT_TIMESTAMP
                FROM opened o
                JOIN installation_jobs j ON j.id = o."JobId"
                JOIN installation_requests i ON i.id = j.installation_request_id
                JOIN users u ON u.id = i.owner_id AND u.is_active
                WHERE EXISTS (SELECT 1 FROM user_farms f WHERE f.user_id = u.id AND f.farm_id = i.farm_id)
                    AND EXISTS (
                        SELECT 1 FROM user_roles ur JOIN roles r ON r.id = ur.role_id
                        WHERE ur.user_id = u.id AND r.name = 'FarmOwner'
                    )
                    AND NOT EXISTS (
                        SELECT 1 FROM notifications n WHERE n.user_id = u.id AND n.channel = 'WEB'
                            AND n.subject = 'Mời nghiệm thu lắp đặt'
                            AND n.message = 'Nhiệm vụ lắp đặt #' || j.id || ': Mời bạn kiểm tra kết quả lắp đặt và nghiệm thu.'
                    );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "installation_acceptances");
        }
    }
}
