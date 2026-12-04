namespace FarmMonitoring.Domain.Entities;

public sealed class TechnicalFeePolicyVersion
{
    public int Id { get; init; }
    public string VersionCode { get; init; } = "";
    public long RemovalUnitPriceVnd { get; init; }
    public long InstallationUnitPriceVnd { get; init; }
    public long RelocationUnitPriceVnd { get; init; }
    public long ConfigurationUnitPriceVnd { get; init; }
    public DateTimeOffset EffectiveAt { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public int? CreatedByUserId { get; init; }
    public string ChangeReason { get; init; } = "";
}
