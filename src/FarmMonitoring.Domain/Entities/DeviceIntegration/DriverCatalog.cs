namespace FarmMonitoring.Domain.Entities;

public sealed class DriverManifestRelease
{
    public int Id { get; set; }
    public string BoardType { get; set; } = "";
    public string FirmwareVersion { get; set; } = "";
    public string ManifestJson { get; set; } = "";
    public string ManifestHash { get; set; } = "";
    public string Source { get; set; } = "";
    public int? PublishedByUserId { get; set; }
    public DateTimeOffset PublishedAt { get; set; }
    public List<SensorDriverDefinition> Drivers { get; set; } = [];
}
public sealed class SensorDriverDefinition
{
    public int Id { get; set; }
    public int ReleaseId { get; set; }
    public DriverManifestRelease Release { get; set; } = null!;
    public string DriverCode { get; set; } = "";
    public string DriverVersion { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string InterfaceType { get; set; } = "";
    public string DefinitionJson { get; set; } = "";
    public string Status { get; set; } = "ACTIVE";
    public int Revision { get; set; } = 1;
}
public sealed class GatewayDriverReport
{
    public int Id { get; set; }
    public int GatewayId { get; set; }
    public int SourceGatewayId { get; set; }
    public string BoardType { get; set; } = "";
    public string FirmwareVersion { get; set; } = "";
    public string ManifestJson { get; set; } = "";
    public string ManifestHash { get; set; } = "";
    public bool DemoMode { get; set; }
    public DateTimeOffset LastReportedAt { get; set; }
}
public sealed class DriverCatalogAudit
{
    public int Id { get; set; }
    public string Action { get; set; } = "";
    public int? ActorUserId { get; set; }
    public int? GatewayId { get; set; }
    public int? SourceGatewayId { get; set; }
    public string BoardType { get; set; } = "";
    public string FirmwareVersion { get; set; } = "";
    public string? DriverCode { get; set; }
    public string ManifestHash { get; set; } = "";
    public string SnapshotJson { get; set; } = "";
    public string Reason { get; set; } = "";
    public DateTimeOffset At { get; set; }
}
