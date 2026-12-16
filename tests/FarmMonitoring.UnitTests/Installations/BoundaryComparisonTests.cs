using System.Diagnostics;
using System.Text.Json;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Installations;
using FluentValidation;
using Xunit.Abstractions;

namespace FarmMonitoring.UnitTests;

public sealed class BoundaryComparisonTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    // WGS84 equatorial metres per degree. The reference box is centered on latitude zero.
    private static double[] P(double x, double y) => [x / 111319.49079327357, y / 110574.27582159436];
    private static BoundaryPolygon Ring(params double[][] points) => new("Polygon", [points]);
    private static BoundaryPolygon Box(double x, double y, double width, double height) =>
        Ring(P(x,y), P(x+width,y), P(x+width,y+height), P(x,y+height));
    private static readonly BoundaryPolygon Square = Box(0,-50,100,100);
    private static BoundaryComparisonResult Compare(BoundaryPolygon polygon) => BoundaryComparison.Calculate(Square, polygon, Now);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData(3, 5, "WITHIN")]
    [InlineData(3.001, 0, "REVIEW")]
    [InlineData(5, 0, "REVIEW")]
    [InlineData(5.001, 0, "LARGE")]
    [InlineData(0.7, 5.001, "REVIEW")]
    [InlineData(0.7, 4.27, "WITHIN")]
    public void Applies_inclusive_limits(double distance, double percent, string expected)
    {
        var result = Compare(Square);
        var value = result with { Metrics = result.Metrics! with
            { HausdorffDistanceMeters = distance, AreaDifferencePercent = percent } };
        Assert.Equal(expected, value.Tolerance);
        Assert.Null((value with { Metrics = null }).Tolerance);
        Assert.Null((value with { AlgorithmVersion = 1 }).Tolerance);
    }

    [Fact]
    public void Small_shift_is_verified_but_scope_and_zone_notes_are_independent()
    {
        var actual = InstallationGeometryValidation.Prepare(new(7, Manual(Box(1,-50,100,100)), []), Survey,null,2,Now);
        SurveyCheck[] checks = [new("farm", "Farm", "boundary", "Farm", null, true)];
        string Outcome(InstallationGeometry g) => Assert.Single(SurveyVerification.View(checks, [], g, Survey).Results).Outcome;
        Assert.Equal("VERIFIED", Outcome(actual));
        Assert.Equal("DIFFERENT", Outcome(actual with { ChangesAgreedScope = true, Discrepancy = "scope" }));
        actual.ValidateBoundaryNotes();
        var far = actual.Farm! with { Comparison = Compare(Box(6,-50,100,100)) };
        var draft = actual with { Zones = [new(20, far)], ScopeDiscrepancies = [new(null, "Farm only", false)] };
        Assert.Throws<ValidationException>(() => draft.ValidateBoundaryNotes());
        (draft with { ScopeDiscrepancies = [new(20, "Zone note", false)] }).ValidateBoundaryNotes();
    }

    [Fact]
    public void Same_ring_rotated_reversed_or_subdivided_has_zero_error()
    {
        var v = Square.Coordinates[0];
        foreach (var shape in new[] { Square, Ring(v[2],v[3],v[0],v[1]), Ring(v.Reverse().ToArray()),
            Ring(v[0],P(25,-50),P(75,-50),v[1],v[2],v[3]) })
        {
            var result = Compare(shape);
            Assert.Equal(shape.Coordinates[0].Length, result.Points.Length);
            Assert.All(result.Points, p => Assert.InRange(p.DistanceMeters, 0, 1e-9));
            Assert.Equal(100, result.Metrics!.IouPercent, 8);
            Assert.Equal(10000, result.Metrics.SurveyAreaM2, 7);
            Assert.Equal(0, result.Metrics.HausdorffDistanceMeters, 8);
            Assert.Equal(0, result.Metrics.BoundaryMeanDistanceMeters, 8);
        }
    }

    [Fact]
    public void Projection_handles_inside_outside_closing_edge_corner_tie_and_repeated_edge()
    {
        var rows = Compare(Ring(P(25,-48),P(75,-52),P(103,-54),P(100,50),P(-2,0))).Points;
        Assert.Equal((1,2), (rows[0].SegmentStart,rows[0].SegmentEnd));
        Assert.Equal(1, rows[1].SegmentStart);
        Assert.Equal(2, rows[0].DistanceMeters, 8);
        Assert.Equal(2, rows[1].DistanceMeters, 8);
        Assert.Equal(P(25,-50)[0], rows[0].ReferenceLongitude, 12);
        Assert.Equal(P(25,-50)[1], rows[0].ReferenceLatitude, 12);
        Assert.Equal(5, rows[2].DistanceMeters, 8);
        Assert.Equal(1, rows[2].SegmentStart);
        Assert.Equal((4,1), (rows[4].SegmentStart,rows[4].SegmentEnd));
    }

    [Fact]
    public void Half_farm_has_zero_vertex_error_but_missing_area_and_nonzero_reverse_distance()
    {
        var m = Compare(Box(0,-50,50,100)).Metrics!;
        Assert.Equal(0, m.PointMaxDistanceMeters, 8);
        Assert.Equal(50, m.HausdorffDistanceMeters, 7);
        Assert.Equal(50, m.AreaDifferencePercent, 7);
        Assert.Equal(50, m.IouPercent, 7);
        Assert.Equal(5000, m.SurveyOnlyAreaM2, 6);
        Assert.Equal(0, m.ActualOnlyAreaM2, 6);
        Assert.Equal(2500d / 300, m.ActualToSurveyMeanMeters, 6);
        Assert.Equal(7500d / 400, m.SurveyToActualMeanMeters, 6);
        Assert.InRange(m.MaxSampleGapMeters, 0, .25000001);
    }

    [Fact]
    public void Shifted_equal_area_and_disjoint_polygons_have_distinct_overlap()
    {
        var m = Compare(Box(20,-50,100,100)).Metrics!;
        Assert.Equal(0, m.AreaDifferenceM2, 7);
        Assert.Equal(8000, m.IntersectionAreaM2, 7);
        Assert.Equal(12000, m.UnionAreaM2, 7);
        Assert.Equal(2000, m.ActualOnlyAreaM2, 7);
        Assert.Equal(200d / 3, m.IouPercent, 7);
        Assert.Equal(20, m.HausdorffDistanceMeters, 7);
        Assert.Equal(0, Compare(Box(200,0,10,10)).Metrics!.IouPercent);
    }

    [Fact]
    public void Densification_detects_interior_peak_on_diagonal_between_matching_vertices()
    {
        var m = Compare(Ring(P(0,-50),P(100,-50),P(100,50))).Metrics!;
        Assert.Equal(0, m.PointMaxDistanceMeters, 8);
        Assert.InRange(Math.Abs(m.HausdorffDistanceMeters - Math.Sqrt(5000)), 0, m.MaxSampleGapMeters / 2);
        Assert.InRange(Math.Abs(m.ActualToSurveyMeanMeters - 25 * Math.Sqrt(2) / (2 + Math.Sqrt(2))), 0, m.MaxSampleGapMeters / 2);
    }

    [Fact]
    public void Invalid_zero_edge_crossing_and_collinear_rings_are_rejected()
    {
        foreach (var shape in new[] { Ring(P(0,0),P(1,1),P(0,1),P(1,0)), Ring(P(0,0),P(0,0),P(1,0),P(0,1)),
            Ring(P(0,0),P(1,1),P(2,2)), Ring(P(0,0),P(1,0),[106,91]) })
            Assert.Throws<ValidationException>(() => Compare(shape));
    }

    [Fact]
    public void Missing_shapes_and_legacy_json_are_not_perfect_matches()
    {
        foreach (var result in new[] { BoundaryComparison.Calculate(null, Square, Now),
            BoundaryComparison.Calculate(Square, null, Now), BoundaryComparison.Calculate(null, null, Now) })
        {
            Assert.Equal("INSUFFICIENT_DATA", result.Status);
            Assert.Null(result.Metrics);
            Assert.Empty(result.Points);
        }
        const string old = """{"farmId":7,"farm":{"method":"MANUAL","confirmedOnSite":true},"zones":[]}""";
        var draft = JsonSerializer.Deserialize<StoredFieldReportDraft>("{\"report\":{},\"geometry\":" + old + "}", Json);
        Assert.Null(draft!.Geometry!.Farm!.Comparison);
        var snapshot = JsonSerializer.Deserialize<InstallationGeometry>(old, Json);
        Assert.Null(snapshot!.Farm!.Comparison);
    }

    private static InstallationBoundaryInput Manual(BoundaryPolygon b) => new(b, "MANUAL", true,
        b.Coordinates[0].Select((p,i) => new FieldBoundaryPoint(p[0],p[1],"MANUAL", Sequence:i+1)).ToArray());
    private static readonly InstallationSurveyGeometry Survey = new(7,"Farm",null,Square,null,0,0,
        [new(20,"A",null,Box(10,-20,20,20)), new(21,"B",null,Box(60,10,20,20))]);

    [Fact]
    public void Manual_coordinates_survive_without_GPS_or_snapping_and_source_validation_still_applies()
    {
        var b = Box(2,-48,96,96);
        var manual = Manual(b);
        InstallationBoundary Save(InstallationBoundaryInput input) =>
            InstallationGeometryValidation.Prepare(new(7,input,[]), Survey,null,2,Now).Farm!;
        var saved = Save(manual);
        Assert.Equal("MANUAL",saved.Method);
        Assert.Equal(manual.Points,saved.Points);
        Assert.All(saved.Points!, p => { Assert.Equal("MANUAL",p.Source); Assert.Null(p.GpsAccuracy); });
        Assert.Equal(b.Coordinates[0][0], saved.Boundary!.Coordinates[0][0]);
        Assert.Equal(2, saved.Comparison!.Points[0].DistanceMeters, 8);
        var gps = Manual(Box(8,-42,84,84)).Points!.Select(p => p with { Source="GPS", Accuracy=2, CollectedAt=Now }).ToArray();
        Assert.Throws<ValidationException>(() => Save(manual with { Points=gps }));
        Assert.Throws<ValidationException>(() => Save(manual with { Method="GPS", Points=gps }));
        Assert.Throws<ValidationException>(() => Save(manual with { Method="GPS" }));
        Assert.Equal("GPS", Save(new(Box(8,-42,84,84),"GPS",true,gps)).Points![0].Source);
        Assert.Equal(saved.Points, Save(manual).Points);
    }

    [Fact]
    public void Independent_scopes_edit_undo_and_read_only_farm()
    {
        var a = Manual(Survey.Zones[0].Boundary!);
        var b = Manual(Survey.Zones[1].Boundary!);
        var input = new InstallationGeometryInput(7, Manual(Square), [new(20,a),new(21,b)]);
        var initial = InstallationGeometryValidation.Prepare(input,Survey,null,2,Now);
        var edit = input with { Zones=[new(21,b),new(20,Manual(Box(12,-20,18,20)))] };
        var updated = InstallationGeometryValidation.Prepare(edit,Survey,initial,2,Now.AddMinutes(1));
        Assert.Same(initial.Farm!.Comparison,updated.Farm!.Comparison);
        Assert.Same(initial.Zones[1].Shape.Comparison,updated.Zones[0].Shape.Comparison);
        Assert.Equal(90,updated.Zones[1].Shape.Comparison!.Metrics!.IouPercent,6);
        var undo = InstallationGeometryValidation.Prepare(input,Survey,updated,2,Now.AddMinutes(2));
        Assert.Equal(initial.Zones[0].Shape.Comparison!.GeometryId,undo.Zones[0].Shape.Comparison!.GeometryId);
        Assert.Equal(Now.AddMinutes(2),undo.Zones[0].Shape.Comparison!.CalculatedAt);
        var readOnly = Survey with { FarmReadOnly=true };
        Assert.Throws<ValidationException>(() => InstallationGeometryValidation.Prepare(input,readOnly,null,2,Now));
        var expanded = InstallationGeometryValidation.Prepare(input with { Farm=null },readOnly,null,2,Now);
        Assert.Equal("OFFICIAL",expanded.Farm!.Method);
        Assert.Null(expanded.Farm.Comparison);
        Assert.True(expanded.ReadyFor([20,21]));
    }

    [Fact]
    public void Reopen_remove_point_and_reconfirm_never_reuse_final_metrics_for_an_open_ring()
    {
        var manual = Manual(Square);
        var original = InstallationGeometryValidation.Prepare(new(7, manual, []), Survey, null, 2, Now);
        var reopened = InstallationGeometryValidation.Prepare(new(7, manual with
        {
            Boundary = null, Points = manual.Points![..^1], ConfirmedOnSite = false
        }, []), Survey, original, 2, Now.AddSeconds(1));
        Assert.Equal("INSUFFICIENT_DATA", reopened.Farm!.Comparison!.Status);
        Assert.Null(reopened.Farm.Comparison.Metrics);
        var three = Manual(Ring(Square.Coordinates[0][..^1]));
        var updated = InstallationGeometryValidation.Prepare(new(7, three, []), Survey, reopened, 2, Now.AddSeconds(2));
        Assert.Equal(3, updated.Farm!.Comparison!.Points.Length);
        Assert.Equal(50, updated.Farm.Comparison.Metrics!.IouPercent, 7);
        Assert.NotEqual(original.Farm!.Comparison!.GeometryId, updated.Farm.Comparison.GeometryId);
    }

    [Fact]
    public void Refresh_legacy_draft_and_changed_reference_without_mutating_original_snapshot()
    {
        var saved = InstallationGeometryValidation.Prepare(new(7, Manual(Square), []), Survey, null, 2, Now);
        var old = saved with { Farm = saved.Farm! with { Comparison = null } };
        var updated = BoundaryComparison.Refresh(old, Survey, Now.AddMinutes(1));
        Assert.Null(old.Farm!.Comparison);
        Assert.Equal(100, updated.Farm!.Comparison!.Metrics!.IouPercent, 8);
        var revised = BoundaryComparison.Refresh(updated, Survey with { Boundary = Box(20, -50, 100, 100) }, Now.AddMinutes(2));
        Assert.NotEqual(updated.Farm.Comparison.GeometryId, revised.Farm!.Comparison!.GeometryId);
        Assert.Equal(200d / 3, revised.Farm.Comparison.Metrics!.IouPercent, 7);
        Assert.Equal(Now, revised.Farm.ConfirmedAt);
        Assert.Null(BoundaryComparison.Refresh(updated, Survey with { Boundary = null }, Now).Farm!.Comparison!.Metrics);
    }

    [Fact]
    public void Uneven_samples_and_reversed_traversal_do_not_bias_boundary_average()
    {
        var ring = Box(20, -50, 100, 100).Coordinates[0];
        var sparse = Compare(Ring(ring)).Metrics!;
        var dense = Compare(Ring(ring[3], ring[2], ring[1], P(119.9, -50), P(119.8, -50), P(119.7, -50), ring[0])).Metrics!;
        Assert.InRange(Math.Abs(dense.BoundaryMeanDistanceMeters - sparse.BoundaryMeanDistanceMeters), 0, .001);
        Assert.Equal(sparse.HausdorffDistanceMeters, dense.HausdorffDistanceMeters, 7);
        Assert.Equal(sparse.IouPercent, dense.IouPercent, 7);
    }

    [Fact]
    public void Maximum_vertices_are_bounded_and_repeatable()
    {
        var ring = Ring(Enumerable.Range(0,499).Select(i => P(500*Math.Cos(i*2*Math.PI/499),500*Math.Sin(i*2*Math.PI/499))).ToArray());
        var watch = Stopwatch.StartNew();
        var result = InstallationGeometryValidation.Prepare(new(7,Manual(ring),[]),Survey with { Boundary=ring },null,2,Now);
        watch.Stop();
        var comparison = result.Farm!.Comparison!;
        output.WriteLine($"499 vertices each: {watch.Elapsed.TotalMilliseconds:F2} ms, max gap {comparison.Metrics!.MaxSampleGapMeters:F4} m");
        Assert.Equal(499,comparison.Points.Length);
        Assert.InRange(comparison.Metrics.HausdorffDistanceMeters,0,1e-8);
        Assert.InRange(comparison.Metrics.MaxSampleGapMeters,0,.39);
        Assert.Equal(100,comparison.Metrics.IouPercent,7);
    }
}
