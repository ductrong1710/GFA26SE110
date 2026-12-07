namespace FarmMonitoring.Domain.Entities;

// Desired configuration only. Saving never changes operational bindings or device ACKs.
public sealed class SensorConfigurationRevision
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public int SensorGatewaySetupId { get; set; }
    public int SensorNodeId { get; set; }
    public int Version { get; set; }
    public string PayloadJson { get; set; } = "";
    public string PayloadHash { get; set; } = "";
    public int SavedByUserId { get; set; }
    public DateTimeOffset SavedAt { get; set; }
}
