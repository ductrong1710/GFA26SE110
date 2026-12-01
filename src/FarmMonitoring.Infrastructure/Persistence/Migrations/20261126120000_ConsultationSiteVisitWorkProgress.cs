using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FarmMonitoring.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261126120000_ConsultationSiteVisitWorkProgress")]
public sealed class ConsultationSiteVisitWorkProgress : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "work_status", table: "site_visit_proposals", type: "character varying(32)", maxLength: 32, nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(name: "departed_at", table: "site_visit_proposals", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(name: "arrived_at", table: "site_visit_proposals", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(name: "survey_started_at", table: "site_visit_proposals", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(name: "survey_completed_at", table: "site_visit_proposals", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<string>(name: "arrival_evidence_json", table: "site_visit_proposals", type: "jsonb", nullable: true);
        migrationBuilder.AddCheckConstraint(name: "ck_site_visit_work_status", table: "site_visit_proposals",
            sql: "work_status IS NULL OR work_status IN ('WAITING_DEPARTURE','TRAVELING','SURVEYING','COMPLETED')");
        migrationBuilder.AddCheckConstraint(name: "ck_site_visit_work_timestamps", table: "site_visit_proposals",
            sql: "(departed_at IS NULL OR \"ScheduledAt\" IS NOT NULL) AND (arrived_at IS NULL OR departed_at IS NOT NULL) AND (survey_started_at IS NULL OR arrived_at IS NOT NULL) AND (survey_completed_at IS NULL OR survey_started_at IS NOT NULL)");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(name: "ck_site_visit_work_status", table: "site_visit_proposals");
        migrationBuilder.DropCheckConstraint(name: "ck_site_visit_work_timestamps", table: "site_visit_proposals");
        migrationBuilder.DropColumn(name: "work_status", table: "site_visit_proposals");
        migrationBuilder.DropColumn(name: "departed_at", table: "site_visit_proposals");
        migrationBuilder.DropColumn(name: "arrived_at", table: "site_visit_proposals");
        migrationBuilder.DropColumn(name: "survey_started_at", table: "site_visit_proposals");
        migrationBuilder.DropColumn(name: "survey_completed_at", table: "site_visit_proposals");
        migrationBuilder.DropColumn(name: "arrival_evidence_json", table: "site_visit_proposals");
    }
}
