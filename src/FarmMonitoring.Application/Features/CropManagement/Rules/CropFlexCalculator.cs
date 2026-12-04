namespace FarmMonitoring.Application.Features.CropFlex;

public sealed record CropFlexEnrollment(long PackageFee, long SupportLimit, long ZoneTotal);
public sealed record CropFlexSupport(long RentalDifference, long EligibleCost, long SupportAmount,
    long CustomerPayable, long RemainingSupportLimit);

public static class CropFlexCalculator
{
    public const long MaximumAmountVnd = 9_007_199_254_740_991;

    public static CropFlexEnrollment Enrollment(long rentalTotal, CropFlexTerms terms)
    {
        Validate(rentalTotal);
        if (!terms.IsValid) throw new ArgumentOutOfRangeException(nameof(terms));
        var fee = Percentage(rentalTotal, terms.PackageRateBps);
        return new(fee, Result((decimal)fee * terms.SupportMultiplier), Result((decimal)rentalTotal + fee));
    }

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
        if (amount is < 0 or > MaximumAmountVnd) throw new ArgumentOutOfRangeException(nameof(amount));
    }

    private static long Result(decimal amount) => amount > MaximumAmountVnd
        ? throw new OverflowException("Số tiền CropFlex vượt giới hạn hệ thống.")
        : (long)amount;
}
