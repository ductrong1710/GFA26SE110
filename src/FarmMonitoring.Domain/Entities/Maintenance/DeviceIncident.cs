namespace FarmMonitoring.Domain.Entities;

public enum DeviceIncidentStatus { OPEN, RESOLVED }
public sealed class DeviceIncident
{
    public int Id { get; set; }
    public int FarmId { get; set; }
    public int? RentalDeviceAssignmentId { get; set; }
    public RentalDeviceAssignment? RentalDeviceAssignment { get; set; }
    public int? ElectronicRentalId { get; set; }
    public ElectronicRental? ElectronicRental { get; set; }
    public int? InstallationSetupId { get; set; }
    public InstallationDeviceSetup? InstallationSetup { get; set; }
    public int? InstalledZoneId { get; set; }
    public Zone? InstalledZone { get; set; }
    public string DeviceCode { get; set; } = "";
    public int ReporterId { get; set; }
    public string Description { get; set; } = "";
    public int? ReportedZoneId { get; set; }
    public DateTimeOffset? DetectedAt { get; set; }
    public string? SymptomCode { get; set; }
    public string? ReportedImpact { get; set; }
    public string? ClientRequestId { get; set; }
    public string? PayloadHash { get; set; }
    public DateTimeOffset ReportedAt { get; set; }
    public DeviceIncidentStatus Status { get; set; } = DeviceIncidentStatus.OPEN;
    public int? MissionId { get; set; }
    public List<EvidenceImage> Images { get; set; } = [];
}
