using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using static FarmMonitoring.Domain.Entities.InstallationGroundTestLifecycle;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    private int GroundWindowMinutes => groundSettings?["InstallationGroundTest:WindowMinutes"] is not string value
        ? 15 : int.TryParse(value, out var minutes) && minutes > 0 ? minutes
        : throw new InvalidOperationException("InstallationGroundTest:WindowMinutes must be a positive integer.");

    private IQueryable<InstallationGroundTestSession> OpenGround => db.GroundSessions.Where(s =>
        s.State == GroundTestState.PREPARED || s.State == GroundTestState.RUNNING || s.State == GroundTestState.SYNCING && s.SealedAt == null);

    private async Task<T> GroundTransaction<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Match the installation writer lock order. All ground session transitions share this boundary.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7040501)", ct);
        await FlightReservation.LockAsync(db, ct);
        try
        {
            var result = await action();
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return result;
        }
        catch (DbUpdateException error) when (error.InnerException is Npgsql.PostgresException { SqlState: "23505" })
        {
            throw new ConflictException("GROUND_TEST_CONFLICT");
        }
    }

    private static int[] Selection(int[]? ids)
    {
        if (ids is not { Length: > 0 and <= 20 } || ids.Any(i => i <= 0) || ids.Distinct().Count() != ids.Length)
            throw new ValidationException("INVALID_TARGET_SELECTION");
        return ids.Order().ToArray();
    }

    private static int[] Selected(InstallationGroundTestSession s) =>
        Read<GroundScope>(s.SnapshotJson).Targets.Select(t => t.SensorGatewaySerialId).ToArray();

    private async Task<Scope> GroundTechnician(int jobId, int actor, CancellationToken ct)
    {
        var scope = await ScopeAsync(jobId, actor, true, ct);
        if (!scope.Technician) throw AccessDeniedException.OutsideScope();
        return scope;
    }

    private async Task<GroundReadiness> RefreshGround(InstallationGroundTestSession session, CancellationToken ct)
    {
        if (!Active(session.State) && session.State != GroundTestState.VERIFIED)
            return Block(session.Reason ?? "SESSION_CLOSED");
        var now = clock.GetUtcNow();
        if (Active(session.State) && !session.SealedAt.HasValue && now >= session.ExpiresAt)
        {
            Close(session, GroundTestState.EXPIRED, now, "SESSION_EXPIRED");
            return Block("SESSION_EXPIRED");
        }
        GroundReadiness check;
        try
        {
            var scope = await GroundTechnician(session.JobId, session.TechnicianId, ct);
            check = await GroundScopeAsync(scope, Selected(session), ct);
        }
        catch (Exception ex) when (ex is AccessDeniedException or NotFoundException or ConflictException)
        {
            check = Block("ASSIGNMENT_OR_SCOPE_CHANGED");
        }
        if (check.Scope != null && Write(check.Scope) == Write(Read<GroundScope>(session.SnapshotJson)))
        {
            // Older Testing builds sealed without grading. Only reconcile them
            // under the original scope and with the current ACKs.
            if (session.State == GroundTestState.SYNCING && session.SealedAt.HasValue && check.CanStart)
                await EvaluateSealedGround(session, ct);
            return check;
        }
        var reason = check.Scope is null ? check.Blockers[0] : "SNAPSHOT_CHANGED";
        Close(session, GroundTestState.INVALIDATED, now, reason);
        return Block(reason);
    }

    private async Task<GroundSessionView> GroundView(InstallationGroundTestSession s, GroundReadiness check, CancellationToken ct,
        bool includeEvaluation = false)
    {
        var keys = await db.GroundRecords.Where(r => r.SessionId == s.Id).OrderBy(r => r.SampleKey)
            .Select(r => r.SampleKey).ToArrayAsync(ct);
        return new(s.Id, s.ExecutionId, s.JobId, s.State.ToString(), s.Reason, s.CreatedAt, s.ExpiresAt,
            s.StartedAt, s.CollectionEndedAt, s.SealedAt, s.ClosedAt, check.Scope != null &&
            (Active(s.State) || s.State == GroundTestState.VERIFIED),
            s.State == GroundTestState.RUNNING && check.CanStart && clock.GetUtcNow() < s.ExpiresAt,
            check.Blockers, Read<GroundScope>(s.SnapshotJson), keys, s.RetryOf,
            includeEvaluation && !(s.State == GroundTestState.SYNCING && s.SealedAt.HasValue)
                ? await GroundResults(s, ct) : null);
    }

    private async Task<bool> BusyGround(int pi, CancellationToken ct)
    {
        var active = await OpenGround.SingleOrDefaultAsync(s => s.GatewayId == pi, ct);
        if (active is null) return false;
        await RefreshGround(active, ct);
        await db.SaveChangesAsync(ct);
        return Active(active.State);
    }

    public Task<GroundReadiness> ReadinessAsync(int jobId, int actor, int[] serials, CancellationToken ct) =>
        GroundTransaction(async () =>
        {
            var scope = await GroundTechnician(jobId, actor, ct);
            if (serials.Length == 0)
                serials = await Configurations.Where(x => x.JobId == jobId && x.SupersededAt == null)
                    .Select(x => x.SensorGatewaySetup.StockSerialId).ToArrayAsync(ct);
            if (serials.Length == 0) return Block("CLUSTER_REQUIRED");
            var result = await GroundScopeAsync(scope, Selection(serials), ct);
            return result.Scope != null && await BusyGround(result.Scope.GatewayId, ct) ? Block("SESSION_ACTIVE") : result;
        }, ct);

    public Task<GroundSessionView> PrepareGroundAsync(int jobId, int actor, PrepareGroundTest input, Guid? retryOf, CancellationToken ct) =>
        GroundTransaction(async () =>
        {
            var scope = await GroundTechnician(jobId, actor, ct);
            if (input.ExecutionId == Guid.Empty) throw new ValidationException("EXECUTION_REQUIRED");
            var ids = Selection(input.SensorGatewaySerialIds);
            var prior = await db.GroundSessions.SingleOrDefaultAsync(s => s.ExecutionId == input.ExecutionId, ct);
            if (prior != null)
            {
                if (prior.JobId != jobId || prior.TechnicianId != actor || prior.Revision != input.ExpectedRevision ||
                    prior.RetryOf != retryOf || !Selected(prior).SequenceEqual(ids)) throw new ConflictException("EXECUTION_REUSED");
                return await GroundView(prior, await RefreshGround(prior, ct), ct);
            }
            Require(scope, false, input.ExpectedRevision);
            if (retryOf.HasValue)
            {
                var old = await db.GroundSessions.SingleOrDefaultAsync(s => s.Id == retryOf && s.JobId == jobId, ct)
                    ?? throw new NotFoundException("SESSION_NOT_FOUND");
                await RefreshGround(old, ct);
                if ((Active(old.State) && !old.SealedAt.HasValue) || !Selected(old).SequenceEqual(ids)) throw new ConflictException("RETRY_SCOPE_CHANGED");
                await db.SaveChangesAsync(ct);
            }
            var check = await GroundScopeAsync(scope, ids, ct);
            var snapshot = check.Scope ?? throw new ConflictException(check.Blockers[0]);
            if (await BusyGround(snapshot.GatewayId, ct)) throw new ConflictException("SESSION_ACTIVE");
            var now = TestTimestamp(clock.GetUtcNow());
            var session = new InstallationGroundTestSession
            {
                Id = Guid.NewGuid(), ExecutionId = input.ExecutionId, JobId = jobId, TripId = snapshot.TripId,
                TechnicianId = actor, GatewayId = snapshot.GatewayId, Revision = input.ExpectedRevision,
                RetryOf = retryOf, SnapshotJson = Write(snapshot), CreatedAt = now, ExpiresAt = now.AddMinutes(GroundWindowMinutes)
            };
            db.GroundSessions.Add(session);
            return await GroundView(session, check, ct);
        }, ct);

    public Task<GroundSessionView[]> GroundHistoryAsync(int jobId, int actor, Guid? id, GroundVersion? cancel, CancellationToken ct) =>
        GroundTransaction(async () =>
        {
            var scope = await GroundTechnician(jobId, actor, ct);
            var rows = await db.GroundSessions.Where(s => s.JobId == jobId && (!id.HasValue || s.Id == id))
                .OrderByDescending(s => s.CreatedAt).ToArrayAsync(ct);
            if (id.HasValue && rows.Length == 0) throw new NotFoundException("SESSION_NOT_FOUND");
            var result = new List<GroundSessionView>();
            foreach (var row in rows)
            {
                var check = await RefreshGround(row, ct);
                if (cancel != null)
                {
                    Require(scope, false, cancel.ExpectedRevision);
                    if (id != row.Id || cancel.ExecutionId != row.ExecutionId) throw new ConflictException("EXECUTION_MISMATCH");
                    if (row.SealedAt.HasValue) throw new ConflictException("EVIDENCE_SEALED");
                    Close(row, GroundTestState.CANCELLED, clock.GetUtcNow(), "TECHNICIAN_CANCELLED");
                }
                result.Add(await GroundView(row, check, ct, includeEvaluation: id.HasValue && cancel == null));
            }
            return result.ToArray();
        }, ct);

    public Task<GroundSessionView?> PollGroundAsync(int gatewayId, Guid? id, CancellationToken ct) =>
        GroundTransaction<GroundSessionView?>(async () =>
        {
            var row = await (id.HasValue ? db.GroundSessions.Where(s => s.Id == id) : OpenGround)
                .SingleOrDefaultAsync(s => s.GatewayId == gatewayId, ct);
            if (row == null) return null;
            var check = await RefreshGround(row, ct);
            if (!id.HasValue && !Active(row.State)) return null;
            return await GroundView(row, check, ct);
        }, ct);
}
