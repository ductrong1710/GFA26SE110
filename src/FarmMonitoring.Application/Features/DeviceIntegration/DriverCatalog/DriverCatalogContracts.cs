using System.Text.Json;
using FarmMonitoring.Application.Common;

namespace FarmMonitoring.Application.Features.DeviceIntegration.DriverCatalog;

public sealed record PublishDriverManifestRequest(JsonElement Manifest, string Source);
public sealed record ReportDriverManifestRequest(int SourceGatewayId, JsonElement Manifest);
public sealed record DriverStatusRequest(string BoardType, string FirmwareVersion, int ExpectedRevision, string Status, string Reason);
public sealed record ParsedDriver(string Code, string Version, string DisplayName, string InterfaceType, string Json);
public sealed record ParsedManifest(string BoardType, string FirmwareVersion, string Json, string Hash, bool DemoMode, IReadOnlyList<ParsedDriver> Drivers);
public sealed record DriverManifestResponse(int Id, string BoardType, string FirmwareVersion, string ManifestHash, string Source, DateTimeOffset PublishedAt);
public sealed record SensorDriverResponse(int Id, string DriverCode, string DriverVersion, string BoardType, string FirmwareVersion,
    string DisplayName, string InterfaceType, string Status, int Revision, JsonElement Definition,
    string ManifestHash, string Source, DateTimeOffset PublishedAt, DateTimeOffset? LastReportedAt);
public sealed record GatewayDriverReportResponse(int Id, int GatewayId, int SourceGatewayId, string BoardType, string FirmwareVersion,
    string ManifestHash, bool DemoMode, DateTimeOffset LastReportedAt, bool MatchesPublishedManifest);
public sealed record DriverCatalogAuditResponse(int Id, string Action, int? ActorUserId, int? GatewayId, int? SourceGatewayId,
    string BoardType, string FirmwareVersion, string? DriverCode, string ManifestHash, string Reason, DateTimeOffset At);

public interface IDriverCatalogRepository
{
    Task<DriverManifestResponse> PublishAsync(ParsedManifest manifest, string source, int actor, DateTimeOffset now, CancellationToken ct);
    Task<GatewayDriverReportResponse> ReportAsync(int gatewayId, int sourceGatewayId, ParsedManifest manifest, DateTimeOffset now, CancellationToken ct);
    Task<SensorDriverResponse> SetStatusAsync(string code, DriverStatusRequest request, int actor, DateTimeOffset now, CancellationToken ct);
    Task<PagedResult<SensorDriverResponse>> ListAsync(PageQuery page, string? code, CancellationToken ct);
    Task<PagedResult<GatewayDriverReportResponse>> ReportsAsync(PageQuery page, CancellationToken ct);
    Task<PagedResult<DriverCatalogAuditResponse>> AuditAsync(PageQuery page, CancellationToken ct);
}
