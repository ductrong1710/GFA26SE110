using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class FarmRepository(AppDbContext db) : IFarmRepository
{
    public async Task<PagedResult<FarmResponse>> ListFarmsAsync(PageQuery query, FarmAccessScope scope, CancellationToken ct)
    {
        var rows = db.Farms.AsNoTracking().ForFarms(db, scope, x => x.Id);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            rows = rows.Where(x => x.Name.ToLower().Contains(term));
        }
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderBy(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new FarmResponse(x.Id, x.Name, x.Description, x.Latitude, x.Longitude, x.IsActive, x.CreatedAt, x.UpdatedAt, BoundaryGeometry.Deserialize(x.BoundaryGeoJson))).ToArrayAsync(ct);
        if (items.Length != 0)
        {
            if (!scope.IsAdministrator)
            {
                var ids = items.Select(x => x.Id).ToArray();
                var pending = await FarmAccessQuery.AwaitingActivation(db, scope.UserId, DateTimeOffset.UtcNow)
                    .Where(id => ids.Contains(id)).Distinct().ToArrayAsync(ct);
                if (pending.Length > 0)
                {
                    var devices = await (from setup in db.Set<InstallationDeviceSetup>().AsNoTracking()
                        let job = setup.StockSerial.Report.Job
                        let request = job.InstallationRequest
                        join product in db.Set<InventoryDeviceType>() on setup.StockSerial.Device.ProductId equals product.Id
                        where request.OwnerId == scope.UserId && pending.Contains(request.FarmId) &&
                            setup.ReleasedAt == null && setup.StockSerial.ReleasedAt == null &&
                            db.Set<InstallationAcceptance>().Where(a => a.JobId == job.Id).OrderByDescending(a => a.Id)
                                .Select(a => a.Outcome == InstallationAcceptanceOutcome.Accepted).FirstOrDefault()
                        select new { request.FarmId, Device = new SupportDevicePreview(setup.Id, setup.ZoneId,
                            product.Title, setup.StockSerial.Device.DeviceCode) }).ToArrayAsync(ct);
                    items = items.Select(f => pending.Contains(f.Id) ? f with { AwaitingActivation = true,
                        SupportDevices = devices.Where(d => d.FarmId == f.Id).Select(d => d.Device).ToArray() } : f).ToArray();
                }
            }
            var policies = await BoundaryPoliciesAsync(items.Select(x => x.Id).ToArray(), ct);
            items = items.Select(x => policies.TryGetValue(x.Id, out var state)
                ? WithBoundaryPolicy(x, state, scope.IsAdministrator) : x).ToArray();
        }
        return new(items, count, query.Page, query.PageSize);
    }

    public async Task<PagedResult<ZoneResponse>> ListZonesAsync(int farmId, PageQuery query, CancellationToken ct)
    {
        var pending = FarmAccessQuery.PendingExpansionZoneIds(db);
        var rows = db.Zones.AsNoTracking().Where(x => x.FarmId == farmId && !pending.Contains(x.Id));
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            rows = rows.Where(x => x.Name.ToLower().Contains(term));
        }
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderBy(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new ZoneResponse(x.Id, x.FarmId, x.Name, x.Description, x.CenterLatitude, x.CenterLongitude, x.CreatedAt, x.UpdatedAt, BoundaryGeometry.Deserialize(x.BoundaryGeoJson))).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }

    public Task<Farm?> FindFarmAsync(int id, CancellationToken ct) => db.Farms.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<Zone?> FindZoneAsync(int id, CancellationToken ct) => db.Zones.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<string?[]> GetZoneBoundariesAsync(int farmId, CancellationToken ct) =>
        db.Zones.AsNoTracking().Where(x => x.FarmId == farmId && x.BoundaryGeoJson != null).Select(x => x.BoundaryGeoJson).ToArrayAsync(ct);
    private static FarmResponse WithBoundaryPolicy(FarmResponse farm, (bool Reference, bool Locked) state, bool admin)
    {
        var reference = !farm.IsActive && state.Reference;
        return !admin && reference
            ? farm with { Boundary = null, Latitude = null, Longitude = null }
            : farm with { BoundaryReference = reference, BoundaryReadOnly = state.Locked };
    }

    private IQueryable<int> PendingInitialFarmIds() => db.InstallationRequests.Where(x =>
        x.SurveyZoneLinksJson != null && x.RentalSupplementId == null &&
        !db.Set<ElectronicRental>().Any(r => r.RequestId == x.Id && r.ActivatedAt != null)).Select(x => x.FarmId);

    public async Task<(bool Reference, bool Locked)> BoundaryPolicyAsync(int farmId, CancellationToken ct) =>
        (await BoundaryPoliciesAsync([farmId], ct)).GetValueOrDefault(farmId);

    private async Task<Dictionary<int, (bool Reference, bool Locked)>> BoundaryPoliciesAsync(int[] farmIds, CancellationToken ct)
    {
        var pending = await PendingInitialFarmIds().Where(id => farmIds.Contains(id)).Distinct().ToArrayAsync(ct);
        var states = pending.ToDictionary(id => id, _ => (Reference: true, Locked: true));
        var approved = await db.InstallationReports.AsNoTracking()
            .Where(report => report.FieldTripId != null && report.Approved == true && report.FieldComplete == true &&
                report.Job.InstallationRequest.RentalSupplementId == null && farmIds.Contains(report.Job.InstallationRequest.FarmId))
            .OrderBy(report => report.CreatedAt)
            .Select(report => new { report.Job.InstallationRequest.FarmId, report.FieldSnapshotJson })
            .ToArrayAsync(ct);
        foreach (var row in approved)
        {
            if (row.FieldSnapshotJson is not { } json) continue;
            try
            {
                using var report = JsonDocument.Parse(json);
                if (report.RootElement.TryGetProperty("actualGeometry", out var actual) && actual.ValueKind == JsonValueKind.Object &&
                    actual.TryGetProperty("farm", out var farm) && farm.ValueKind == JsonValueKind.Object &&
                    farm.TryGetProperty("boundary", out var boundary) && boundary.ValueKind == JsonValueKind.Object)
                    states[row.FarmId] = (false, true);
            }
            catch (JsonException) { /* A malformed historical snapshot must not fail listing every farm. */ }
        }
        return states;
    }

    public void AddFarm(Farm farm) => db.Farms.Add(farm);
    public Task<bool> IsExpansionZoneAsync(int id, CancellationToken ct) => db.Set<RentalZoneExpansion>().AnyAsync(x => x.ZoneId == id, ct);
    public void AddZone(Zone zone) => db.Zones.Add(zone);

    public async Task SaveAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_zones_farm_id_name" })
        { throw new ConflictException("Tên khu vực đã được sử dụng trong nông trại này."); }
    }
}
