using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Mf03LegacyAssignmentImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "assigned_by_id",
                table: "service_job_assignments",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<bool>(
                name: "is_legacy_import",
                table: "service_job_assignments",
                type: "boolean",
                nullable: false,
                defaultValue: false);
            migrationBuilder.Sql("""
                INSERT INTO service_job_assignments
                (job_id,sequence,technician_id,is_current,decision,assigned_by_id,assigned_at,note,
                 scheduled_at,scheduled_end_at,departure_at,return_at,is_legacy_import)
                SELECT j.id,1,j.technician_id,j.status <> 'CLOSED',
                       CASE WHEN j.status='ASSIGNED' THEN 'PENDING' ELSE 'LEGACY' END,
                       h.user_id,COALESCE(h.created_at,j.created_at),
                       'Imported legacy assignment; acceptance was not recorded.',
                       j.scheduled_at,j.scheduled_end_at,j.departure_at,j.return_at,true
                FROM service_jobs j
                LEFT JOIN LATERAL (SELECT user_id,created_at FROM service_job_history
                    WHERE job_id=j.id AND action IN ('ASSIGNED','REASSIGNED','REOPENED') ORDER BY id DESC LIMIT 1) h ON true
                WHERE j.technician_id IS NOT NULL AND j.scheduled_at IS NOT NULL AND j.scheduled_end_at > j.scheduled_at
                  AND NOT EXISTS (SELECT 1 FROM service_job_assignments a WHERE a.job_id=j.id);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Mf03UpgradeSql.DownGuard);
            migrationBuilder.DropColumn(
                name: "is_legacy_import",
                table: "service_job_assignments");

            migrationBuilder.AlterColumn<int>(
                name: "assigned_by_id",
                table: "service_job_assignments",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
