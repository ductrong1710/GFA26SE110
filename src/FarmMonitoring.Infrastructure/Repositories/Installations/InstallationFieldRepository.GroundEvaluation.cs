using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static FarmMonitoring.Domain.Entities.InstallationGroundTestLifecycle;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    private async Task EvaluateSealedGround(InstallationGroundTestSession session, CancellationToken ct)
    {
        var evaluation = await GroundResults(session, ct);
        if (!evaluation.Finalized || !FinishEvaluation(session, evaluation.Passed == evaluation.Sensors.Length,
                TestTimestamp(clock.GetUtcNow())))
            throw new ConflictException("INVALID_GROUND_EVALUATION");
    }

    private async Task<GroundEvaluation> GroundResults(InstallationGroundTestSession session, CancellationToken ct)
    {
        // Derive detail from the original bindings, never from the current farm catalog.
        var scope = Read<GroundScope>(session.SnapshotJson);
        var batches = await db.GroundBatches.AsNoTracking().Where(b => b.SessionId == session.Id &&
                (b.Action == "records" || b.Action == "complete"))
            .Select(b => new { b.RequestId, b.Action, b.ReceiptJson, b.ReceivedAt }).ToArrayAsync(ct);
        var receipts = batches.Where(b => b.Action == "records")
            .ToDictionary(b => b.RequestId, b => Read<string[]>(b.ReceiptJson).ToHashSet(StringComparer.Ordinal));
        var seal = batches.Where(b => b.Action == "complete").ToArray();
        if (seal.Length != (session.SealedAt.HasValue ? 1 : 0) ||
            seal.Length == 1 && seal[0].ReceivedAt != session.SealedAt)
            throw new ConflictException("RECEIPT_MISMATCH");

        var records = await db.GroundRecords.AsNoTracking().Where(r => r.SessionId == session.Id).ToArrayAsync(ct);
        var sources = new List<GroundSource>(records.Length);
        foreach (var record in records)
        {
            var source = Read<GroundSource>(record.PayloadJson);
            if (session.StartedAt is not { } start || record.ReceivedAt < start ||
                record.ReceivedAt > session.CollectionEndedAt || record.ReceivedAt >= session.ExpiresAt ||
                source.RegistrationId != record.RegistrationId || source.Sequence != record.Sequence ||
                InstallationGroundEvidence.SampleKey(source) != record.SampleKey ||
                InstallationGroundEvidence.Hash(source) != record.PayloadHash ||
                !receipts.TryGetValue(record.RequestId, out var batch) || !batch.Contains(record.SampleKey))
                throw new ConflictException("INVALID_GROUND_EVIDENCE");
            InstallationGroundEvidence.Validate(scope, source, start, record.ReceivedAt);
            sources.Add(source);
        }
        return InstallationGroundEvaluation.Evaluate(scope, session, sources,
            seal.Length == 1 ? Read<string[]>(seal[0].ReceiptJson) : null);
    }
}
