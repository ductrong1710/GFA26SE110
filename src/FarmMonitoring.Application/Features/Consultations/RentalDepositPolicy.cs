using FarmMonitoring.Application.Features.CropFlex;
using FarmMonitoring.Application.Common;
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
    public static ApprovedRentalFarm PriceFarmAssets(IReadOnlyList<ApprovedRentalZone> zones,
        IReadOnlyList<OnlineReportDeviceRecommendation> devices)
    {
        if (zones.Count == 0 || zones.Any(zone => zone.RentalMonths is not (>= 1 and <= 12)))
            throw new ConflictException("Thiết bị dùng chung cần thời hạn thuê hợp lệ của từng Zone.");
        if (devices.Any(device => device.DeploymentRole is not ("UAV" or "UAV_GATEWAY") ||
                device.InventoryDeviceTypeId is not > 0 || device.Quantity <= 0 || device.MonthlyRentVnd is not > 0) ||
            devices.Select(device => device.InventoryDeviceTypeId).Distinct().Count() != devices.Count)
            throw new ConflictException("Danh sách thiết bị dùng chung có SKU trùng hoặc thiếu loại, số lượng hay đơn giá hợp lệ.");

        var months = zones.Max(zone => zone.RentalMonths!.Value);
        var lines = devices.Select(device =>
        {
            var monthly = device.MonthlyRentVnd!.Value * device.Quantity;
            CheckMoney(monthly);
            var lineTotal = monthly * months;
            CheckMoney(lineTotal);
            return new ApprovedRentalDevice(device, lineTotal);
        }).ToArray();
        var total = lines.Sum(line => line.TermTotalVnd);
        CheckMoney(total);
        return new(months, total / months, total, lines);
    }

    public static RentalDeposit Establish(RentalDepositPolicyVersion policy, IEnumerable<ApprovedRentalZone> zones, DateTimeOffset now,
        ApprovedRentalFarm? farm = null)
    {
        if (policy.RateBps is < 1 or > 10000) throw new ArgumentOutOfRangeException(nameof(policy));
        var rental = farm?.RentalTotalVnd ?? 0;
        CheckMoney(rental);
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
