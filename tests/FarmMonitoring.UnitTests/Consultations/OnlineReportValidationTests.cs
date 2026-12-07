using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Installations;
using FluentValidation;

namespace FarmMonitoring.UnitTests;

public sealed class OnlineReportValidationTests
{
    private static BoundaryPolygon Box(double x, double y, double size) =>
        new("Polygon", [[[x, y], [x + size, y], [x + size, y + size], [x, y + size]]]);

    private static OnlineReportZone Zone(string name, BoundaryPolygon? boundary = null) =>
        new(Guid.NewGuid(), name, "Cà phê", 1, "Đang sinh trưởng", null, "Đất dốc", "Phát triển bình thường", "UNKNOWN", null, ["MOISTURE", "LIGHT"],
            null, null, "Theo dõi mùa khô", null, "Không có", "UNVERIFIED", boundary,
            DeviceRecommendations: [new(7, 1, null)], RentalMonths: 6, CropFlex: new("NONE"));

    private static OnlineReportContent Report(BoundaryPolygon? farm, params OnlineReportZone[] zones) =>
        new("Vườn", "Cần Thơ", 3, "ha", "Cà phê", "Vườn đang sinh trưởng", "Theo dõi đất", null,
            "CUSTOMER", farm, null, null, zones, RequestedInstallationAt: DateTimeOffset.UtcNow.AddDays(2), RentalPlanVersion: 1);

    [Fact]
    public void PreservesManualZonesAndAllowsSharedEdges()
    {
        var zones = new[] { Zone("A", Box(106, 10, 1)), Zone("B", Box(107, 10, 1)), Zone("C") };
        var saved = OnlineReportService.Validate(Report(Box(106, 10, 2), zones), true);
        Assert.Equal(3m, saved.DeclaredArea);
        Assert.True(saved.PolygonAreaM2 > 0);
        Assert.Equal(zones.Select(z => z.Key), saved.Zones.Select(z => z.Key));
        Assert.Equal(2, saved.Zones[0].Monitoring?.Length);
        Assert.Null(saved.Zones[2].Boundary);
        Assert.Null(saved.Zones[2].PolygonAreaM2);
    }

    [Fact]
    public void RejectsOverlapInvalidAndOutsidePolygons()
    {
        var farm = Box(106, 10, 2);
        Assert.Throws<ValidationException>(() => OnlineReportService.Validate(Report(farm, Zone("A", Box(106, 10, 1)),
            Zone("B", Box(106.5, 10.5, 1))), false));
        Assert.Throws<ValidationException>(() => OnlineReportService.Validate(Report(farm, Zone("A", Box(107.5, 10, 1))), false));
        var invalid = new BoundaryPolygon("Polygon", [[[106, 10], [107, 11], [106, 11], [107, 10]]]);
        Assert.Throws<ValidationException>(() => OnlineReportService.Validate(Report(invalid, Zone("A")), false));
    }

    [Fact]
    public void AllowsIncompleteDraftAndAggregatesFarmAndZoneErrorsOnSend()
    {
        Assert.Empty(OnlineReportService.Validate(Report(null), false).Zones);
        Assert.Throws<ValidationException>(() => OnlineReportService.Validate(Report(null), true));
        Assert.Throws<ValidationException>(() => OnlineReportService.Validate(Report(null, Zone("A")), true));
        var boundary = Box(106, 10, 1);
        var first = Zone("A") with { Crop = null, Growth = " ", CropCondition = "—", Power = "" };
        var second = Zone("B") with { Description = null, Name = " ", Notes = null, Power = "NO_GRID" };
        var incomplete = Report(boundary, first, second) with
        {
            FarmName = "", Address = "  ", DeclaredArea = null, Crop = null, Description = null,
            MonitoringNeeds = null, RequestedInstallationAt = null
        };
        var errors = Assert.Throws<ValidationException>(() => OnlineReportService.Validate(incomplete, true)).Errors
            .Select(error => error.PropertyName).ToArray();
        Assert.Equal(new[] { "farm.farmName", "farm.address", "farm.declaredArea", "farm.crop", "farm.description",
            "farm.monitoringNeeds", "farm.requestedInstallationAt", $"zones.{first.Key}.crop", $"zones.{first.Key}.growth",
            $"zones.{first.Key}.cropCondition", $"zones.{first.Key}.power", $"zones.{second.Key}.name", $"zones.{second.Key}.description",
            $"zones.{second.Key}.notes", $"zones.{second.Key}.powerNotes" }, errors);
        Assert.Equal(2, OnlineReportService.Validate(incomplete, false).Zones.Length);
        Assert.Single(OnlineReportService.Validate(Report(boundary, Zone("A")), true).Zones);
    }

    [Fact]
    public void OnSiteConsultationDoesNotRequireFarmConditions()
    {
        var report = Report(Box(106, 10, 1), Zone("A")) with
        {
            SurveyChannel = "ON_SITE", Description = null, VerificationVersion = 1
        };
        OnlineReportSubmissionValidation.EnsureComplete(report, DateTimeOffset.UtcNow);
        Assert.DoesNotContain(SurveyVerification.Build(report), item => item.Id == "farm:conditions");
        Assert.Contains(SurveyVerification.Build(report with { Description = "Existing conditions" }),
            item => item.Id == "farm:conditions");
    }

    [Fact]
    public void SupportsDht11AndSoilMoistureAndValidatesDeviceRecommendations()
    {
        var recommendation = new OnlineReportDeviceRecommendation(7, 2, "Zone A · gần bồn nước");
        var zone = Zone("A") with { Monitoring = ["MOISTURE", "AIR_HUMIDITY", "TEMPERATURE"], DeviceRecommendations = [recommendation] };
        var valid = Report(Box(106, 10, 1), zone) with { RentalMonths = 12, RequestedInstallationAt = DateTimeOffset.UtcNow.AddDays(2) };
        Assert.Equal(3, OnlineReportService.Validate(valid, true).Zones[0].Monitoring?.Length);
        Assert.Throws<ValidationException>(() => OnlineReportService.Validate(valid with { Zones = [zone with { RentalMonths = null }] }, true));
        Assert.Throws<ValidationException>(() => OnlineReportService.Validate(valid with
        {
            Zones = [zone with { DeviceRecommendations = [recommendation with { PublicContentId = null }] }]
        }, true));
    }
}
