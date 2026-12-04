using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Installations;
using FluentValidation;

namespace FarmMonitoring.UnitTests;

public sealed class SurveyVerificationTests
{
    private static readonly BoundaryPolygon Polygon = new("Polygon", [[[106, 10], [106.01, 10], [106, 10.01], [106, 10]]]);
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void B133_mark_applies_only_to_the_named_observed_check()
    {
        var zone = new OnlineReportZone(Guid.NewGuid(), "Zone A", "Xoài", null, null, "Dốc", null, "Tốt", "GRID",
            null, [], null, null, null, "Ổ cắm", null, "ON_SITE_OBSERVED", Polygon,
            VerifiedChecks: ["crop"], DeviceRecommendations: [new(1, 1, null)]);
        var report = new OnlineReportContent("Farm A", "A", null, "ha", null, null, null, null, "UNVERIFIED",
            Polygon, null, null, [zone], SurveyChannel: "ON_SITE", RentalPlanVersion: 1, IsZoneExpansion: true);
        var checks = SurveyVerification.Build(report, new Dictionary<Guid, int> { [zone.Key] = 9 });
        Assert.Single(checks, x => x.VerifiedBySurvey && !x.Required && x.Kind == "crop");
        Assert.All(checks.Where(x => x.ZoneId == 9 && x.Kind != "crop"), x => Assert.True(x.Required));
        Assert.Single(checks, x => x.ZoneId == null && x.Kind == "boundary" && !x.Required);
        var crop = checks.Single(x => x.Kind == "crop");
        Assert.Throws<ValidationException>(() => SurveyVerification.Merge(checks, [], [new(crop.Id, "VERIFIED", "Tốt")], 1, Now));
        Assert.Equal("DIFFERENT", Assert.Single(SurveyVerification.Merge(checks, [],
            [new(crop.Id, "DIFFERENT", "Sâu bệnh", Impact: "NONE")], 1, Now)).Outcome);
    }

    [Fact]
    public void B133_inherited_points_must_match_the_reference_and_have_no_gps_metadata()
    {
        var survey = new InstallationSurveyGeometry(2, "Farm A", null, Polygon, null, null, null,
            [new FieldZone(9, "Zone A", null, Polygon)], true);
        var inherited = Polygon.Coordinates[0][..^1].Select((p, i) =>
            new FieldBoundaryPoint(p[0], p[1], "DRAWN", Sequence: i + 1, Id: "AE-" + (i + 1), OriginPointId: "AE-" + (i + 1))).ToArray();
        InstallationGeometryInput Draft(FieldBoundaryPoint[] points, bool confirmed) =>
            new(2, null, [new(9, new(Polygon, "GPS", confirmed, points))]);
        var draft = InstallationGeometryValidation.Prepare(Draft(inherited, false), survey, null, 5, Now);
        Assert.False(draft.Zones[0].Shape.ConfirmedOnSite);
        Assert.Throws<ValidationException>(() => InstallationGeometryValidation.Prepare(Draft(inherited, true), survey, null, 5, Now));
        var measured = inherited.ToArray();
        measured[1] = measured[1] with { Source = "GPS", Accuracy = 4, CollectedAt = Now };
        var actual = InstallationGeometryValidation.Prepare(Draft(measured, true), survey, draft, 5, Now);
        Assert.Equal("AE-2", actual.Zones[0].Shape.Points![1].OriginPointId);
        Assert.Null(actual.Zones[0].Shape.Points![0].CollectedAt);
        measured[0] = measured[0] with { CollectedAt = Now };
        Assert.Throws<ValidationException>(() => InstallationGeometryValidation.Prepare(Draft(measured, true), survey, draft, 5, Now));
    }
}
