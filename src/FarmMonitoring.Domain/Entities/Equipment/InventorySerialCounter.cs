namespace FarmMonitoring.Domain.Entities;

public sealed class InventorySerialCounter
{
    public int ProductId { get; set; }
    public string BatchKey { get; set; } = "";
    public string Prefix { get; set; } = "";
    public long LastSequence { get; set; }
}
