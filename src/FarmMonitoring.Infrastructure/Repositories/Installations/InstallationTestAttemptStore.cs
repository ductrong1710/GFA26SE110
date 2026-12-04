using System.Text.Json;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class InstallationTestAttemptStore(AppDbContext db)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<bool> TransitionAsync(int attemptId, Func<InstallationTestAttempt, InstallationTestLifecycle, bool> transition,
        CancellationToken ct) => await TransitionVerifiedAsync(attemptId, (attempt, lifecycle) => Task.FromResult(transition(attempt, lifecycle)), ct);

    public async Task<bool> TransitionVerifiedAsync(int attemptId, Func<InstallationTestAttempt, InstallationTestLifecycle, Task<bool>> transition,
        CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        var rows = await db.Set<InstallationTestAttempt>().FromSqlInterpolated(
            $"SELECT *, xmin FROM installation_test_attempts WHERE \"Id\" = {attemptId} FOR UPDATE").ToListAsync(ct);
        if (rows.SingleOrDefault() is not { } attempt) return false;
        var requests = JsonSerializer.Deserialize<InstallationTestSyncRequest[]>(attempt.SyncHistoryJson, Json)
            ?? throw new InvalidOperationException("Installation test sync history is missing.");
        var lifecycle = InstallationTestLifecycle.Restore(attempt.State, attempt.FlightStartedAt, attempt.FlightEndedAt, requests);
        if (!await transition(attempt, lifecycle)) return false;

        attempt.State = lifecycle.State;
        attempt.FlightStartedAt = lifecycle.FlightStartedAt;
        attempt.FlightEndedAt = lifecycle.FlightEndedAt;
        attempt.SyncDeadlineAt = lifecycle.State == InstallationTestState.Syncing ? lifecycle.Requests.LastOrDefault()?.DeadlineAt : null;
        attempt.SyncHistoryJson = JsonSerializer.Serialize(lifecycle.Requests, Json);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task ExpireDueRequestsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var ids = await db.Set<InstallationTestAttempt>().AsNoTracking()
            .Where(attempt => attempt.SyncDeadlineAt <= now).OrderBy(attempt => attempt.SyncDeadlineAt)
            .Take(100).Select(attempt => attempt.Id).ToArrayAsync(ct);
        foreach (var id in ids)
        {
            await TransitionAsync(id, (_, lifecycle) => lifecycle.ExpireSync(now), ct);
            db.ChangeTracker.Clear();
        }
    }
}
