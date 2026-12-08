using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Sync;
using FarmMonitoring.Application.Features.Thresholds;
using FarmMonitoring.Application.Features.DeviceMedia;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Application.Features.TechnicalFees;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using System.Text.Json;

namespace FarmMonitoring.UnitTests;

// Independently executable normal, boundary and abnormal business-rule assertions.
// Report 5 IDs must be assigned in the approved Commitment, not inferred from CI counts.
public sealed class Report5FeatureRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 0, 0, 0, TimeSpan.Zero);
    private static ApprovedRentalZone Zone(decimal amount) =>
        new(Guid.NewGuid(), 1, "Zone", 1, 0, amount, null, []);

    [Fact]
    public void Rental_deposit_preserves_policy_and_remaining_balance()
    {
        var deposit = RentalDepositCalculator.Establish(new RentalDepositPolicyVersion { Id = 7, RateBps = 2500 },
            [Zone(120000), Zone(80000)], Now);
        Assert.Equal(7, deposit.PolicyVersionId);
        Assert.Equal(2500, deposit.RateBps);
        Assert.Equal(Now, deposit.CreatedAt);
        Assert.Equal(50000L, deposit.DepositVnd);
        Assert.Equal(150000L, deposit.RemainingVnd);
        Assert.Equal(200000L, deposit.InitialPaymentVnd + deposit.RemainingVnd);
    }

    [Fact]
    public void Rental_deposit_accepts_minimum_positive_rate()
    {
        var deposit = RentalDepositCalculator.Establish(new RentalDepositPolicyVersion { Id = 1, RateBps = 1 },
            [Zone(10000)], Now);
        Assert.Equal(1L, deposit.DepositVnd);
        Assert.Equal(9999L, deposit.RemainingVnd);
    }

    [Fact]
    public void Rental_deposit_rejects_fractional_currency()
        => Assert.Throws<ArgumentOutOfRangeException>(() => RentalDepositCalculator.Establish(
            new RentalDepositPolicyVersion { Id = 1, RateBps = 3000 }, [Zone(100.5m)], Now));

    private static SyncRecordRequest Reading(int i) => new("node", "temperature", $"record-{i}",
        JsonSerializer.SerializeToElement(25), Now.ToString("O"), Now.ToString("O"), "VALID");
    private static SyncRequest Batch(int size) => new("report5-batch", null,
        Enumerable.Range(0, size).Select(Reading).ToArray(), null);

    [Fact]
    public void Sync_envelope_accepts_valid_independent_readings()
        => Assert.True(new SyncValidator().Validate(Batch(2)).IsValid);

    [Fact]
    public void Sync_envelope_accepts_exactly_one_thousand_records()
        => Assert.True(new SyncValidator().Validate(Batch(1000)).IsValid);

    [Fact]
    public void Sync_envelope_rejects_one_record_above_capacity()
        => Assert.False(new SyncValidator().Validate(Batch(1001)).IsValid);

    [Fact]
    public void Sync_envelope_rejects_collection_results_without_mission()
    {
        var request = Batch(1) with { CollectionResults = [new(1, "COLLECTED", 1, 1, Now, Now.AddSeconds(1), null, null)] };
        Assert.False(new SyncValidator().Validate(request).IsValid);
        Assert.True(new SyncValidator().Validate(request with { MissionId = 1 }).IsValid);
    }

    [Fact]
    public void Threshold_accepts_ordered_bounds_and_positive_timeout()
        => Assert.True(new ThresholdValidator().Validate(new ThresholdRequest(10, 35, 15, 20)).IsValid);

    [Fact]
    public void Threshold_accepts_exact_storage_and_battery_endpoints()
    {
        const decimal limit = 999999999999.999999m;
        var validator = new ThresholdValidator();
        Assert.True(validator.Validate(new ThresholdRequest(-limit, limit, 1, 0)).IsValid);
        Assert.True(validator.Validate(new ThresholdRequest(null, null, 1, 100)).IsValid);
    }

    [Fact]
    public void Threshold_rejects_lower_storage_overflow()
        => Assert.False(new ThresholdValidator().Validate(new ThresholdRequest(-1000000000000m, null, 1, 20)).IsValid);

    private static DeviceMediaManifest Clip() => new("clip-1", 1, 2, "video/mp4", Now, Now.AddSeconds(5),
        5, 1280, 720, "h264", 100, new string('a', 64));

    [Fact]
    public void Media_manifest_accepts_valid_mp4_metadata()
        => DeviceMediaService.Validate(Clip());

    [Fact]
    public void Media_manifest_accepts_inclusive_size_duration_and_resolution_limits()
        => DeviceMediaService.Validate(Clip() with {
            TotalBytes = 104857600, DurationSeconds = 300, Width = 1920, Height = 1080, EndedAt = Now.AddSeconds(300)
        });

    [Theory]
    [InlineData(104857601, 300)]
    [InlineData(104857600, 301)]
    public void Media_manifest_rejects_values_above_size_or_duration_limit(long bytes, int seconds)
        => Assert.Throws<ValidationException>(() => DeviceMediaService.Validate(Clip() with {
            TotalBytes = bytes, DurationSeconds = seconds
        }));

    [Fact]
    public void Media_manifest_rejects_negative_plan_revision()
        => Assert.Throws<ValidationException>(() => DeviceMediaService.Validate(Clip() with { PlanRevision = -1 }));

    [Fact]
    public void Maintenance_recurrence_preserves_original_anchor()
        => Assert.Equal(Now.AddDays(30), MaintenanceRecurrence.After(Now, 10, Now.AddDays(21)));

    [Fact]
    public void Maintenance_recurrence_accepts_maximum_interval()
        => Assert.Equal(Now.AddDays(3650), MaintenanceRecurrence.After(Now, 3650, Now));

    [Fact]
    public void Maintenance_recurrence_rejects_interval_above_maximum()
        => Assert.Throws<ArgumentOutOfRangeException>(() => MaintenanceRecurrence.After(Now, 3651, Now));

    [Fact]
    public void Technical_fee_sums_each_work_category()
        => Assert.Equal(130L, TechnicalFeeCalculator.Calculate(new TechnicalFeeRates(10, 20, 30, 40), 1, 2, 0, 2));

    [Fact]
    public void Technical_fee_accepts_exact_maximum_total()
        => Assert.Equal(TechnicalFeeCalculator.MaximumAmountVnd,
            TechnicalFeeCalculator.Calculate(new TechnicalFeeRates(1, 0, 0, 0),
                TechnicalFeeCalculator.MaximumAmountVnd, 0, 0, 0));

    [Fact]
    public void Technical_fee_rejects_invalid_negative_quantity_even_for_included_installation()
        => Assert.Throws<ArgumentOutOfRangeException>(() =>
            TechnicalFeeCalculator.Calculate(new TechnicalFeeRates(10, 20, 30, 40), -1, 0, 0, 0, true));
}
