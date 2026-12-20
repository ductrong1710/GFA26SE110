using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Reports;

public sealed class ReportService(FarmAccessService access, IReportRepository repository, IValidator<PageQuery> pages, TimeProvider clock)
{
    public async Task<DashboardOverview> DashboardAsync(int? farmId, CancellationToken ct)
    {
        await access.CheckFilterAsync(FarmResource.Farm, farmId, ct);
        return await repository.DashboardAsync(await access.GetScopeAsync(ct), farmId, ct);
    }
    public async Task<PagedResult<SensorReportRow>> SensorsAsync(ReportQuery query, CancellationToken ct) =>
        await repository.SensorsAsync(query, await Period(query, ct, checkCurrentScope: false), await access.GetScopeAsync(ct), ct);
    public async Task<PagedResult<MissionReportRow>> MissionsAsync(ReportQuery query, CancellationToken ct)
    {
        if (query.ZoneId.HasValue || query.SensorTypeId.HasValue) throw new ValidationException("Báo cáo nhiệm vụ hỗ trợ lọc theo nông trại và ngày.");
        return await repository.MissionsAsync(query, await Period(query, ct), await access.GetScopeAsync(ct), ct);
    }
    public async Task<PagedResult<AlertReportRow>> AlertsAsync(ReportQuery query, CancellationToken ct)
    {
        if (query.SensorTypeId.HasValue) throw new ValidationException("Báo cáo cảnh báo không hỗ trợ lọc theo loại cảm biến.");
        var period = await Period(query, ct);
        await EnsureHistoricalAccessAsync(query, ct);
        // The default end time is taken after historical authorization, as before.
        if (query.To is null) period = DateRange(query);
        return await repository.AlertsAsync(query, period, await access.GetScopeAsync(ct), ct);
    }
    public async Task<PagedResult<DeviceReportRow>> DevicesAsync(DeviceReportQuery query, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(query, ct);
        if (query.DeviceType is not (null or "SENSOR_NODE" or "UAV" or "GATEWAY")) throw new ValidationException("Loại thiết bị không hợp lệ.");
        await access.CheckFilterAsync(FarmResource.Farm, query.FarmId, ct);
        return await repository.DevicesAsync(query, await access.GetScopeAsync(ct), ct);
    }
    private async Task<ReportPeriod> Period(ReportQuery query, CancellationToken ct, bool checkCurrentScope = true)
    {
        await pages.ValidateAndThrowAsync(query, ct);
        if (query.FarmId <= 0 || query.ZoneId <= 0 || query.SensorTypeId <= 0) throw new ValidationException("Mã định danh dùng để lọc phải là số dương.");
        if (checkCurrentScope)
        {
            await access.CheckFilterAsync(FarmResource.Farm, query.FarmId, ct);
            await access.CheckFilterAsync(FarmResource.Zone, query.ZoneId, ct);
        }
        else
            await EnsureHistoricalAccessAsync(query, ct);
        return DateRange(query);
    }

    private ReportPeriod DateRange(ReportQuery query)
    {
        var to = (query.To ?? clock.GetUtcNow()).ToUniversalTime();
        var from = (query.From ?? (to >= DateTimeOffset.MinValue.AddDays(30) ? to.AddDays(-30) : DateTimeOffset.MinValue)).ToUniversalTime();
        if (from > to || to - from > TimeSpan.FromDays(366)) throw new ValidationException("Khoảng thời gian báo cáo phải theo thứ tự và tối đa 366 ngày.");
        return new(from, to);
    }

    private async Task EnsureHistoricalAccessAsync(ReportQuery query, CancellationToken ct)
    {
        if (query.FarmId is int farmId) await access.EnsureHistoricalSensorReadAsync(FarmResource.Farm, farmId, ct);
        if (query.ZoneId is int zoneId) await access.EnsureHistoricalSensorReadAsync(FarmResource.Zone, zoneId, ct);
    }
}
