using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FarmMonitoring.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261116152540_Mf03RestoreLegacyPlans")]
public sealed class Mf03RestoreLegacyPlans : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        INSERT INTO service_plans
        (id,job_id,old_assignment_id,sensor_node_id,uav_id,gateway_id,technician_id,reviewer_id,
         created_at,reviewed_at,note,review_note,status,price_lines_json,total_vnd,evidence_json,
         version,handling_type,warranty_evidence_json,contract_snapshot_json)
        SELECT p.id,p.job_id,p.old_assignment_id,p.sensor_node_id,p.uav_id,p.gateway_id,p.technician_id,p.reviewer_id,
               p.created_at,p.reviewed_at,p.note,p.review_note,
               CASE WHEN p.status IN ('PROPOSED','APPROVED') THEN 'SUPERSEDED' ELSE p.status END,
               p.price_lines_json,p.total_vnd,p.evidence_json,
               row_number() OVER (PARTITION BY p.job_id ORDER BY p.created_at,p.id)::integer,
               CASE WHEN num_nonnulls(p.sensor_node_id,p.uav_id,p.gateway_id)=1 THEN 'REPLACEMENT'
                    WHEN j.type='MAINTENANCE' THEN 'MAINTENANCE' ELSE 'REPAIR' END,
               '[]'::jsonb,'{}'::jsonb
        FROM mf03_legacy_plans a
        CROSS JOIN LATERAL jsonb_populate_record(NULL::service_plans,a.snapshot) p
        JOIN service_jobs j ON j.id=p.job_id;
        """);
    protected override void Down(MigrationBuilder m) => m.Sql("""
        DO $$ BEGIN IF EXISTS (SELECT 1 FROM service_plans) OR EXISTS (SELECT 1 FROM mf03_legacy_plans) THEN
        RAISE EXCEPTION 'MF03_DOWNGRADE_BLOCKED: versioned plans and archive must be retained'; END IF; END $$;
        """);
}
