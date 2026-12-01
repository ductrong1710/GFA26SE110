namespace FarmMonitoring.Domain.Entities;

public sealed class CropFlexPolicyVersion
{
    public int Id { get; init; }
    public string VersionCode { get; init; } = "";
    public int BasicPackageRateBps { get; init; }
    public int BasicSupportRateBps { get; init; }
    public int BasicSupportMultiplier { get; init; }
    public int StandardPackageRateBps { get; init; }
    public int StandardSupportRateBps { get; init; }
    public int StandardSupportMultiplier { get; init; }
    public int PremiumPackageRateBps { get; init; }
    public int PremiumSupportRateBps { get; init; }
    public int PremiumSupportMultiplier { get; init; }
    public DateTimeOffset EffectiveAt { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public int? CreatedByUserId { get; init; }
    public string ChangeReason { get; init; } = "";
}
