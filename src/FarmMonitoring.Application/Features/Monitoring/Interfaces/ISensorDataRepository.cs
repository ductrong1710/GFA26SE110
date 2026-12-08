using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.SensorData;

namespace FarmMonitoring.Application.Interfaces;

public interface ISensorDataRepository
{
    Task<PagedResult<SerialTimeReviewResponse>> PendingTimeReviewsAsync(PageQuery query, CancellationToken ct);
    Task<SerialTimeReviewResponse> TimeReviewAsync(long id, CancellationToken ct);
    Task DecideTimeReviewAsync(long id, Func<SerialTimeReview, Task> decide, CancellationToken ct);
    Task<PagedResult<ArchivedRecordResponse>> UnresolvedAsync(int nodeId, PageQuery query, FarmAccessScope scope, CancellationToken ct);
    Task<PagedResult<ReadingResponse>> ListAsync(ReadingQuery query, int? channelId, FarmAccessScope scope, CancellationToken ct);
    Task<IReadOnlyList<LatestChannelResponse>> LatestAsync(int nodeId, FarmAccessScope scope, CancellationToken ct);
    Task<PagedResult<CollectionAttemptResponse>> AttemptsAsync(int missionId, PageQuery query, CancellationToken ct);
    Task<IReadOnlyList<ZoneComparisonResponse>> CompareAsync(int[] zoneIds, int typeId, DateTimeOffset from, DateTimeOffset to, FarmAccessScope scope, CancellationToken ct);
}
