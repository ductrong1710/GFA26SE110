namespace FarmMonitoring.Domain.Entities;

public sealed class SensorProvisioningReceipt
{
    public int Id { get; set; }
    public int ConfigurationId { get; set; }
    public int GatewayId { get; set; }
    public int SensorGatewayId { get; set; }
    public int SensorNodeId { get; set; }
    public int Version { get; set; }
    public string PayloadHash { get; set; } = "";
    public string Status { get; set; } = "";
    public string ErrorCode { get; set; } = "";
    public DateTimeOffset AcknowledgedAt { get; set; }
}
