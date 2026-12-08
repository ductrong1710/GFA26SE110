using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Mf03MaterialDisposition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "service_material_dispositions",
                columns: table => new
                {
                    request_id = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    actor_id = table.Column<int>(type: "integer", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_material_dispositions", x => x.request_id);
                    table.ForeignKey(
                        name: "FK_service_material_dispositions_service_material_requests_req~",
                        column: x => x.request_id,
                        principalTable: "service_material_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_material_dispositions_users_actor_id",
                        column: x => x.actor_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_service_material_dispositions_actor_id",
                table: "service_material_dispositions",
                column: "actor_id");

            // Use the recorded closing decision for jobs completed before this migration.
            migrationBuilder.Sql("""
                INSERT INTO service_material_dispositions (request_id, kind, actor_id, recorded_at, reason)
                SELECT r.id,
                    CASE WHEN r.status = 'Issued' THEN 'ReconciliationRequired' ELSE 'JobClosedCancellation' END,
                    h.user_id, h.created_at,
                    CASE WHEN r.status = 'Issued' THEN 'Công việc đã đóng. Cần đối soát serial đã xuất.'
                         ELSE 'Công việc đã đóng. Hủy phiếu vật tư chưa xuất.' END
                FROM service_material_requests r
                JOIN service_jobs j ON j.id = r.job_id AND j.status = 'CLOSED'
                JOIN LATERAL (
                    SELECT user_id, created_at FROM service_job_history
                    WHERE job_id = j.id AND action = 'CLOSED' ORDER BY id DESC LIMIT 1
                ) h ON TRUE
                WHERE r.status <> 'Cancelled';

                UPDATE service_material_serials s SET released_at = d.recorded_at
                FROM service_material_dispositions d
                WHERE s.request_id = d.request_id AND d.kind = 'JobClosedCancellation' AND s.released_at IS NULL;

                UPDATE service_material_requests r
                SET status = CASE WHEN d.kind = 'JobClosedCancellation' THEN 'Cancelled' ELSE r.status END,
                    revision = r.revision + 1
                FROM service_material_dispositions d WHERE r.id = d.request_id;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM service_material_dispositions) THEN
                        RAISE EXCEPTION 'Không thể hạ phiên bản khi đã có lịch sử hủy hoặc đối soát vật tư.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "service_material_dispositions");
        }
    }
}
