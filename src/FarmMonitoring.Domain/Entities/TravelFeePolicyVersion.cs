namespace FarmMonitoring.Domain.Entities;

public sealed class TravelFeePolicyVersion
{
    public int Id { get; set; }
    public decimal FreeBelowKm { get; set; }
    public decimal FirstTierThroughKm { get; set; }
    public decimal BaseThroughKm { get; set; }
    public long FirstTierVnd { get; set; }
    public long BaseVnd { get; set; }
    public long ExtraVndPerKm { get; set; }
    public DateTimeOffset EffectiveFrom { get; set; }
    public int? CreatedBy { get; set; }
    public string ChangeReason { get; set; } = "";
}
