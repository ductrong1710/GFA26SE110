namespace FarmMonitoring.Domain.Entities;

public sealed class InstallationGatewayConfiguration
{
    public int Id { get; set; }
    public int? ServicePlanId { get; set; }
    public ServicePlan? ServicePlan { get; set; }
    public int? JobId { get; set; }
    public InstallationJob Job { get; set; } = null!;
    public int RegistrationId { get; set; }
    public GatewaySensorRegistration Registration { get; set; } = null!;
    public int SensorGatewaySetupId { get; set; }
    public InstallationDeviceSetup SensorGatewaySetup { get; set; } = null!;
    public int UavGatewaySetupId { get; set; }
    public InstallationDeviceSetup UavGatewaySetup { get; set; } = null!;
    public int Version { get; set; }
    public string PayloadJson { get; set; } = "";
    public string PayloadHash { get; set; } = "";
    public int SavedByUserId { get; set; }
    public DateTimeOffset SavedAt { get; set; }
    public DateTimeOffset? SupersededAt { get; set; }
    public DateTimeOffset? HardwareInvalidatedAt { get; set; }
    public DateTimeOffset? UavGatewayAcknowledgedAt { get; set; }
    public DateTimeOffset? SensorGatewayAcknowledgedAt { get; set; }
}
