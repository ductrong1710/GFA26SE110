namespace FarmMonitoring.Domain.Entities;

public sealed class RentalDepositPolicyVersion
{
    public int Id { get; init; }
    public int RateBps { get; init; }
    public DateTimeOffset EffectiveAt { get; init; }
    public int? CreatedByUserId { get; init; }
    public string ChangeReason { get; init; } = "";
}

public sealed class RentalDeposit
{
    public int HoldId { get; set; }
    public RentalStockHold Hold { get; set; } = null!;
    public int PolicyVersionId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public int? TermsVersionId { get; init; }
    public int RateBps { get; init; }
    public long RentalVnd { get; init; }
    public long CropFlexFeeVnd { get; init; }
    public long DepositVnd { get; init; }
    public long InitialPaymentVnd { get; init; }
    public long RemainingVnd { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}
