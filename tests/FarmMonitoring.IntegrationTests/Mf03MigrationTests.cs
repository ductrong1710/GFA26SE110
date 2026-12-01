using System.Diagnostics;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class Mf03MigrationTests
{
    private const string Previous = "20261115100000_SiteVisitOffices";
    private static async Task<(int JobId, int AssignmentId, int ActorId)> Seed(ApiFactory factory, AppDbContext db, string status = "ASSIGNED")
    {
        var now = DateTimeOffset.UtcNow;
        var farm = new Farm { Name = "Upgrade fixture", CreatedAt = now };
        var uav = new Uav { Code = Guid.NewGuid().ToString("N"), Name = "Legacy UAV", CreatedAt = now };
        var gateway = new Gateway { Code = Guid.NewGuid().ToString("N"), Name = "Legacy gateway", GatewayType = "ESP32", CreatedAt = now };
        db.AddRange(farm, uav, gateway); await db.SaveChangesAsync();
        await factory.AssignFarmAsync(farm.Id, "owner@example.com"); await factory.SeedRentalAsync(farm.Id, uav.Id, gateway.Id);
        var assignment = await db.RentalDeviceAssignments.SingleAsync(x => x.UavId == uav.Id);
        var actor = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
        var at = now.AddDays(7); var end = at.AddHours(2);
        var job = await db.Database.SqlQuery<int>($"INSERT INTO service_jobs (rental_device_assignment_id,type,technician_id,scheduled_at,scheduled_end_at,status,revision,created_at) VALUES ({assignment.Id},'REPAIR',{actor},{at},{end},{status},7,{now}) RETURNING id AS \"Value\"").AsAsyncEnumerable().SingleAsync();
        return (job, assignment.Id, actor);
    }
    private static ValueTask<int> AddPlan(AppDbContext db, (int JobId, int AssignmentId, int ActorId) fixture, string status) =>
        db.Database.SqlQuery<int>($"INSERT INTO service_plans (job_id,old_assignment_id,technician_id,created_at,note,status,price_lines_json,total_vnd,evidence_json) VALUES ({fixture.JobId},{fixture.AssignmentId},{fixture.ActorId},{DateTimeOffset.UtcNow},'Legacy diagnosis',{status},'[{{\"name\":\"Labour\",\"quantity\":1}}]'::jsonb,125000,'{{\"proof\":\"historical evidence\"}}'::jsonb) RETURNING id AS \"Value\"").AsAsyncEnumerable().SingleAsync();

    [Fact]
    public async Task Upgrade_preserves_multiple_plan_versions_and_does_not_invent_acceptance()
    {
        await using var factory = new ApiFactory { InitialMigration = Previous }; await factory.InitializeAsync();
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var fixture = await Seed(factory, db); var rejected = await AddPlan(db, fixture, "REJECTED"); var approved = await AddPlan(db, fixture, "APPROVED");
        await PreflightScript(factory, true);
        await db.GetService<IMigrator>().MigrateAsync(); db.ChangeTracker.Clear();
        var plans = await db.ServicePlans.Where(x => x.JobId == fixture.JobId).OrderBy(x => x.Version).ToArrayAsync();
        Assert.Equal(new[] { rejected, approved }, plans.Select(x => x.Id)); Assert.Equal(new[] { 1, 2 }, plans.Select(x => x.Version));
        Assert.Equal(ServicePlanStatus.REJECTED, plans[0].Status); Assert.Equal(ServicePlanStatus.SUPERSEDED, plans[1].Status);
        Assert.All(plans, x => { Assert.Null(x.OwnerApprovedAt); Assert.Null(x.ExecutedAt); Assert.Equal(125000m, x.TotalVnd); Assert.Contains("historical evidence", x.EvidenceJson); });
        Assert.Equal(2, await db.Database.SqlQuery<int>($"SELECT count(*)::integer AS \"Value\" FROM mf03_legacy_plans WHERE plan_id IN ({rejected},{approved})").SingleAsync());
        var job = await db.ServiceJobs.SingleAsync(x => x.Id == fixture.JobId); Assert.Equal(7, job.Revision); Assert.Equal(ServiceJobStatus.ASSIGNED, job.Status);
        var attempt = await db.ServiceJobAssignments.SingleAsync(x => x.JobId == fixture.JobId);
        Assert.True(attempt.IsLegacyImport); Assert.True(attempt.IsCurrent); Assert.Equal(ServiceAssignmentDecision.PENDING, attempt.Decision);
        Assert.Null(attempt.DecidedAt); Assert.Null(attempt.AssignedById);
        Assert.Empty(await db.ServicePlanDecisions.Where(x => x.PlanId == approved || x.PlanId == rejected).ToArrayAsync());
        var downgrade = await Assert.ThrowsAsync<PostgresException>(() => db.GetService<IMigrator>().MigrateAsync(Previous));
        Assert.Contains("MF03_DOWNGRADE_BLOCKED", downgrade.MessageText);
        Assert.Equal(2, await db.ServicePlans.CountAsync(x => x.JobId == fixture.JobId));
        await db.GetService<IMigrator>().MigrateAsync(); Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    [Theory]
    [InlineData("EXECUTED", "IN_PROGRESS")]
    [InlineData("REJECTED", "REPORT_SUBMITTED")]
    [InlineData("REJECTED", "OWNER_CONFIRMED")]
    public async Task Unsafe_cutover_is_blocked_without_changing_old_schema_or_data(string planStatus, string jobStatus)
    {
        await using var factory = new ApiFactory { InitialMigration = Previous }; await factory.InitializeAsync();
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var fixture = await Seed(factory, db, jobStatus); var plan = await AddPlan(db, fixture, planStatus);
        await PreflightScript(factory, false);
        var failure = await Assert.ThrowsAsync<PostgresException>(() => db.GetService<IMigrator>().MigrateAsync());
        Assert.Contains("MF03_UPGRADE_BLOCKED", failure.MessageText);
        Assert.Equal(planStatus, await db.Database.SqlQuery<string>($"SELECT status AS \"Value\" FROM service_plans WHERE id={plan}").SingleAsync());
        Assert.DoesNotContain("20261116152538_Mf03UpgradePreparation", await db.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task Closed_job_and_report_are_preserved_and_empty_database_can_roundtrip()
    {
        await using var factory = new ApiFactory { InitialMigration = Previous }; await factory.InitializeAsync();
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var fixture = await Seed(factory, db, "CLOSED"); await AddPlan(db, fixture, "APPLIED");
        var now = DateTimeOffset.UtcNow;
        var reportId = await db.Database.SqlQuery<int>($"INSERT INTO service_reports (job_id,revision,technician_id,cause,work,components,test_results,notes,connectivity_passed,operation_passed,created_at,approved,paperwork_json) VALUES ({fixture.JobId},1,{fixture.ActorId},'Fault','Repair','Connector','Passed','Keep original',true,true,{now},true,'[{{\"evidence\":\"signed handover\"}}]'::jsonb) RETURNING id AS \"Value\"").AsAsyncEnumerable().SingleAsync();
        await db.GetService<IMigrator>().MigrateAsync();
        var report = await db.ServiceReports.SingleAsync(x => x.Id == reportId); Assert.True(report.Approved);
        Assert.Contains("signed handover", report.PaperworkJson); Assert.Null(report.PlanId);
        var attempt = await db.ServiceJobAssignments.SingleAsync(x => x.JobId == fixture.JobId);
        Assert.False(attempt.IsCurrent); Assert.Equal(ServiceAssignmentDecision.LEGACY, attempt.Decision); Assert.Null(attempt.DecidedAt);
        await using var empty = new ApiFactory { SeedAccounts = false }; await empty.InitializeAsync();
        await using var emptyScope = empty.Services.CreateAsyncScope(); var emptyDb = emptyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        await emptyDb.GetService<IMigrator>().MigrateAsync(Previous); await emptyDb.GetService<IMigrator>().MigrateAsync();
        Assert.Empty(await emptyDb.Database.GetPendingMigrationsAsync());
    }

    private static async Task PreflightScript(ApiFactory factory, bool pass)
    {
        if (!OperatingSystem.IsWindows()) return; // SQL migration assertions above remain portable.
        var bin = Environment.GetEnvironmentVariable("TEST_POSTGRES_BIN");
        if (string.IsNullOrWhiteSpace(bin)) return; // Direct dotnet runs need not provide Windows tooling.
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "scripts", "Test-Mf03Upgrade.ps1"))) root = root.Parent;
        Assert.NotNull(root);
        var connection = new NpgsqlConnectionStringBuilder(factory.ConnectionString);
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(root.FullName,"scripts","Test-Mf03Upgrade.ps1"), "-PostgresBin", bin, "-Database", connection.Database!, "-Username", connection.Username!, "-Server", connection.Host!, "-Port", connection.Port.ToString() }) start.ArgumentList.Add(argument);
        start.Environment["PGPASSWORD"] = connection.Password;
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await process.WaitForExitAsync(timeout.Token); var output = await stdout + await stderr;
        Assert.True((process.ExitCode == 0) == pass, output);
        Assert.Contains(pass ? "preflight passed" : "MF03_UPGRADE_BLOCKED", output);
    }
}
