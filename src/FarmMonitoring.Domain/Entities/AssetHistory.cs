namespace FarmMonitoring.Domain.Entities;

public sealed class AssetHistory
{
    public int Id { get; set; }
    public int? SensorNodeId { get; set; }
    public SensorNode? SensorNode { get; set; }
    public int? UavId { get; set; }
    public Uav? Uav { get; set; }
    public int? GatewayId { get; set; }
    public Gateway? Gateway { get; set; }
    public int ActorId { get; set; }
    public string Action { get; set; } = "";
    public string Note { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}
