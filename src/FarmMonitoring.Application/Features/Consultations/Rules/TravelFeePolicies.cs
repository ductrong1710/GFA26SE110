using FluentValidation;
using FluentValidation.Results;

namespace FarmMonitoring.Application.Features.Consultations;

public sealed record TravelFeePolicy(int Id, SiteVisitTariff Tariff, DateTimeOffset EffectiveFrom,
    int? CreatedBy, string? UpdatedByName, string ChangeReason);

public sealed record UpdateTravelFeePolicy(int ExpectedVersion, decimal? FreeBelowKm, decimal? FirstTierThroughKm,
    decimal? BaseThroughKm, long? FirstTierVnd, long? BaseVnd, long? ExtraVndPerKm, string? ChangeReason)
{
    public SiteVisitTariff Validate()
    {
        var errors = new List<ValidationFailure>();
        void Check(bool valid, string field, string message)
        {
            if (!valid) errors.Add(new(field, message));
        }
        static bool ValidKm(decimal? km) => km is > 0 and <= SiteVisitPricing.MaximumDistanceKm &&
            decimal.Round(km.Value, 3) == km;
        Check(ValidKm(FreeBelowKm), "freeBelowKm", "Nhập ngưỡng miễn phí dương, tối đa ba chữ số thập phân.");
        Check(ValidKm(FirstTierThroughKm) && FirstTierThroughKm > FreeBelowKm, "firstTierThroughKm", "Ngưỡng thứ hai phải lớn hơn ngưỡng miễn phí.");
        Check(ValidKm(BaseThroughKm) && BaseThroughKm > FirstTierThroughKm, "baseThroughKm", "Ngưỡng tính phí vượt phải lớn hơn ngưỡng thứ hai.");
        Check(FirstTierVnd is >= 0 and <= SiteVisitPricing.MaximumAmountVnd, "firstTierVnd", "Mức phí thứ nhất phải là số nguyên VND hợp lệ.");
        Check(BaseVnd is >= 0 and <= SiteVisitPricing.MaximumAmountVnd && BaseVnd >= FirstTierVnd, "baseVnd", "Mức phí thứ hai phải lớn hơn hoặc bằng mức phí thứ nhất.");
        Check(ExtraVndPerKm is >= 0 and <= SiteVisitPricing.MaximumAmountVnd, "extraVndPerKm", "Đơn giá vượt ngưỡng phải là số nguyên VND hợp lệ.");
        Check(ChangeReason?.Trim().Length is > 0 and <= 500, "changeReason", "Nhập lý do thay đổi, tối đa 500 ký tự.");
        if (errors.Count != 0) throw new ValidationException(errors);
        var tariff = new SiteVisitTariff("", FreeBelowKm!.Value, FirstTierThroughKm!.Value, BaseThroughKm!.Value,
            FirstTierVnd!.Value, BaseVnd!.Value, ExtraVndPerKm!.Value);
        if (SiteVisitPricing.UnboundedFee(SiteVisitPricing.MaximumDistanceKm * 1000, tariff) > SiteVisitPricing.MaximumAmountVnd)
            throw new ValidationException([new ValidationFailure("extraVndPerKm", "Mức phí tối đa vượt giới hạn số tiền hệ thống hỗ trợ.")]);
        return tariff;
    }
}

public interface ITravelFeePolicies
{
    Task<SiteVisitTariff> CurrentAsync(CancellationToken ct, bool lockForProposal = false);
    Task<IReadOnlyList<TravelFeePolicy>> HistoryAsync(CancellationToken ct);
    Task<TravelFeePolicy> UpdateAsync(UpdateTravelFeePolicy request, int actor, CancellationToken ct);
}
