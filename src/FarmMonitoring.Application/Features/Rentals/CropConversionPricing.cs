using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.CropFlex;
using FarmMonitoring.Application.Features.TechnicalFees;

namespace FarmMonitoring.Application.Features.Rentals;

public enum CropConversionAction { Keep, Relocate, Remove, Replace, Add }

public sealed record CropConversionPriceLine(int? CurrentSerialId, decimal? CurrentMonthlyVnd,
    CropConversionAction Action, decimal? NewMonthlyVnd, int NewQuantity);

public sealed record CropConversionPrice(DateOnly CompletionDate, DateOnly EndsOn, long OldRentalVnd,
    long NewRentalVnd, long RoadFeeVnd, long TechnicalFeeVnd, CropFlexSupport Cost);

public static class CropConversionPricing
{
    public static CropConversionPrice Calculate(DateOnly completion, DateOnly end,
        IReadOnlyCollection<CropConversionPriceLine> lines, TechnicalFeeRates rates, long roadFee,
        bool configureZone, ZoneCropFlexSnapshot? enrollment, long availableLimit)
    {
        if (lines.Where(x => x.CurrentSerialId.HasValue).GroupBy(x => x.CurrentSerialId).Any(x => x.Count() > 1) ||
            lines.Any(x => !Valid(x)))
            throw new BusinessRuleException("Thiết bị hoặc thao tác chuyển đổi không hợp lệ.");
        if (roadFee is < 0 or > CropFlexCalculator.MaximumAmountVnd ||
            availableLimit < 0 || availableLimit > (enrollment?.SupportLimitVnd ?? 0))
            throw new BusinessRuleException("Phí di chuyển hoặc hạn mức CropFlex không hợp lệ.");

        var oldMonthly = lines.Sum(x => x.CurrentMonthlyVnd ?? 0);
        var newMonthly = lines.Sum(x => x.Action is CropConversionAction.Keep or CropConversionAction.Relocate
            ? x.CurrentMonthlyVnd!.Value : (x.NewMonthlyVnd ?? 0) * x.NewQuantity);
        var oldRent = SupplementRent.Calculate(completion, end, oldMonthly).AmountVnd;
        var newRent = SupplementRent.Calculate(completion, end, newMonthly).AmountVnd;
        var hasFieldWork = configureZone || lines.Any(x => x.Action != CropConversionAction.Keep);
        if (!hasFieldWork && roadFee != 0)
            throw new BusinessRuleException("Không tính phí di chuyển khi không có công việc tại vườn.");
        var technical = TechnicalFeeCalculator.Calculate(rates,
            lines.Count(x => x.Action is CropConversionAction.Remove or CropConversionAction.Replace),
            lines.Sum(x => (long)x.NewQuantity), lines.Count(x => x.Action == CropConversionAction.Relocate),
            configureZone ? 1 : 0);
        var difference = Math.Max(0, newRent - oldRent);
        var total = difference + roadFee + technical;
        if (total > CropFlexCalculator.MaximumAmountVnd)
            throw new BusinessRuleException("Tổng chi phí chuyển đổi vượt giới hạn hệ thống.");
        var cost = enrollment is { SupportRateBps: > 0 } && availableLimit > 0
            ? CropFlexCalculator.Support(newRent, oldRent, roadFee, technical, enrollment.SupportRateBps, availableLimit)
            : new CropFlexSupport(difference, total, 0, total, availableLimit);
        return new(completion, end, oldRent, newRent, roadFee, technical, cost);
    }

    private static bool Valid(CropConversionPriceLine line) => line.Action switch
    {
        CropConversionAction.Keep or CropConversionAction.Relocate or CropConversionAction.Remove =>
            line.CurrentSerialId is > 0 && line.CurrentMonthlyVnd is >= 0 &&
            line.NewMonthlyVnd is null && line.NewQuantity == 0,
        CropConversionAction.Replace => line.CurrentSerialId is > 0 && line.CurrentMonthlyVnd is >= 0 &&
            line.NewMonthlyVnd is >= 0 && line.NewQuantity == 1,
        CropConversionAction.Add => line.CurrentSerialId is null && line.CurrentMonthlyVnd is null &&
            line.NewMonthlyVnd is >= 0 && line.NewQuantity > 0,
        _ => false
    };
}
