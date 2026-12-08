using FarmMonitoring.Application.Features.Farms;
using System.Globalization;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FluentValidation;

namespace FarmMonitoring.Application.Features.SensorData;

public sealed class SensorDataService(FarmAccessService access, ISensorDataRepository repository, ISensorRepository sensors,
    IValidator<ReadingQuery> queries, IValidator<PageQuery> pages, TimeProvider clock)
{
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
