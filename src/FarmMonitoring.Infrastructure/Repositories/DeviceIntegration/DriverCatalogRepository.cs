using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.DeviceIntegration.DriverCatalog;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class DriverCatalogRepository(AppDbContext db) : IDriverCatalogRepository
{
    // One catalog lock also covers first inserts, which row locks cannot protect.
    private Task LockAsync(CancellationToken ct) => db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7040501)", ct);
    private async Task RequireAdmin(int actor, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(x => x.Id == actor && x.IsActive && x.UserRoles.Any(r => r.Role.Name == "FarmAdministrator"), ct))
            throw new AccessDeniedException("Cần có quyền quản trị viên hiện hành.");
    }
    public Task<DriverManifestResponse> PublishAsync(ParsedManifest m, string source, int actor, DateTimeOffset now, CancellationToken ct)
        => PublishCoreAsync(m, source, actor, now, ct);

    internal Task<DriverManifestResponse> PublishOfficialAsync(DateTimeOffset now, CancellationToken ct)
        => PublishCoreAsync(OfficialDriverSeeder.ReadManifest(), OfficialDriverSeeder.Source, null, now, ct);

    private async Task<DriverManifestResponse> PublishCoreAsync(ParsedManifest m, string source, int? actor, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(ct);
        if (actor is int userId) await RequireAdmin(userId, ct);
        var releases = await db.DriverManifestReleases.Where(x => x.BoardType == m.BoardType).ToListAsync(ct);
        var same = releases.SingleOrDefault(x => x.FirmwareVersion == m.FirmwareVersion);
        if (same is not null)
        {
            if (same.ManifestHash != m.Hash) throw new ConflictException("Phiên bản phần mềm thiết bị đã công bố không thể sửa. Vui lòng công bố phiên bản mới.");
            await tx.CommitAsync(ct); return ReleaseResponse(same);
        }
        if (releases.Any(x => DriverManifestRules.Version(x.FirmwareVersion) >= DriverManifestRules.Version(m.FirmwareVersion)))
            throw new ConflictException("Đã có phiên bản phần mềm thiết bị mới hơn được công bố.");
        var prior = await db.SensorDriverDefinitions.Include(x => x.Release).Where(x => x.Release.BoardType == m.BoardType).ToListAsync(ct);
        foreach (var driver in m.Drivers)
        {
            var existing = prior.Where(x => x.DriverCode == driver.Code).ToArray();
            // A second release would make automatic setup ambiguous before the first hardware report.
            // Also respect any retirement decision made by an administrator.
            if (actor is null && existing.Length > 0)
                throw new ConflictException($"Đã có trình điều khiển {driver.Code} trong phiên bản khác. Giữ nguyên danh mục hiện tại.");
            if (existing.Any(x => DriverManifestRules.Version(x.DriverVersion) > DriverManifestRules.Version(driver.Version)))
                throw new ConflictException("Không thể hạ phiên bản trình điều khiển.");
            // JSONB rewrites whitespace/key order: compare parsed JSON semantically.
            if (existing.Any(x => x.DriverVersion == driver.Version && !JsonElement.DeepEquals(JsonSerializer.Deserialize<JsonElement>(x.DefinitionJson), JsonSerializer.Deserialize<JsonElement>(driver.Json))))
                throw new ConflictException("Khi thay đổi thông tin trình điều khiển, cần tạo phiên bản mới.");
        }
        var row = new DriverManifestRelease { BoardType = m.BoardType, FirmwareVersion = m.FirmwareVersion, ManifestJson = m.Json,
            ManifestHash = m.Hash, Source = source, PublishedAt = now, PublishedByUserId = actor,
            Drivers = m.Drivers.Select(x => new SensorDriverDefinition { DriverCode = x.Code, DriverVersion = x.Version,
                DisplayName = x.DisplayName, InterfaceType = x.InterfaceType, DefinitionJson = x.Json }).ToList() };
        db.DriverManifestReleases.Add(row);
        db.DriverCatalogAudits.Add(new() { Action = actor is null ? "SYSTEM_PUBLISHED" : "PUBLISHED", ActorUserId = actor, BoardType = m.BoardType,
            FirmwareVersion = m.FirmwareVersion, ManifestHash = m.Hash, SnapshotJson = m.Json, Reason = source, At = now });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return ReleaseResponse(row);
    }
    public async Task<GatewayDriverReportResponse> ReportAsync(int gatewayId, int sourceGatewayId, ParsedManifest m, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(ct);
        var gateways = await db.Gateways.FromSqlInterpolated($"SELECT * FROM gateways WHERE id = {gatewayId} OR id = {sourceGatewayId} ORDER BY id FOR SHARE").ToListAsync(ct);
        if (!gateways.Any(x => x.Id == gatewayId && x.IsActive) || !gateways.Any(x => x.Id == sourceGatewayId && x.IsActive))
            throw new AccessDeniedException("Bộ thu gửi báo cáo và bộ thu nguồn phải đang hoạt động.");
        if (gatewayId != sourceGatewayId)
        {
            if (gateways.Single(x => x.Id == gatewayId).GatewayType != "UAV_GATEWAY" || gateways.Single(x => x.Id == sourceGatewayId).GatewayType != "SENSOR_GATEWAY")
                throw new AccessDeniedException("Chỉ bộ thu UAV mới được chuyển tiếp thông tin khả năng của bộ thu cảm biến đã đăng ký.");
            var links = await db.GatewaySensorRegistrations.FromSqlInterpolated($"SELECT * FROM gateway_sensor_registrations WHERE \"UavGatewayId\" = {gatewayId} AND \"SensorGatewayId\" = {sourceGatewayId} AND \"RevokedAt\" IS NULL FOR SHARE").ToListAsync(ct);
            if (links.Count != 1 || !await db.SensorNodes.AnyAsync(x => x.Id == links[0].SensorNodeId && x.IsActive, ct))
                throw new AccessDeniedException("Bộ thu cảm biến nguồn chưa đăng ký với bộ thu này.");
        }
        // Repeated reports need only version and presence metadata, never the stored JSON.
        var row = await db.GatewayDriverReports.AsNoTracking()
            .Where(x => x.GatewayId == gatewayId && x.SourceGatewayId == sourceGatewayId && x.BoardType == m.BoardType)
            .Select(x => new GatewayDriverReport
            {
                Id = x.Id, GatewayId = x.GatewayId, SourceGatewayId = x.SourceGatewayId, BoardType = x.BoardType,
                FirmwareVersion = x.FirmwareVersion, ManifestHash = x.ManifestHash,
                DemoMode = x.DemoMode, LastReportedAt = x.LastReportedAt
            }).SingleOrDefaultAsync(ct);
        if (row is not null)
        {
            if (DriverManifestRules.Version(row.FirmwareVersion) > DriverManifestRules.Version(m.FirmwareVersion))
                throw new ConflictException("Phần mềm thiết bị cũ hơn không thể thay thế báo cáo khả năng mới nhất.");
            if (row.FirmwareVersion == m.FirmwareVersion && row.ManifestHash != m.Hash)
                throw new ConflictException("Cùng phiên bản phần mềm thiết bị nhưng thông tin khả năng khác nhau.");
        }
        var changed = row is null || row.ManifestHash != m.Hash || row.DemoMode != m.DemoMode;
        if (row is null)
        {
            row = new() { GatewayId = gatewayId, SourceGatewayId = sourceGatewayId, BoardType = m.BoardType, ManifestJson = m.Json };
            db.GatewayDriverReports.Add(row);
        }
        else
        {
            var tracked = db.GatewayDriverReports.Local.FindEntry(row.Id);
            if (tracked is null) db.GatewayDriverReports.Attach(row);
            else row = tracked.Entity;
            if (row.ManifestHash != m.Hash) row.ManifestJson = m.Json;
        }
        row.FirmwareVersion = m.FirmwareVersion; row.ManifestHash = m.Hash;
        row.DemoMode = m.DemoMode; if (now > row.LastReportedAt) row.LastReportedAt = now;
        if (changed) db.DriverCatalogAudits.Add(new() { Action = "REPORTED", GatewayId = gatewayId, SourceGatewayId = sourceGatewayId,
            BoardType = m.BoardType, FirmwareVersion = m.FirmwareVersion, ManifestHash = m.Hash,
            SnapshotJson = JsonSerializer.Serialize(new { manifest = JsonSerializer.Deserialize<JsonElement>(m.Json), demoMode = m.DemoMode }), Reason = "Ghi nhận khả năng thiết bị, chưa công bố", At = now });
        await db.SaveChangesAsync(ct);
        var matches = await db.DriverManifestReleases.AnyAsync(x => x.BoardType == m.BoardType && x.FirmwareVersion == m.FirmwareVersion && x.ManifestHash == m.Hash, ct);
        await tx.CommitAsync(ct); return ReportResponse(row, matches);
    }
    public async Task<SensorDriverResponse> SetStatusAsync(string code, DriverStatusRequest request, int actor, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(ct); await RequireAdmin(actor, ct);
        var row = await db.SensorDriverDefinitions.Include(x => x.Release).SingleOrDefaultAsync(x => x.DriverCode == code &&
            x.Release.BoardType == request.BoardType && x.Release.FirmwareVersion == request.FirmwareVersion, ct)
            ?? throw new NotFoundException("Không tìm thấy phiên bản trình điều khiển đã công bố.");
        if (row.Revision != request.ExpectedRevision) throw new ConflictException("Phiên bản trình điều khiển đã thay đổi. Vui lòng tải lại danh mục.");
        if (row.Status != request.Status)
        {
            var previous = row.Status; row.Status = request.Status; row.Revision++;
            db.DriverCatalogAudits.Add(new() { Action = "STATUS_CHANGED", ActorUserId = actor, BoardType = request.BoardType,
                FirmwareVersion = request.FirmwareVersion, DriverCode = code, ManifestHash = row.Release.ManifestHash,
                SnapshotJson = JsonSerializer.Serialize(new { previous, status = row.Status, revision = row.Revision }), Reason = request.Reason, At = now });
            await db.SaveChangesAsync(ct);
        }
        var last = await LastReport(row.Release, ct); await tx.CommitAsync(ct); return DriverResponse(row, last);
    }
    public async Task<PagedResult<SensorDriverResponse>> ListAsync(PageQuery page, string? code, CancellationToken ct)
    {
        var query = db.SensorDriverDefinitions.AsNoTracking().Include(x => x.Release).AsQueryable();
        if (code is not null) query = query.Where(x => x.DriverCode == code);
        if (!string.IsNullOrWhiteSpace(page.Search)) query = query.Where(x => x.DriverCode.Contains(page.Search) || x.DisplayName.Contains(page.Search));
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.Release.PublishedAt).ThenByDescending(x => x.Id).Skip((page.Page - 1) * page.PageSize).Take(page.PageSize).ToListAsync(ct);
        var releaseIds = rows.Select(x => x.ReleaseId).Distinct().ToArray();
        var lastReports = await db.DriverManifestReleases.Where(x => releaseIds.Contains(x.Id)).Select(x => new
        {
            x.Id,
            Last = db.GatewayDriverReports.Where(r => r.BoardType == x.BoardType && r.FirmwareVersion == x.FirmwareVersion && r.ManifestHash == x.ManifestHash)
                .Max(r => (DateTimeOffset?)r.LastReportedAt)
        }).ToDictionaryAsync(x => x.Id, x => x.Last, ct);
        var results = rows.Select(row => DriverResponse(row, lastReports[row.ReleaseId])).ToArray();
        return new(results, total, page.Page, page.PageSize);
    }
    private Task<DateTimeOffset?> LastReport(DriverManifestRelease release, CancellationToken ct) => db.GatewayDriverReports.AsNoTracking()
        .Where(x => x.BoardType == release.BoardType && x.FirmwareVersion == release.FirmwareVersion && x.ManifestHash == release.ManifestHash)
        .MaxAsync(x => (DateTimeOffset?)x.LastReportedAt, ct);
    public async Task<PagedResult<GatewayDriverReportResponse>> ReportsAsync(PageQuery page, CancellationToken ct)
    {
        var query = db.GatewayDriverReports.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(page.Search)) query = query.Where(x => x.BoardType.Contains(page.Search));
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.LastReportedAt).ThenByDescending(x => x.Id).Skip((page.Page - 1) * page.PageSize).Take(page.PageSize)
            .Select(x => new GatewayDriverReportResponse(x.Id, x.GatewayId, x.SourceGatewayId, x.BoardType, x.FirmwareVersion, x.ManifestHash, x.DemoMode, x.LastReportedAt,
                db.DriverManifestReleases.Any(r => r.BoardType == x.BoardType && r.FirmwareVersion == x.FirmwareVersion && r.ManifestHash == x.ManifestHash))).ToArrayAsync(ct);
        return new(rows, total, page.Page, page.PageSize);
    }
    public async Task<PagedResult<DriverCatalogAuditResponse>> AuditAsync(PageQuery page, CancellationToken ct)
    {
        var query = db.DriverCatalogAudits.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(page.Search)) query = query.Where(x => x.BoardType.Contains(page.Search) || (x.DriverCode != null && x.DriverCode.Contains(page.Search)));
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.Id).Skip((page.Page - 1) * page.PageSize).Take(page.PageSize)
            .Select(x => new DriverCatalogAuditResponse(x.Id, x.Action, x.ActorUserId, x.GatewayId, x.SourceGatewayId,
                x.BoardType, x.FirmwareVersion, x.DriverCode, x.ManifestHash, x.Reason, x.At)).ToArrayAsync(ct);
        return new(rows, total, page.Page, page.PageSize);
    }
    private static DriverManifestResponse ReleaseResponse(DriverManifestRelease r) => new(r.Id, r.BoardType, r.FirmwareVersion, r.ManifestHash, r.Source, r.PublishedAt);
    private static GatewayDriverReportResponse ReportResponse(GatewayDriverReport r, bool matches) => new(r.Id, r.GatewayId, r.SourceGatewayId,
        r.BoardType, r.FirmwareVersion, r.ManifestHash, r.DemoMode, r.LastReportedAt, matches);
    private static SensorDriverResponse DriverResponse(SensorDriverDefinition d, DateTimeOffset? last) => new(d.Id, d.DriverCode, d.DriverVersion,
        d.Release.BoardType, d.Release.FirmwareVersion, d.DisplayName, d.InterfaceType, d.Status, d.Revision, JsonSerializer.Deserialize<JsonElement>(d.DefinitionJson),
        d.Release.ManifestHash, d.Release.Source, d.Release.PublishedAt, last);
}
