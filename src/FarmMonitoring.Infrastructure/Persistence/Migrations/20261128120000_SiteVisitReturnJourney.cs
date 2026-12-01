using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FarmMonitoring.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261128120000_SiteVisitReturnJourney")]
public sealed class SiteVisitReturnJourney : Migration
{
    private const string Table = "site_visit_proposals";
    private const string StatusConstraint = "ck_site_visit_work_status";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>("survey_duration_minutes", Table, nullable: true);
        migrationBuilder.AddColumn<decimal>("return_duration_seconds", Table, nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>("expected_return_at", Table, nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>("return_started_at", Table, nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>("returned_at", Table, nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>("affected_at", Table, nullable: true);
        migrationBuilder.AddColumn<int>("work_engineer_id", Table, nullable: true);
        migrationBuilder.AddColumn<string>("work_issue", Table, nullable: true, maxLength: 1000);
        migrationBuilder.AddColumn<int>("inherited_payment_proposal_id", Table, nullable: true);
        migrationBuilder.DropCheckConstraint(StatusConstraint, Table);
        migrationBuilder.AddCheckConstraint(StatusConstraint, Table, "work_status IS NULL OR work_status IN ('WAITING_DEPARTURE','TRAVELING','SURVEYING','WAITING_RETURN','RETURNING','COMPLETED')");
        migrationBuilder.AddCheckConstraint("ck_site_visit_return_timestamps", Table,
            "(return_started_at IS NULL OR (departed_at IS NOT NULL AND return_started_at >= departed_at)) AND (returned_at IS NULL OR (return_started_at IS NOT NULL AND returned_at >= return_started_at))");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint("ck_site_visit_return_timestamps", Table);
        migrationBuilder.DropCheckConstraint(StatusConstraint, Table);
        migrationBuilder.Sql("UPDATE site_visit_proposals SET work_status = 'SURVEYING' WHERE work_status IN ('WAITING_RETURN','RETURNING')");
        migrationBuilder.AddCheckConstraint(StatusConstraint, Table, "work_status IS NULL OR work_status IN ('WAITING_DEPARTURE','TRAVELING','SURVEYING','COMPLETED')");
        migrationBuilder.DropColumn("survey_duration_minutes", Table);
        migrationBuilder.DropColumn("return_duration_seconds", Table);
        migrationBuilder.DropColumn("expected_return_at", Table);
        migrationBuilder.DropColumn("return_started_at", Table);
        migrationBuilder.DropColumn("returned_at", Table);
        migrationBuilder.DropColumn("affected_at", Table);
        migrationBuilder.DropColumn("work_engineer_id", Table);
        migrationBuilder.DropColumn("work_issue", Table);
        migrationBuilder.DropColumn("inherited_payment_proposal_id", Table);
    }
}
