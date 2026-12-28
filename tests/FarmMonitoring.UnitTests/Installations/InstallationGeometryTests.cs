using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Installations;
using FluentValidation;

namespace FarmMonitoring.UnitTests;

public sealed class InstallationGeometryTests
{
    private static BoundaryPolygon Box(double x, double y, double size) =>
        new("Polygon", [[[x, y], [x + size, y], [x + size, y + size], [x, y + size]]]);
    private static readonly BoundaryPolygon Farm = Box(106, 10, .04);
    private static readonly BoundaryPolygon First = Box(106, 10, .01);
    private static readonly InstallationSurveyGeometry Survey = new(7, "Vườn", "Địa chỉ", Farm, null, 10, 106,
        [new(20, "Zone một", "Xoài", First), new(21, "Zone hai", null, Box(106.02, 10.02, .01))]);
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    private static InstallationBoundaryInput Manual(BoundaryPolygon boundary) => new(boundary, "MANUAL", true);

    [Fact]
    public void Overlapping_zones_are_rejected_but_shared_edges_are_valid()
    {
        var input = new InstallationGeometryInput(7, Manual(Farm),
            [new(20, Manual(First)), new(21, Manual(Box(106.005, 10, .01)))]);
        Assert.Throws<ValidationException>(() => InstallationGeometryValidation.Prepare(input, Survey, null, 2, Now));
        var result = InstallationGeometryValidation.Prepare(input with
        {
            Zones = [new(20, Manual(First)), new(21, Manual(Box(106.01, 10, .01)))]
        }, Survey, null, 2, Now);
        Assert.True(result.ReadyFor([20, 21]));
        var progress = FieldBoundaryProgress.From(result, [20, 21]);
        Assert.True(progress.Complete);
        Assert.Equal(new[] { 20, 21 }, progress.ConfirmedZoneIds);
        Assert.False(FieldBoundaryProgress.From(result, [20, 21, 22]).Complete);
    }

    [Fact]
    public void Partial_GPS_draft_preserves_points_and_incomplete_confirmation()
    {
        var partial = new InstallationBoundaryInput(null, "GPS", false,
            [new FieldBoundaryPoint(106, 10, "GPS", Accuracy: 5, CollectedAt: Now, Status: "CONFIRMED")]);
        var result = InstallationGeometryValidation.Prepare(new(7, partial, []), Survey, null, 2, Now);
        Assert.Single(result.Farm!.Points!);
        Assert.Null(result.Farm.ConfirmedBy);
        var progress = FieldBoundaryProgress.From(result, [20, 21]);
        Assert.False(progress.Complete);
        Assert.Empty(progress.ConfirmedZoneIds);
        Assert.False(result.CompleteFor([20, 21]));
    }

    [Fact]
    public void Saving_unchanged_measurement_preserves_original_technician_and_timestamp()
    {
        var input = new InstallationGeometryInput(7, new(Farm, "SURVEY_CONFIRMED", true), []);
        var initial = InstallationGeometryValidation.Prepare(input, Survey, null, 2, Now);
        var resumed = InstallationGeometryValidation.Prepare(input, Survey, initial, 3, Now.AddHours(1));
        Assert.Equal(2, resumed.Farm!.ConfirmedBy);
        Assert.Equal(Now, resumed.Farm.ConfirmedAt);
        Assert.True(resumed.Farm.AreaM2 > 0);
    }

    [Fact]
    public void Agreed_scope_discrepancy_blocks_publication_even_with_complete_geometry()
    {
        var input = new InstallationGeometryInput(7, Manual(Farm),
            [new(20, Manual(First)), new(21, Manual(Survey.Zones[1].Boundary!))], "Khác phạm vi thuê", true);
        var result = InstallationGeometryValidation.Prepare(input, Survey, null, 2, Now);
        Assert.True(result.CompleteFor([20, 21]));
        Assert.False(result.ReadyFor([20, 21]));
    }
}
