namespace FarmMonitoring.Domain.Entities;

/// <summary>Historical authorization link between one UAV gateway and one physical Sensor Gateway/firmware node.</summary>
public sealed class GatewaySensorRegistration
{
    public int Id { get; set; }
    public int UavGatewayId { get; set; }
    public Gateway UavGateway { get; set; } = null!;
    public int SensorGatewayId { get; set; }
    public Gateway SensorGateway { get; set; } = null!;
    public int SensorNodeId { get; set; }
    public SensorNode SensorNode { get; set; } = null!;
    public DateTimeOffset RegisteredAt { get; set; }
    public int RegisteredByUserId { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public int? RevokedByUserId { get; set; }
}
