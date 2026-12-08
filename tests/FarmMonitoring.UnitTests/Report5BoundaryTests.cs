using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Application.Features.Missions;
using FarmMonitoring.Application.Features.CropSeasons;
using FarmMonitoring.Application.Features.CropSupport;
using FarmMonitoring.Application.Features.CropFlex;
using FarmMonitoring.Domain.Entities;
using FluentValidation;

namespace FarmMonitoring.UnitTests;

public sealed class Report5BoundaryTests
{
    [Fact] public void TC_311_empty_phone() {
        var request = new SubmitConsultationRequest("Customer", "", "customer@example.com", "Farm location", 4, "Monitoring", "Please contact me", "Coffee", "ONLINE");
        Assert.False(new SubmitConsultationValidator().Validate(request).IsValid);
    }
    private static SurveyRequest Survey() => new(0, "Farm", "Location", null, "Monitoring", null, [new SurveyZoneRequest("North", null, null, null, "Canal edge")]);
    [Fact] public void TC_312_duplicate_zones() {
        var request = Survey(); var zone = new SurveyZoneRequest("North", null, null, null, "Canal edge");
        Assert.False(new SurveyValidator().Validate(request with { Zones = [zone, zone with { Name = " north " }] }).IsValid);
    }
    [Fact] public void TC_313_negative_crop_age() {
        var request = Survey(); var zone = new SurveyZoneRequest("North", null, null, null, "Canal edge");
        Assert.False(new SurveyValidator().Validate(request with { Zones = [zone with { CropAgeDays = -1 }] }).IsValid);
    }
    [Fact] public void TC_314_fee_overflow() {
        const long max = 9_007_199_254_740_991;
        var tariff = new SiteVisitTariff("fixture", 40, 65, 100, max, max, 1);
        Assert.Throws<ValidationException>(() => SiteVisitPricing.CalculateRoadFee(101000m, tariff));
    }
    private static SiteVisitPricing Pricing() => new(new SiteVisitPricingSettings { Offices = new() { ["OFFICE_1"] = "Fixture office" } });
    [Fact] public void TC_315_valid_fee() {
        var result = Pricing().Preview("OFFICE_1", 150m);
        Assert.Equal("CALCULATED", result.Status); Assert.Equal(350000L, result.AmountVnd);
    }
    [Fact] public void TC_316_minimum_distance() {
        var result = Pricing().Preview("OFFICE_1", 0.001m);
        Assert.Equal("CALCULATED", result.Status); Assert.Equal(0L, result.AmountVnd);
    }
    private static ProposalRequest Proposal(int quantity) => new(0, 1, 6, DateTimeOffset.UtcNow.AddDays(7), null, [new ProposalLineRequest(1, "Sensor", quantity, "Canal edge")]);
    [Fact] public void TC_317_max_quantity() => Assert.True(new ProposalValidator(TimeProvider.System).Validate(Proposal(1000)).IsValid);
    [Fact] public void TC_318_excess_quantity() => Assert.False(new ProposalValidator(TimeProvider.System).Validate(Proposal(1001)).IsValid);
    [Fact] public void TC_319_complete_report() {
        var device = new InstalledDeviceRequest(1, 2, null, null, "Canal edge", true, true, true, "Reading received");
        Assert.True(new InstallationReportValidator().Validate(new InstallationReportRequest(4, "Handover completed", null, [device])).IsValid);
    }
    [Fact] public void TC_320_missing_check() {
        var device = new InstalledDeviceRequest(1, 2, null, null, "Canal edge", true, true, true, "Reading received");
        Assert.False(new InstallationReportValidator().Validate(new InstallationReportRequest(4, "Handover completed", null, [device with { ConnectivityPassed = null }])).IsValid);
    }
    [Fact] public void TC_321_separate_appointments() {
        var start = DateTimeOffset.Parse("2026-11-03T01:00:00Z");
        Assert.False(OperationalRules.Overlaps(start, start.AddHours(2), start.AddHours(3), start.AddHours(4)));
    }
    [Fact] public void TC_322_overlapping_appointments() {
        var start = DateTimeOffset.Parse("2026-11-03T01:00:00Z");
        Assert.True(OperationalRules.Overlaps(start, start.AddHours(2), start.AddHours(1), start.AddHours(3)));
    }
    [Fact] public void TC_323_ordinary_handover() => Assert.Equal(DateTimeOffset.Parse("2026-11-02T17:00:00Z"), OperationalRules.RentalStart(DateTimeOffset.Parse("2026-11-02T01:00:00Z")));
    [Fact] public void TC_324_year_rollover() => Assert.Equal(DateTimeOffset.Parse("2027-01-01T17:00:00Z"), OperationalRules.RentalStart(DateTimeOffset.Parse("2026-12-31T18:00:00Z")));
    [Fact] public void TC_325_terminal_restart() => Assert.False(MissionRules.CanTransition(MissionStatus.COMPLETED, MissionStatus.RUNNING));
    [Fact] public void TC_326_skip_schedule() => Assert.False(MissionRules.CanTransition(MissionStatus.PENDING, MissionStatus.RUNNING));
    [Fact] public void TC_327_unknown_sensor_with_farm() => Assert.True(new CreateDeviceIncidentValidator().Validate(new CreateDeviceIncidentRequest(null, "No sensor data", FarmId:1)).IsValid);
    [Fact] public void TC_328_unknown_sensor_without_farm() => Assert.False(new CreateDeviceIncidentValidator().Validate(new CreateDeviceIncidentRequest(null, "No sensor data")).IsValid);
    [Fact] public void TC_329_zero_cost() => Assert.True(new CultivationActivityValidator().Validate(new CultivationActivityRequest(1, new(2026,11,2), "WATERING", "Watered north beds", null, null) with { CostVnd=0 }).IsValid);
    [Fact] public void TC_330_negative_cost() => Assert.False(new CultivationActivityValidator().Validate(new CultivationActivityRequest(1, new(2026,11,2), "WATERING", "Watered north beds", null, null) with { CostVnd=-1 }).IsValid);
    [Fact] public void TC_331_unknown_outcome() => Assert.True(new CompleteCropSeasonValidator().Validate(new CompleteCropSeasonRequest(1,null,null,null,null,null)).IsValid);
    [Fact] public void TC_332_negative_yield() => Assert.False(new CompleteCropSeasonValidator().Validate(new CompleteCropSeasonRequest(1,null,null,null,null,null) with { YieldKg=-1 }).IsValid);
    [Fact] public void TC_333_negative_rental() => Assert.Throws<ArgumentOutOfRangeException>(() => CropFlexCalculator.Enrollment(-1, new CropFlexTerms(500,2000,2)));
    [Fact] public void TC_335_overflow_support() => Assert.Throws<OverflowException>(() => CropFlexCalculator.Support(CropFlexCalculator.MaximumAmountVnd,0,1,0,5000,0));
    private static CreateCropConditionRequest Intake() => new(1,2,"Tomato","Leaves turning yellow",[3]);
    [Fact] public void TC_337_excess_sensor_refs() => Assert.False(new CreateCropConditionValidator().Validate(Intake() with { SensorChannelIds=Enumerable.Range(1,51).ToArray() }).IsValid);
    [Fact] public void TC_338_missing_crop() => Assert.False(new CreateCropConditionValidator().Validate(Intake() with { Crop=" " }).IsValid);
    [Fact] public void TC_339_valid_recommendation() => Assert.True(new CropConsultationValidator().Validate(new CropConsultationRequest(1,"Inspect leaf undersides",true)).IsValid);
    [Fact] public void TC_340_zero_revision() => Assert.False(new CropConsultationValidator().Validate(new CropConsultationRequest(0,"Inspect leaf undersides",true)).IsValid);
}
