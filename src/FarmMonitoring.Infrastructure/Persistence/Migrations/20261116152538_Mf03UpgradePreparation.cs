using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FarmMonitoring.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261116152538_Mf03UpgradePreparation")]
public sealed class Mf03UpgradePreparation : Migration
{
    protected override void Up(MigrationBuilder m)
    {
        m.Sql("""
            DO $$ BEGIN IF EXISTS (SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261116152539_Mf03Workflow') THEN
            RAISE EXCEPTION 'MF03_UPGRADE_BLOCKED: this database already ran the draft MF03 migration without preparation; reconcile from a backup first'; END IF; END $$;
            """);
        m.Sql("LOCK TABLE service_jobs, service_plans, service_reports IN ACCESS EXCLUSIVE MODE;");
        m.Sql(Mf03UpgradeSql.Guard);
        // Existing generated migration creates a unique version index before data backfill.
        // Preserve every legacy field independently; restore the same IDs immediately after it.
        m.Sql("""
            CREATE TABLE mf03_legacy_plans (
                plan_id integer PRIMARY KEY, snapshot jsonb NOT NULL,
                archived_at timestamp with time zone NOT NULL DEFAULT CURRENT_TIMESTAMP);
            INSERT INTO mf03_legacy_plans(plan_id,snapshot) SELECT id,to_jsonb(p) FROM service_plans p;
            DELETE FROM service_plans;
            """);
    }
    protected override void Down(MigrationBuilder m) => m.Sql("""
        DO $$ BEGIN IF EXISTS (SELECT 1 FROM mf03_legacy_plans) THEN
        RAISE EXCEPTION 'MF03_DOWNGRADE_BLOCKED: legacy plan archive must be retained'; END IF; END $$;
        DROP TABLE mf03_legacy_plans;
        """);
}
