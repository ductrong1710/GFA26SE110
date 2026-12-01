using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class Mf03AuditReceiptTests(ApiFactory factory)
{
    private static JobRescheduleRequest Request(Mf03Fixture f, int? serviceId = null) => new() {
        ServiceJobId = serviceId, InstallationJobId = serviceId.HasValue ? null : f.InstallationJobId,
        TechnicianId = f.TechnicianAId, OriginalJobRevision = 1, Reason = "Missing connector",
        EarliestAt = f.Arrival.AddDays(1), OldScheduledAt = f.Arrival, OldScheduledEndAt = f.Arrival.AddHours(2),
        OldDepartureAt = f.Arrival.AddDays(-1), OldReturnAt = f.Arrival.AddDays(1), CreatedAt = DateTimeOffset.UtcNow };

    [Theory]
    [InlineData("neither", "ck_job_reschedule_requests")]
    [InlineData("both", "ck_job_reschedule_requests")]
    [InlineData("revision", "ck_reschedule_revision")]
    [InlineData("reason", "ck_reschedule_reason")]
    [InlineData("old-end", "ck_reschedule_old_schedule")]
    [InlineData("review", "ck_reschedule_review")]
    [InlineData("arrival", "ck_reschedule_new_schedule")]
    public async Task Invalid_reschedule_is_rejected(string invalid, string constraint)
    {
        var f = await Mf03Fixture.CreateAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = new ServiceJob { RentalDeviceAssignmentId = f.AssignmentId, Status = ServiceJobStatus.UNASSIGNED, CreatedAt = DateTimeOffset.UtcNow };
        db.Add(job); await db.SaveChangesAsync(); var request = Request(f);
        switch (invalid)
        {
            case "neither": request.InstallationJobId = null; break;
            case "both": request.ServiceJobId = job.Id; break;
            case "revision": request.OriginalJobRevision = 0; break;
            case "reason": request.Reason = " "; break;
            case "old-end": request.OldScheduledEndAt = request.OldScheduledAt; break;
            case "review": request.Status = JobRescheduleStatus.REJECTED; break;
            case "arrival": request.Status = JobRescheduleStatus.APPROVED; request.ReviewedById = f.AdminId;
                request.ReviewedAt = DateTimeOffset.UtcNow; request.ReviewNote = "Approved"; break;
        }
        db.Add(request);
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(constraint, Assert.IsType<PostgresException>(error.InnerException).ConstraintName);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task One_pending_request_per_job_preserves_reviewed_history(bool service)
    {
        var f = await Mf03Fixture.CreateAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = new ServiceJob { RentalDeviceAssignmentId = f.AssignmentId, Status = ServiceJobStatus.UNASSIGNED, CreatedAt = DateTimeOffset.UtcNow };
        db.Add(job); await db.SaveChangesAsync();
        var first = Request(f, service ? job.Id : null); db.Add(first); await db.SaveChangesAsync();
        db.Add(Request(f, service ? job.Id : null));
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(error.InnerException).SqlState);
        db.ChangeTracker.Clear(); first = await db.JobRescheduleRequests.SingleAsync(x => x.Id == first.Id);
        first.Status = JobRescheduleStatus.APPROVED; first.ReviewedById = f.AdminId; first.ReviewedAt = DateTimeOffset.UtcNow;
        first.ReviewNote = "Return with connector"; first.ScheduledAt = first.EarliestAt; first.ScheduledEndAt = first.EarliestAt.AddHours(2);
        await db.SaveChangesAsync(); db.Add(Request(f, service ? job.Id : null)); await db.SaveChangesAsync();
        var history = await db.JobRescheduleRequests.AsNoTracking().SingleAsync(x => x.Id == first.Id);
        Assert.Equal(f.Arrival, history.OldScheduledAt); Assert.Equal(f.Arrival.AddDays(-1), history.OldDepartureAt);
        Assert.Equal(f.Arrival.AddDays(1), history.ScheduledAt); Assert.Equal(1, history.OriginalJobRevision);
    }

    [Fact]
    public async Task Installation_review_saves_actor_and_old_schedule_with_approved_visit()
    {
        var f = await Mf03Fixture.CreateAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var operations = scope.ServiceProvider.GetRequiredService<IOperationsRepository>();
        var arrival = f.Arrival.AddDays(2);
        await operations.RequestRescheduleAsync(f.TechnicianAId, "installation-jobs", f.InstallationJobId,
            new(1, "Missing connector", arrival, [new("image/jpeg", Convert.ToBase64String([255,216,255,217]))]), default);
        var request = await db.JobRescheduleRequests.SingleAsync(x => x.InstallationJobId == f.InstallationJobId);
        Assert.Equal(1, request.OriginalJobRevision);
        var job = await db.InstallationJobs.SingleAsync(x => x.Id == f.InstallationJobId);
        Assert.Equal(f.Arrival, job.ScheduledAt);
        await operations.ReviewRescheduleAsync(f.AdminId, "installation-jobs", job.Id, request.Id,
            new(job.Revision, true, "Approved return visit", arrival, arrival.AddHours(2), arrival.AddHours(-1), arrival.AddHours(3)), default);
        db.ChangeTracker.Clear();
        request = await db.JobRescheduleRequests.SingleAsync(x => x.Id == request.Id);
        Assert.Equal(JobRescheduleStatus.APPROVED, request.Status); Assert.Equal(f.AdminId, request.ReviewedById);
        Assert.NotNull(request.ReviewedAt); Assert.Equal(f.Arrival, request.OldScheduledAt);
        job = await db.InstallationJobs.Include(x => x.History).SingleAsync(x => x.Id == job.Id);
        Assert.Equal(arrival, job.ScheduledAt);
        var history = Assert.Single(job.History, x => x.Action == InstallationJobAction.RESCHEDULE_APPROVED);
        Assert.Equal(arrival.AddHours(-1), history.DepartureAt); Assert.Equal(arrival.AddHours(3), history.ReturnAt);
    }

    [Fact]
    public async Task Policy_audit_records_actual_before_and_after_update_and_disable()
    {
        var f = await Mf03Fixture.CreateAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var repository = scope.ServiceProvider.GetRequiredService<IMaintenanceScheduleRepository>();
        var request = new MaintenanceScheduleRequest(f.AssignmentId, null, "Original policy", 7, f.Arrival, null, true, 0);
        var row = await repository.SaveAsync(null, f.AdminId, request, DateTimeOffset.UtcNow, default);
        row = await repository.SaveAsync(row.Id, f.AdminId, request with { Policy = "Updated policy", IntervalDays = 14, ExpectedRevision = row.Revision }, DateTimeOffset.UtcNow, default);
        await repository.DisableAsync(row.Id, f.AdminId, row.Revision, DateTimeOffset.UtcNow, default);
        var audit = await db.MaintenanceScheduleHistory.AsNoTracking().Where(x => x.ScheduleId == row.Id).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(3, audit.Length); Assert.Null(audit[0].PreviousSnapshotJson);
        Assert.Equal("Original policy", JsonDocument.Parse(audit[1].PreviousSnapshotJson!).RootElement.GetProperty("Policy").GetString());
        Assert.Equal(14, JsonDocument.Parse(audit[1].SnapshotJson).RootElement.GetProperty("IntervalDays").GetInt32());
        Assert.True(JsonDocument.Parse(audit[2].PreviousSnapshotJson!).RootElement.GetProperty("Enabled").GetBoolean());
        Assert.False(JsonDocument.Parse(audit[2].SnapshotJson).RootElement.GetProperty("Enabled").GetBoolean());
        Assert.All(audit, x => Assert.Equal(f.AdminId, x.UserId));
    }

    [Fact]
    public async Task Concurrent_retry_runs_once_conflicting_payload_and_revoked_scope_cannot_replay()
    {
        var f = await Mf03Fixture.CreateAsync(factory); var key = Guid.NewGuid().ToString("N");
        var marker = "receipt-" + key; var executed = 0;
        async Task<Mf03CommandResult> Run(string hash, bool denyReplay = false)
        {
            await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            return await scope.ServiceProvider.GetRequiredService<IMf03Commands>().RunAsync(f.AdminId, "schema-test", key, hash,
                async () => { Interlocked.Increment(ref executed); var farm = new Farm { Name = marker, CreatedAt = DateTimeOffset.UtcNow };
                    db.Farms.Add(farm); await db.SaveChangesAsync(); return new("{}", 201, farm.Id.ToString()); },
                reference => denyReplay ? throw new AccessDeniedException("Scope revoked") : Task.FromResult(new Mf03CommandResult("{}", 200, reference)), default);
        }
        var results = await Task.WhenAll(Run(new string('A', 64)), Run(new string('A', 64)));
        Assert.Equal(1, executed); Assert.Equal(results[0].Reference, results[1].Reference);
        Assert.All(results, x => Assert.Equal(201, x.StatusCode));
        await Assert.ThrowsAsync<ConflictException>(() => Run(new string('B', 64)));
        await Assert.ThrowsAsync<AccessDeniedException>(() => Run(new string('A', 64), true));
        await using var verify = factory.Services.CreateAsyncScope(); var verifyDb = verify.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await verifyDb.Farms.CountAsync(x => x.Name == marker));
        Assert.Equal(1, await verifyDb.Set<Mf03CommandReceipt>().CountAsync(x => x.RequestKey == key));
    }

    [Fact]
    public async Task Failed_command_rolls_back_side_effect_and_receipt()
    {
        var f = await Mf03Fixture.CreateAsync(factory); var key = Guid.NewGuid().ToString("N"); var marker = "rollback-" + key;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await Assert.ThrowsAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<IMf03Commands>().RunAsync(f.AdminId, "schema-test", key, new string('A', 64),
                async () => { db.Farms.Add(new Farm { Name = marker, CreatedAt = DateTimeOffset.UtcNow }); await db.SaveChangesAsync(); throw new InvalidOperationException("Injected failure"); },
                _ => throw new InvalidOperationException("Unexpected replay"), default));
        }
        await using var verify = factory.Services.CreateAsyncScope(); var verifyDb = verify.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await verifyDb.Farms.AnyAsync(x => x.Name == marker));
        Assert.False(await verifyDb.Set<Mf03CommandReceipt>().AnyAsync(x => x.RequestKey == key));
    }
}
