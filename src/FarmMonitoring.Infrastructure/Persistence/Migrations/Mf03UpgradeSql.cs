namespace FarmMonitoring.Infrastructure.Persistence.Migrations;

// Shared by pre-migration guard and the read-only preflight command/tests.
public static class Mf03UpgradeSql
{
    public const string Blockers = """
        SELECT 'EXECUTED_PLAN' AS code, 'service_plan' AS resource, id
        FROM service_plans WHERE status = 'EXECUTED'
        UNION ALL
        SELECT 'AWAITING_ACCEPTANCE', 'service_job', id FROM service_jobs
        WHERE status IN ('REPORT_SUBMITTED','OWNER_CONFIRMED')
        UNION ALL
        SELECT 'INVALID_APPOINTMENT', 'service_job', id FROM service_jobs
        WHERE technician_id IS NULL OR scheduled_at IS NULL OR scheduled_end_at IS NULL OR scheduled_end_at <= scheduled_at
        UNION ALL
        SELECT 'INVALID_PLAN', 'service_plan', id FROM service_plans
        WHERE total_vnd < 0 OR num_nonnulls(sensor_node_id,uav_id,gateway_id) > 1
        """;

    public const string Guard = "DO $$ BEGIN IF EXISTS (" + Blockers + ") THEN RAISE EXCEPTION 'MF03_UPGRADE_BLOCKED: run read-only preflight and finish or correct legacy work first'; END IF; END $$;";
    public const string DownGuard = """
        DO $$ BEGIN
        IF EXISTS (SELECT 1 FROM service_job_assignments)
           OR EXISTS (SELECT 1 FROM mf03_legacy_plans)
           OR EXISTS (SELECT 1 FROM service_plans)
           OR EXISTS (SELECT 1 FROM service_plan_decisions)
           OR EXISTS (SELECT 1 FROM service_supply_requests)
           OR EXISTS (SELECT 1 FROM job_reschedule_requests)
           OR EXISTS (SELECT 1 FROM mf03_command_receipts)
           OR EXISTS (SELECT 1 FROM maintenance_schedule_history)
           OR EXISTS (SELECT 1 FROM service_jobs WHERE technician_id IS NULL OR scheduled_at IS NULL OR scheduled_end_at IS NULL OR status IN ('UNASSIGNED','ACCEPTED') OR departure_at IS NOT NULL OR return_at IS NOT NULL)
           OR EXISTS (SELECT 1 FROM maintenance_schedules WHERE technician_id IS NULL)
           OR EXISTS (SELECT 1 FROM service_job_history WHERE technician_id IS NULL OR scheduled_at IS NULL OR scheduled_end_at IS NULL OR departure_at IS NOT NULL OR return_at IS NOT NULL)
           OR EXISTS (SELECT 1 FROM installation_jobs WHERE departure_at IS NOT NULL OR return_at IS NOT NULL)
           OR EXISTS (SELECT 1 FROM installation_job_history WHERE departure_at IS NOT NULL OR return_at IS NOT NULL)
           OR EXISTS (SELECT 1 FROM service_reports WHERE plan_id IS NOT NULL)
           OR EXISTS (SELECT 1 FROM service_device_replacements WHERE plan_id IS NOT NULL)
        THEN RAISE EXCEPTION 'MF03_DOWNGRADE_BLOCKED: retained workflow data requires backup restore, not destructive downgrade'; END IF;
        END $$;
        """;
}
