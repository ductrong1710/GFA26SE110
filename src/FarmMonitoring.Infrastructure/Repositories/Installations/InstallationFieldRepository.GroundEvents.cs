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
    public async Task<GroundResponse> GroundEventAsync(int gatewayId, Guid id, string action, GroundCommand input, CancellationToken ct)
    {
        if (input.ExecutionId == Guid.Empty || input.RequestId == Guid.Empty ||
            input.EndCollection && action != "records" || (input.Records != null) != (action == "records") ||
            (input.ReceiptKeys != null) != (action == "complete") || (input.ErrorCode != null) != (action == "failure") ||
            input.ErrorCode is not null && input.ErrorCode is not ("CLOCK_UNSYNCED" or "NODE_OFFLINE" or "CONFIGURATION_CHANGED"
                or "QUEUE_BLOCKED_BY_OLDER_RECORDS" or "SENSOR_TIMEOUT" or "STORAGE_FAILURE" or "IDENTITY_MISMATCH" or "NO_DATA"))
            throw new ValidationException("INVALID_GROUND_EVENT");
        var hash = InstallationGroundEvidence.Hash(new { action, input });
        var response = await GroundTransaction<GroundResponse?>(async () =>
        {
            var session = await db.GroundSessions.SingleOrDefaultAsync(s => s.Id == id && s.GatewayId == gatewayId, ct)
                ?? throw new NotFoundException("SESSION_NOT_FOUND");
            if (session.ExecutionId != input.ExecutionId) throw new ConflictException("EXECUTION_MISMATCH");
            var check = await RefreshGround(session, ct);
            var prior = await db.GroundBatches.SingleOrDefaultAsync(b => b.SessionId == id && b.RequestId == input.RequestId, ct);
            if (prior != null)
            {
                if (hash != prior.PayloadHash) throw new ConflictException("REQUEST_REUSED");
                return new(await GroundView(session, check, ct), prior.RequestId, hash, Read<string[]>(prior.ReceiptJson));
            }
            if (!Active(session.State)) return null;
            if (!check.CanStart && action != "failure") throw new ConflictException(check.Blockers[0]);
            var now = TestTimestamp(clock.GetUtcNow());
            if (!Apply(session, input.EndCollection ? "end-collection" : action, now, input.ErrorCode))
            {
                if (!Active(session.State)) return null;
                throw new ConflictException("INVALID_TRANSITION");
            }
            string[] keys = [];
            if (input.Records is { } records)
                keys = await AcceptGroundRecords(session, check.Scope!, input.RequestId, records, now, ct);
            if (input.ReceiptKeys is { } submitted)
            {
                keys = await db.GroundRecords.Where(r => r.SessionId == id).Select(r => r.SampleKey).ToArrayAsync(ct);
                if (keys.Length == 0 || submitted.Length != keys.Length || !keys.ToHashSet().SetEquals(submitted))
                    throw new ConflictException("RECEIPT_MISMATCH");
            }
            db.GroundBatches.Add(new()
            {
                SessionId = id, RequestId = input.RequestId, Action = action, PayloadHash = hash,
                ReceivedAt = now, ReceiptJson = Write(keys)
            });
            await db.SaveChangesAsync(ct);
            // The batch, seal and verdict commit together in GroundTransaction.
            if (action == "complete") await EvaluateSealedGround(session, ct);
            return new(await GroundView(session, check, ct), input.RequestId, hash, keys);
        }, ct);
        // The invalidation/expiry must be durable even though the API returns a conflict.
        return response ?? throw new ConflictException("SESSION_CLOSED");
    }

    private async Task<string[]> AcceptGroundRecords(InstallationGroundTestSession session, GroundScope scope,
        Guid requestId, GroundSource[] records, DateTimeOffset now, CancellationToken ct)
    {
        if (records.Length is < 1 or > 10 || records.Any(r => r == null))
            throw new ValidationException("INVALID_BATCH");
        var keys = records.Select(InstallationGroundEvidence.SampleKey).ToArray();
        if (keys.Distinct().Count() != keys.Length) throw new ConflictException("DUPLICATE_SAMPLE");
        var existing = await db.GroundRecords.Where(r => keys.Contains(r.SampleKey)).ToDictionaryAsync(r => r.SampleKey, ct);
        foreach (var record in records)
        {
            InstallationGroundEvidence.Validate(scope, record, session.StartedAt!.Value, now);
            var key = InstallationGroundEvidence.SampleKey(record);
            var hash = InstallationGroundEvidence.Hash(record);
            if (existing.TryGetValue(key, out var prior))
            {
                if (prior.SessionId != session.Id || prior.PayloadHash != hash) throw new ConflictException("SOURCE_REUSED");
                continue;
            }
            db.GroundRecords.Add(new()
            {
                SessionId = session.Id, RequestId = requestId, RegistrationId = record.RegistrationId,
                Sequence = record.Sequence, SampleKey = key, PayloadHash = hash, PayloadJson = Write(record), ReceivedAt = now
            });
        }
        return keys;
    }
}
