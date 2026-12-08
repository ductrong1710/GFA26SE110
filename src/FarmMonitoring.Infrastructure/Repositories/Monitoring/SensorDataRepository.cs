using FarmMonitoring.Application.Features.Farms;
using System.Linq.Expressions;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.SensorData;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class SensorDataRepository(AppDbContext db) : ISensorDataRepository
{
    public async Task<PagedResult<ArchivedRecordResponse>> UnresolvedAsync(int nodeId, PageQuery query, FarmAccessScope scope, CancellationToken ct)
    {
        if (!scope.IsAdministrator) return new([], 0, query.Page, query.PageSize);
        var rows = db.ArchivedSensorRecords.AsNoTracking().Where(x => x.SensorNodeId == nodeId);
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToArrayAsync(ct);
        return new(items.Select(x => new ArchivedRecordResponse(x.Id, x.SensorNodeId, x.GatewayId, x.MissionId, x.SourceRecordKey,
            System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(x.PayloadJson), x.ReceivedAt)).ToArray(), count, query.Page, query.PageSize);
    }
    private static readonly Expression<Func<SerialTimeReview, SerialTimeReviewResponse>> ReviewProjection = r =>
        new(r.ReadingId, r.Reading.HistoricalFarmId, r.Reading.HistoricalZoneId, r.Reading.HistoricalSetupId,
            r.Reading.HistoricalSerialId, r.Reading.HistoricalSensorSerial, r.Reading.SensorChannelId,
            r.Reading.HistoricalChannelCode, r.Reading.MissionId, r.Reading.SourceRecordKey, r.Reading.Value,
            r.Reading.MeasuredAt, r.OriginalCollectedAt, r.Reading.TimeUncertaintyMilliseconds!.Value, r.RemovedAt,
            r.Approved, r.Evidence, r.Approved == true ? r.Reading.CollectedAt : null, r.ReviewedById, r.ReviewedAt);

    public async Task<PagedResult<SerialTimeReviewResponse>> PendingTimeReviewsAsync(PageQuery query, CancellationToken ct)
    {
        var pending = db.Set<SerialTimeReview>().AsNoTracking().Where(r => r.Approved == null);
        var count = await pending.CountAsync(ct);
        var items = await pending.OrderBy(r => r.ReadingId).Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize).Select(ReviewProjection).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }

    public async Task<SerialTimeReviewResponse> TimeReviewAsync(long id, CancellationToken ct) =>
        await db.Set<SerialTimeReview>().AsNoTracking().Where(r => r.ReadingId == id)
            .Select(ReviewProjection).SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy mẫu đối soát.");

    public async Task DecideTimeReviewAsync(long id, Func<SerialTimeReview, Task> decide, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var review = await db.Set<SerialTimeReview>()
            .FromSqlInterpolated($"SELECT * FROM serial_time_reviews WHERE reading_id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy mẫu đối soát.");
        await db.Entry(review).Reference(r => r.Reading).LoadAsync(ct);
        await decide(review);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private static readonly Expression<Func<SensorReading, ReadingResponse>> Projection = x => new(x.Id, x.SensorChannelId,
        x.HistoricalSensorNodeId ?? x.SensorChannel.SensorNodeId, x.HistoricalChannelCode ?? x.SensorChannel.ChannelCode, x.SensorChannel.SensorType.Unit, x.GatewayId, x.MissionId,
        x.SourceRecordKey, x.Value, x.MeasuredAt, x.CollectedAt, x.ReceivedAt, x.QualityStatus, x.IsValid, x.ValidationError,
        x.TimeVerificationStatus, x.TimeUncertaintyMilliseconds);
    public async Task<PagedResult<ReadingResponse>> ListAsync(ReadingQuery query, int? channelId, FarmAccessScope scope, CancellationToken ct)
    {
        var pending = FarmAccessQuery.PendingExpansionZoneIds(db);
        var rows = db.SensorReadings.AsNoTracking().Where(x => x.Purpose == SensorReadingPurpose.Operational);
        if (scope.IsAdministrator)
            rows = rows.Where(x => x.HistoricalFarmId == null ? !pending.Contains(x.SensorChannel.SensorNode.ZoneId) :
                x.HistoricalZoneId == null || !pending.Contains(x.HistoricalZoneId.Value));
        else
            rows = rows.Where(x => x.HistoricalOwnerId == scope.UserId && x.HistoricalFarmId != null && x.HistoricalZoneId != null &&
                FarmAccessQuery.AssignedFarmIds(db, scope.UserId).Contains(x.HistoricalFarmId.Value));
        var channel = channelId ?? query.SensorChannelId;
        if (channel.HasValue) rows = rows.Where(x => x.SensorChannelId == channel);
        if (query.SensorNodeId.HasValue) rows = scope.IsAdministrator
            ? rows.Where(x => (x.HistoricalSensorNodeId ?? x.SensorChannel.SensorNodeId) == query.SensorNodeId)
            : rows.Where(x => x.HistoricalSensorNodeId == query.SensorNodeId);
        if (query.FarmId.HasValue) rows = scope.IsAdministrator
            ? rows.Where(x => (x.HistoricalFarmId ?? x.SensorChannel.SensorNode.Zone.FarmId) == query.FarmId)
            : rows.Where(x => x.HistoricalFarmId == query.FarmId);
        if (query.ZoneId.HasValue) rows = scope.IsAdministrator
            ? rows.Where(x => (x.HistoricalZoneId ?? x.SensorChannel.SensorNode.ZoneId) == query.ZoneId)
            : rows.Where(x => x.HistoricalZoneId == query.ZoneId);
        if (query.MissionId.HasValue) rows = rows.Where(x => x.MissionId == query.MissionId);
        if (query.From.HasValue) { var from = query.From.Value.ToUniversalTime(); rows = rows.Where(x => x.MeasuredAt >= from); }
        if (query.To.HasValue) { var to = query.To.Value.ToUniversalTime(); rows = rows.Where(x => x.MeasuredAt <= to); }
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(x => x.MeasuredAt).ThenByDescending(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).Select(Projection).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }
    public async Task<IReadOnlyList<LatestChannelResponse>> LatestAsync(int nodeId, FarmAccessScope scope, CancellationToken ct)
    {
        if (!scope.IsAdministrator)
        {
            var owned = await db.SensorReadings.AsNoTracking().Where(x => x.HistoricalOwnerId == scope.UserId &&
                    x.HistoricalFarmId != null && FarmAccessQuery.AssignedFarmIds(db, scope.UserId).Contains(x.HistoricalFarmId.Value) &&
                    x.HistoricalSensorNodeId == nodeId && x.Purpose == SensorReadingPurpose.Operational && x.IsValid &&
                    !db.SensorReadings.Any(other => other.HistoricalOwnerId == scope.UserId && other.HistoricalSensorNodeId == nodeId &&
                        other.HistoricalFarmId != null && FarmAccessQuery.AssignedFarmIds(db, scope.UserId).Contains(other.HistoricalFarmId.Value) &&
                        other.HistoricalChannelCode == x.HistoricalChannelCode && other.Purpose == SensorReadingPurpose.Operational && other.IsValid &&
                        (other.MeasuredAt > x.MeasuredAt || other.MeasuredAt == x.MeasuredAt && other.Id > x.Id)))
                .OrderBy(x => x.SensorChannelId).Select(Projection).ToArrayAsync(ct);
            return owned.Select(x => new LatestChannelResponse(x.SensorChannelId, x.ChannelCode, x.Unit, x)).ToArray();
        }
        var channels = await db.SensorChannels.AsNoTracking().Where(x => x.SensorNodeId == nodeId && x.PendingRentalSupplementId == null && x.PendingCropConversionId == null).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.ChannelCode, x.SensorType.Unit }).ToArrayAsync(ct);
        var readings = await db.SensorReadings.AsNoTracking().Where(x => x.SensorChannel.SensorNodeId == nodeId && x.IsValid &&
            x.Purpose == SensorReadingPurpose.Operational &&
            !db.SensorReadings.Any(other => other.SensorChannelId == x.SensorChannelId && other.IsValid &&
                other.Purpose == SensorReadingPurpose.Operational &&
                (other.MeasuredAt > x.MeasuredAt || (other.MeasuredAt == x.MeasuredAt && other.Id > x.Id)))).Select(Projection).ToArrayAsync(ct);
        return channels.Select(x => new LatestChannelResponse(x.Id, x.ChannelCode, x.Unit, readings.SingleOrDefault(r => r.SensorChannelId == x.Id))).ToArray();
    }
    public async Task<PagedResult<CollectionAttemptResponse>> AttemptsAsync(int missionId, PageQuery query, CancellationToken ct)
    {
        var rows = db.CollectionAttempts.AsNoTracking().Where(x => x.MissionId == missionId);
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(x => x.StartedAt).ThenByDescending(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new CollectionAttemptResponse(x.Id, x.MissionId, x.MissionTargetId, x.GatewayId, x.AttemptNo, x.StartedAt, x.FinishedAt, x.Status, x.RecordsReceived, x.ErrorCode, x.ErrorMessage)).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }
    public async Task<IReadOnlyList<ZoneComparisonResponse>> CompareAsync(int[] zoneIds, int typeId, DateTimeOffset from, DateTimeOffset to, FarmAccessScope scope, CancellationToken ct)
    {
        var type = await db.SensorTypes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == typeId, ct) ?? throw new NotFoundException("Không tìm thấy loại cảm biến.");
        var zones = await db.Zones.AsNoTracking().Where(x => zoneIds.Contains(x.Id)).OrderBy(x => x.Id).Select(x => new { x.Id, x.Name }).ToArrayAsync(ct);
        if (zones.Length != zoneIds.Length) throw new NotFoundException("Không tìm thấy một trong các khu vực đã chọn.");
        var readings = db.SensorReadings.AsNoTracking().Where(x => x.IsValid && x.Purpose == SensorReadingPurpose.Operational &&
            x.SensorChannel.SensorTypeId == typeId && x.MeasuredAt >= from && x.MeasuredAt <= to);
        if (scope.IsAdministrator)
            readings = readings.Where(x => zoneIds.Contains(x.HistoricalZoneId ?? x.SensorChannel.SensorNode.ZoneId));
        else
            readings = readings.Where(x => x.HistoricalOwnerId == scope.UserId && x.HistoricalZoneId != null && zoneIds.Contains(x.HistoricalZoneId.Value) &&
                x.HistoricalFarmId != null && FarmAccessQuery.AssignedFarmIds(db, scope.UserId).Contains(x.HistoricalFarmId.Value));
        var summaries = await readings.GroupBy(x => scope.IsAdministrator ? x.HistoricalZoneId ?? x.SensorChannel.SensorNode.ZoneId : x.HistoricalZoneId!.Value)
            .Select(g => new { ZoneId = g.Key, Count = g.LongCount(), Min = g.Min(x => x.Value), Max = g.Max(x => x.Value), Average = g.Average(x => x.Value) }).ToArrayAsync(ct);
        return zones.Select(z => { var s = summaries.SingleOrDefault(x => x.ZoneId == z.Id); return new ZoneComparisonResponse(z.Id, z.Name, typeId, type.Unit, from, to, s?.Count ?? 0, s?.Min, s?.Max, s?.Average); }).ToArray();
    }
}
