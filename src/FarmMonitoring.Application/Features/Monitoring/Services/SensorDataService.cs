using FarmMonitoring.Application.Features.Alerts;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Sync;
using FarmMonitoring.Domain.Entities;
using System.Globalization;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FluentValidation;

namespace FarmMonitoring.Application.Features.SensorData;

public sealed class SensorDataService(FarmAccessService access, ISensorDataRepository repository, ISensorRepository sensors,
    IValidator<ReadingQuery> queries, IValidator<PageQuery> pages, TimeProvider clock, OfflineCollectionService offline, AlertService alerts)
{
    public async Task<PagedResult<SerialTimeReviewResponse>> PendingTimeReviewsAsync(PageQuery query, CancellationToken ct)
    {
        await access.EnsureAdministratorAsync(ct);
        await pages.ValidateAndThrowAsync(query, ct);
        return await repository.PendingTimeReviewsAsync(query, ct);
    }

    public async Task<SerialTimeReviewResponse> TimeReviewAsync(long id, CancellationToken ct)
    {
        await access.EnsureAdministratorAsync(ct);
        return await repository.TimeReviewAsync(id, ct);
    }

    public async Task<SerialTimeReviewResponse> DecideTimeReviewAsync(long id, SerialTimeDecisionRequest request, CancellationToken ct)
    {
        var actor = await access.GetScopeAsync(ct);
        if (!actor.IsAdministrator) throw new AccessDeniedException("Cần quyền quản trị viên.");
        var evidence = request.Evidence?.Trim();
        if (string.IsNullOrWhiteSpace(evidence) || evidence.Length > 2000 || evidence.Contains('\0'))
            throw new ValidationException("Nhập bằng chứng MF02/KTV hoặc lý do loại mẫu, tối đa 2.000 ký tự.");
        if (request.Approved is not bool approved || approved != (request.VerifiedCollectedAt is not null))
            throw new ValidationException("Chọn duyệt hoặc loại mẫu. Chỉ nhập thời điểm thu đã xác minh khi duyệt.");
        DateTimeOffset? verified = null;
        if (approved)
        {
            if (!SyncService.TryParseTimestampWithOffset(request.VerifiedCollectedAt, out var time) || time.Ticks % 10 != 0)
                throw new ValidationException("Nhập thời điểm thu có múi giờ Z hoặc ±HH:mm, chính xác đến micro giây.");
            verified = time.ToUniversalTime();
        }

        await repository.DecideTimeReviewAsync(id, async review =>
        {
            var reading = review.Reading;
            if (review.Approved.HasValue)
            {
                if (review.Approved == approved && review.Evidence == evidence &&
                    (!approved || reading.CollectedAt == verified)) return;
                throw new ConflictException("Mẫu đã có quyết định khác. Vui lòng xem lại hồ sơ đối soát.");
            }
            if (verified is { } at)
            {
                if (reading.TimeUncertaintyMilliseconds is not int uncertainty ||
                    at < review.OriginalCollectedAt.AddMilliseconds(-uncertainty) ||
                    at > review.OriginalCollectedAt.AddMilliseconds(uncertainty) || at >= review.RemovedAt || at < reading.MeasuredAt)
                    throw new ValidationException("Thời điểm thu phải nằm trong khoảng sai số, từ lúc đo và trước lúc tháo.");
                if (!await offline.ConfirmCollectionAsync(review, at, ct))
                    throw new ConflictException("Quyền thu tại thời điểm xác minh không còn khớp. Vui lòng đối chiếu bằng chứng MF02/KTV.");
                reading.CollectedAt = at;
                reading.Purpose = SensorReadingPurpose.Operational;
                reading.IsValid = true;
                reading.TimeVerificationStatus = "OFFLINE_TIME_REVIEWED";
                await alerts.EvaluateReadingAsync(reading, ct);
            }
            review.Approved = approved;
            review.Evidence = evidence;
            review.ReviewedById = actor.UserId;
            review.ReviewedAt = clock.GetUtcNow();
        }, ct);
        return await repository.TimeReviewAsync(id, ct);
    }

    public async Task<PagedResult<ArchivedRecordResponse>> UnresolvedAsync(int nodeId, PageQuery query, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(query, ct);
        await access.EnsureAsync(FarmResource.SensorNode, nodeId, ct);
        return await repository.UnresolvedAsync(nodeId, query, await access.GetScopeAsync(ct), ct);
    }
    public async Task<PagedResult<ReadingResponse>> ListAsync(ReadingQuery query, int? channelId, CancellationToken ct)
    {
        await queries.ValidateAndThrowAsync(query, ct);
        if (channelId.HasValue && await sensors.FindChannelAsync(channelId.Value, ct) is null) throw new NotFoundException("Không tìm thấy kênh cảm biến.");
        if (channelId.HasValue && query.SensorChannelId.HasValue && query.SensorChannelId != channelId)
            throw new ValidationException("Bộ lọc kênh không khớp với đường dẫn.");
        await CheckHistoricalFilterAsync(FarmResource.Farm, query.FarmId, ct);
        await CheckHistoricalFilterAsync(FarmResource.Zone, query.ZoneId, ct);
        await CheckHistoricalFilterAsync(FarmResource.SensorNode, query.SensorNodeId, ct);
        await CheckHistoricalFilterAsync(FarmResource.SensorChannel, channelId ?? query.SensorChannelId, ct);
        await access.CheckFilterAsync(FarmResource.Mission, query.MissionId, ct);
        return await repository.ListAsync(query, channelId, await access.GetScopeAsync(ct), ct);
    }
    public async Task<IReadOnlyList<LatestChannelResponse>> LatestAsync(int nodeId, CancellationToken ct)
    {
        await access.EnsureHistoricalSensorReadAsync(FarmResource.SensorNode, nodeId, ct);
        return await repository.LatestAsync(nodeId, await access.GetScopeAsync(ct), ct);
    }
    public async Task<PagedResult<CollectionAttemptResponse>> AttemptsAsync(int missionId, PageQuery query, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(query, ct);
        await access.EnsureAsync(FarmResource.Mission, missionId, ct);
        return await repository.AttemptsAsync(missionId, query, ct);
    }
    public async Task<IReadOnlyList<ZoneComparisonResponse>> CompareAsync(ZoneComparisonQuery query, CancellationToken ct)
    {
        var parts = (query.ZoneIds ?? "").Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length is < 1 or > 20 || parts.Any(x => !int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) || query.SensorTypeId <= 0)
            throw new ValidationException("Cung cấp từ 1 đến 20 mã khu vực dương và một mã loại cảm biến.");
        var ids = parts.Select(x => int.Parse(x, CultureInfo.InvariantCulture)).Distinct().ToArray();
        var to = (query.To ?? clock.GetUtcNow()).ToUniversalTime();
        var from = (query.From ?? (to >= DateTimeOffset.MinValue.AddDays(30) ? to.AddDays(-30) : DateTimeOffset.MinValue)).ToUniversalTime();
        if (from > to || to - from > TimeSpan.FromDays(366)) throw new ValidationException("Khoảng thời gian so sánh phải theo thứ tự và tối đa 366 ngày.");
        foreach (var id in ids) await access.EnsureHistoricalSensorReadAsync(FarmResource.Zone, id, ct);
        return await repository.CompareAsync(ids, query.SensorTypeId, from, to, await access.GetScopeAsync(ct), ct);
    }

    private Task CheckHistoricalFilterAsync(FarmResource resource, int? id, CancellationToken ct) => id.HasValue
        ? access.EnsureHistoricalSensorReadAsync(resource, id.Value, ct)
        : Task.CompletedTask;
}
