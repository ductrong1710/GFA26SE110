using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class Mf03AssignmentSchemaTests(ApiFactory factory)
{
    private static ServiceJob Job(Mf03Fixture data) => new() {
        RentalDeviceAssignmentId = data.AssignmentId, Type = ServiceJobType.MAINTENANCE,
        Status = ServiceJobStatus.UNASSIGNED, CreatedAt = DateTimeOffset.UtcNow };

    private static ServiceJobAssignment Attempt(Mf03Fixture data, int jobId, int sequence) => new() {
        JobId = jobId, Sequence = sequence, TechnicianId = data.TechnicianAId,
        AssignedById = data.AdminId, AssignedAt = DateTimeOffset.UtcNow,
        ScheduledAt = data.Arrival, ScheduledEndAt = data.Arrival.AddHours(2),
        DepartureAt = data.Arrival.AddDays(-1), ReturnAt = data.Arrival.AddDays(1),
        IsCurrent = true, Decision = ServiceAssignmentDecision.PENDING, Note = "Schema fixture" };

    [Fact]
    public async Task Unassigned_job_and_optional_maintenance_technician_roundtrip()
    {
        var data = await Mf03Fixture.CreateAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = Job(data);
        db.ServiceJobs.Add(job);
        var policy = new MaintenanceSchedule { RentalDeviceAssignmentId = data.AssignmentId,
            Policy = "Await administrator scheduling", IntervalDays = 7, NextDueAt = data.Arrival,
            CreatedById = data.AdminId, UpdatedById = data.AdminId,
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        db.MaintenanceSchedules.Add(policy);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var saved = await db.ServiceJobs.SingleAsync(x => x.Id == job.Id);
        Assert.Equal(ServiceJobStatus.UNASSIGNED, saved.Status);
        Assert.Null(saved.TechnicianId); Assert.Null(saved.ScheduledAt); Assert.Null(saved.ScheduledEndAt);
        Assert.Null(saved.DepartureAt); Assert.Null(saved.ReturnAt);
        Assert.Null((await db.MaintenanceSchedules.SingleAsync(x => x.Id == policy.Id)).TechnicianId);
    }

    [Fact]
    public async Task Rejection_snapshot_survives_next_assignment_and_only_one_current_is_allowed()
    {
        var data = await Mf03Fixture.CreateAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = Job(data); db.ServiceJobs.Add(job); await db.SaveChangesAsync();
        var rejected = Attempt(data, job.Id, 1);
        rejected.Decision = ServiceAssignmentDecision.REJECTED; rejected.IsCurrent = false;
        rejected.DecidedAt = rejected.AssignedAt.AddMinutes(1); rejected.Note = "Cannot travel on this date";
        db.ServiceJobAssignments.Add(rejected); await db.SaveChangesAsync();
        var current = Attempt(data, job.Id, 2); current.TechnicianId = data.TechnicianBId;
        current.ScheduledAt = data.Arrival.AddDays(3); current.ScheduledEndAt = current.ScheduledAt.AddHours(2);
        current.DepartureAt = null; current.ReturnAt = null;
        db.ServiceJobAssignments.Add(current); await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var history = await db.ServiceJobAssignments.Where(x => x.JobId == job.Id).OrderBy(x => x.Sequence).ToArrayAsync();
        Assert.Equal(2, history.Length);
        Assert.Equal(ServiceAssignmentDecision.REJECTED, history[0].Decision);
        Assert.Equal(data.TechnicianAId, history[0].TechnicianId);
        Assert.Equal(data.Arrival, history[0].ScheduledAt);
        Assert.Equal(data.Arrival.AddDays(1), history[0].ReturnAt);
        Assert.Equal("Cannot travel on this date", history[0].Note);
        Assert.Single(history, x => x.IsCurrent);
        db.ServiceJobAssignments.Add(Attempt(data, job.Id, 3));
        var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(duplicate.InnerException).SqlState);
        db.ChangeTracker.Clear();
        var sameSequence = Attempt(data, job.Id, 2); sameSequence.IsCurrent = false;
        db.ServiceJobAssignments.Add(sameSequence);
        var sequence = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(sequence.InnerException).SqlState);
    }

    [Theory]
    [InlineData("sequence", "ck_service_assignment_sequence")]
    [InlineData("end", "ck_service_assignment_schedule")]
    [InlineData("departure", "ck_service_assignment_schedule")]
    [InlineData("return", "ck_service_assignment_schedule")]
    [InlineData("current-rejected", "ck_service_assignment_decision")]
    [InlineData("missing-time", "ck_service_assignment_response")]
    [InlineData("missing-reason", "ck_service_assignment_response")]
    public async Task Invalid_assignment_is_rejected_by_database(string invalid, string constraint)
    {
        var data = await Mf03Fixture.CreateAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = Job(data); db.ServiceJobs.Add(job); await db.SaveChangesAsync();
        var attempt = Attempt(data, job.Id, 1);
        switch (invalid)
        {
            case "sequence": attempt.Sequence = 0; break;
            case "end": attempt.ScheduledEndAt = attempt.ScheduledAt; break;
            case "departure": attempt.DepartureAt = attempt.ScheduledAt.AddMinutes(1); break;
            case "return": attempt.ReturnAt = attempt.ScheduledEndAt.AddMinutes(-1); break;
            case "current-rejected": attempt.Decision = ServiceAssignmentDecision.REJECTED; attempt.DecidedAt = attempt.AssignedAt; break;
            case "missing-time": attempt.Decision = ServiceAssignmentDecision.ACCEPTED; break;
            case "missing-reason": attempt.Decision = ServiceAssignmentDecision.REJECTED; attempt.IsCurrent = false; attempt.DecidedAt = attempt.AssignedAt; attempt.Note = " "; break;
        }
        db.ServiceJobAssignments.Add(attempt);
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var postgres = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal(PostgresErrorCodes.CheckViolation, postgres.SqlState);
        Assert.Equal(constraint, postgres.ConstraintName);
    }
}
