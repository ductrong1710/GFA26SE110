using FluentValidation;
using FluentValidation.Results;
using System.Text.Json.Serialization;

namespace FarmMonitoring.Application.Features.TechnicalFees;

public sealed record TechnicalFeeRates(long RemovalUnitPriceVnd, long InstallationUnitPriceVnd,
    long RelocationUnitPriceVnd, long ConfigurationUnitPriceVnd);

public static class TechnicalFeeCalculator
{
    public const long MaximumAmountVnd = 9_007_199_254_740_991;

    public static long Calculate(TechnicalFeeRates rates, long removal, long installation,
        long relocation, long configuration, bool initialInstallation = false)
    {
        if (!IsValid(removal) || !IsValid(installation) || !IsValid(relocation) || !IsValid(configuration) ||
            !IsValid(rates.RemovalUnitPriceVnd) || !IsValid(rates.InstallationUnitPriceVnd) ||
            !IsValid(rates.RelocationUnitPriceVnd) || !IsValid(rates.ConfigurationUnitPriceVnd))
            throw new ArgumentOutOfRangeException(nameof(rates), "Số lượng và đơn giá phải là số nguyên không âm hợp lệ.");
        if (initialInstallation) return 0;
        var total = checked(removal * rates.RemovalUnitPriceVnd + installation * rates.InstallationUnitPriceVnd +
            relocation * rates.RelocationUnitPriceVnd + configuration * rates.ConfigurationUnitPriceVnd);
        if (total > MaximumAmountVnd) throw new OverflowException("Tổng phí vượt giới hạn hệ thống.");
        return total;
    }

    internal static bool IsValid(long? value) => value is >= 0 and <= MaximumAmountVnd;
}

public sealed record TechnicalFeePolicy(int Id, string VersionCode, TechnicalFeeRates Rates,
    DateTimeOffset EffectiveAt, DateTimeOffset CreatedAt, int? CreatedByUserId, string? UpdatedByName, string ChangeReason);

public sealed record UpdateTechnicalFeePolicy(
    [property: JsonNumberHandling(JsonNumberHandling.Strict)] int ExpectedVersion,
    [property: JsonNumberHandling(JsonNumberHandling.Strict)] long? RemovalUnitPriceVnd,
    [property: JsonNumberHandling(JsonNumberHandling.Strict)] long? InstallationUnitPriceVnd,
    [property: JsonNumberHandling(JsonNumberHandling.Strict)] long? RelocationUnitPriceVnd,
    [property: JsonNumberHandling(JsonNumberHandling.Strict)] long? ConfigurationUnitPriceVnd,
    string? ChangeReason)
{
    public TechnicalFeeRates Validate()
    {
        var errors = new List<ValidationFailure>();
        void Check(bool valid, string field, string message)
        {
            if (!valid) errors.Add(new(field, message));
        }
        const string priceError = "Nhập đơn giá nguyên VNĐ không âm trong giới hạn hệ thống.";
        Check(ExpectedVersion > 0, "expectedVersion", "Phiên bản phải là số nguyên dương.");
        Check(TechnicalFeeCalculator.IsValid(RemovalUnitPriceVnd), "removalUnitPriceVnd", priceError);
        Check(TechnicalFeeCalculator.IsValid(InstallationUnitPriceVnd), "installationUnitPriceVnd", priceError);
        Check(TechnicalFeeCalculator.IsValid(RelocationUnitPriceVnd), "relocationUnitPriceVnd", priceError);
        Check(TechnicalFeeCalculator.IsValid(ConfigurationUnitPriceVnd), "configurationUnitPriceVnd", priceError);
        Check(ChangeReason?.Trim().Length is > 0 and <= 500, "changeReason", "Nhập lý do thay đổi, tối đa 500 ký tự.");
        if (errors.Count > 0) throw new ValidationException(errors);
        return new(RemovalUnitPriceVnd!.Value, InstallationUnitPriceVnd!.Value,
            RelocationUnitPriceVnd!.Value, ConfigurationUnitPriceVnd!.Value);
    }
}

public interface ITechnicalFeePolicies
{
    Task<TechnicalFeePolicy> CurrentAsync(CancellationToken ct);
    Task<IReadOnlyList<TechnicalFeePolicy>> HistoryAsync(CancellationToken ct);
    Task<TechnicalFeePolicy> UpdateAsync(UpdateTechnicalFeePolicy request, int actor, CancellationToken ct);
}
