using FarmMonitoring.Application.Common;

namespace FarmMonitoring.Application.Features.CropFlex;

public sealed record CropFlexSupport(long RentalDifference, long EligibleCost, long SupportAmount,
    long CustomerPayable, long RemainingSupportLimit);

public static class CropFlexCalculator
{
    public static CropFlexSupport Support(long newRental, long oldRental, long oneWayTravelFee,
        long technicalFee, int supportRateBps, long remainingLimit)
    {
        Validate(newRental);
        Validate(oldRental);
        Validate(oneWayTravelFee);
        Validate(technicalFee);
        Validate(remainingLimit);
        if (supportRateBps is <= 0 or > 10000) throw new ArgumentOutOfRangeException(nameof(supportRateBps));

        var difference = Math.Max(0, newRental - oldRental);
        var eligible = Result((decimal)difference + oneWayTravelFee + technicalFee);
        var supported = Math.Min(Percentage(eligible, supportRateBps), remainingLimit);
        return new(difference, eligible, supported, eligible - supported, remainingLimit - supported);
    }

    private static long Percentage(long amount, int basisPoints) =>
        Result(decimal.Round((decimal)amount * basisPoints / 10000, 0, MidpointRounding.AwayFromZero));

    private static void Validate(long amount)
    {
        if (amount is < 0 or > VndAmount.Maximum) throw new ArgumentOutOfRangeException(nameof(amount));
    }

    private static long Result(decimal amount) => amount > VndAmount.Maximum
        ? throw new OverflowException("Số tiền CropFlex vượt giới hạn hệ thống.")
        : (long)amount;
}
