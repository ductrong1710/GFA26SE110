using FarmMonitoring.Application.Features.CropFlex;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Features.Consultations;

public sealed record RentalDepositPolicy(int Id, int RateBps, DateTimeOffset EffectiveAt, string? UpdatedByName, string ChangeReason)
{
    public string VersionCode => FormattableString.Invariant($"DEPOSIT-{Id}");
}

public sealed record UpdateRentalDepositPolicy(int ExpectedVersion, int RateBps, string? ChangeReason);

public interface IRentalDepositPolicies
{
    Task<IReadOnlyList<RentalDepositPolicy>> HistoryAsync(CancellationToken ct);
    Task<RentalDepositPolicy> CurrentAsync(CancellationToken ct);
    Task<RentalDepositPolicy> UpdateAsync(UpdateRentalDepositPolicy request, int actor, CancellationToken ct);
}

public static class RentalDepositCalculator
{
    public static RentalDeposit Establish(RentalDepositPolicyVersion policy, IEnumerable<ApprovedRentalZone> zones, DateTimeOffset now)
    {
        if (policy.RateBps is < 1 or > 10000) throw new ArgumentOutOfRangeException(nameof(policy));
        decimal rental = 0;
        decimal cropFlex = 0;
        foreach (var zone in zones)
        {
            CheckMoney(zone.RentalTotalVnd);
            CheckMoney(zone.CropFlexFeeVnd);
            rental += zone.RentalTotalVnd;
            cropFlex += zone.CropFlexFeeVnd;
            CheckMoney(rental + cropFlex);
        }

        var deposit = decimal.Round(rental * policy.RateBps / 10000, 0, MidpointRounding.AwayFromZero);
        CheckMoney(deposit + cropFlex);
        return new RentalDeposit
        {
            PolicyVersionId = policy.Id, RateBps = policy.RateBps, CreatedAt = now,
            RentalVnd = (long)rental, CropFlexFeeVnd = (long)cropFlex, DepositVnd = (long)deposit,
            InitialPaymentVnd = (long)(deposit + cropFlex), RemainingVnd = (long)(rental - deposit)
        };
    }

    private static void CheckMoney(decimal amount)
    {
        if (amount < 0 || amount > CropFlexCalculator.MaximumAmountVnd || decimal.Truncate(amount) != amount)
            throw new ArgumentOutOfRangeException(nameof(amount));
    }
}
