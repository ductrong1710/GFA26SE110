using System.Text.Json.Serialization;
using FluentValidation;
using FluentValidation.Results;

namespace FarmMonitoring.Application.Features.CropFlex;

[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed record CropFlexTerms(int PackageRateBps, int SupportRateBps, int SupportMultiplier)
{
    internal bool IsValid => PackageRateBps is > 0 and <= 10000 &&
        SupportRateBps is > 0 and <= 10000 && SupportMultiplier > 0;
}

public sealed record CropFlexPackages(CropFlexTerms Basic, CropFlexTerms Standard, CropFlexTerms Premium);
public sealed record CropFlexPolicy(int Id, string VersionCode, CropFlexPackages Packages,
    DateTimeOffset EffectiveAt, DateTimeOffset CreatedAt, int? CreatedByUserId, string? UpdatedByName, string ChangeReason);

[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed record UpdateCropFlexPolicy(int ExpectedVersion, CropFlexTerms? Basic, CropFlexTerms? Standard,
    CropFlexTerms? Premium, string? ChangeReason)
{
    public CropFlexPackages Validate()
    {
        var errors = new List<ValidationFailure>();
        void Check(bool valid, string field, string message)
        {
            if (!valid) errors.Add(new(field, message));
        }
        foreach (var (key, terms) in new[] { ("basic", Basic), ("standard", Standard), ("premium", Premium) })
        {
            Check(terms?.PackageRateBps is > 0 and <= 10000, key + ".packageRateBps", "Nhập tỷ lệ phí lớn hơn 0 và tối đa 100%.");
            Check(terms?.SupportRateBps is > 0 and <= 10000, key + ".supportRateBps", "Nhập tỷ lệ hỗ trợ lớn hơn 0 và tối đa 100%.");
            Check(terms?.SupportMultiplier > 0, key + ".supportMultiplier", "Nhập hệ số nguyên dương.");
        }
        Check(ExpectedVersion > 0, "expectedVersion", "Phiên bản phải là số nguyên dương.");
        Check(ChangeReason?.Trim().Length is > 0 and <= 500 && ChangeReason.Length <= 500,
            "changeReason", "Nhập lý do thay đổi, tối đa 500 ký tự.");
        if (Basic?.IsValid == true && Standard?.IsValid == true && Premium?.IsValid == true)
        {
            Check(Basic.PackageRateBps < Standard.PackageRateBps && Standard.PackageRateBps < Premium.PackageRateBps,
                "packageRateBps", "Tỷ lệ phí phải tăng dần từ Basic đến Premium.");
            Check(Basic.SupportRateBps < Standard.SupportRateBps && Standard.SupportRateBps < Premium.SupportRateBps,
                "supportRateBps", "Tỷ lệ hỗ trợ phải tăng dần từ Basic đến Premium.");
            Check(Basic.SupportMultiplier <= Standard.SupportMultiplier && Standard.SupportMultiplier <= Premium.SupportMultiplier,
                "supportMultiplier", "Hệ số hạn mức không được giảm từ Basic đến Premium.");
        }
        // For any nonnegative rental total, monotonic rounded fees and multipliers imply monotonic limits.
        if (errors.Count > 0) throw new ValidationException(errors);
        return new(Basic!, Standard!, Premium!);
    }
}

public interface ICropFlexPolicies
{
    Task<CropFlexPolicy> CurrentAsync(CancellationToken ct);
    Task<IReadOnlyList<CropFlexPolicy>> HistoryAsync(CancellationToken ct);
    Task<CropFlexPolicy> UpdateAsync(UpdateCropFlexPolicy request, int actor, CancellationToken ct);
}
