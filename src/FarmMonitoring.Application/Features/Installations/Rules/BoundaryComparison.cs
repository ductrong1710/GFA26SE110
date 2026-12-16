using System.Security.Cryptography;
using System.Text.Json;
using FarmMonitoring.Application.Features.Farms;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Overlay;
using NetTopologySuite.Operation.OverlayNG;

namespace FarmMonitoring.Application.Features.Installations;

public sealed record BoundaryPointComparison(int Sequence, double Latitude, double Longitude, int SegmentStart, int SegmentEnd,
    double ReferenceLatitude, double ReferenceLongitude, double DistanceMeters);

public sealed record BoundaryMetrics(double SurveyAreaM2, double ActualAreaM2, double AreaDifferenceM2,
    double AreaDifferencePercent, double IntersectionAreaM2, double UnionAreaM2, double SurveyOnlyAreaM2,
    double ActualOnlyAreaM2, double IouPercent, double PointMeanDistanceMeters, double PointMaxDistanceMeters,
    double ActualToSurveyMeanMeters, double SurveyToActualMeanMeters, double BoundaryMeanDistanceMeters,
    double HausdorffDistanceMeters, double MaxSampleGapMeters);

public sealed record BoundaryComparisonResult(string Status, int AlgorithmVersion, string GeometryId,
    DateTimeOffset CalculatedAt, int SurveyPointCount, int ActualPointCount,
    BoundaryPointComparison[] Points, BoundaryMetrics? Metrics)
{
    // A legacy snapshot keeps its original verification rules until a new draft is calculated.
    public string? Tolerance => AlgorithmVersion < 2 || Metrics is null ? null :
        Metrics.HausdorffDistanceMeters > 5 ? "LARGE" :
        Metrics.HausdorffDistanceMeters > 3 || Math.Abs(Metrics.AreaDifferencePercent) > 5 ? "REVIEW" : "WITHIN";
}

public static class BoundaryComparison
{
    private const int Version = 2;
    private const double TargetGap = 0.25;
    private const int SampleBudget = 8192;

    // WGS84 local linearization at the AE bounding box center. Affine, so subdivision
    // of a straight GeoJSON edge does not bend it. One frame per farm or zone.
    private readonly record struct Frame(double Lon, double Lat, double East, double North)
    {
        public static Frame From(double[][] ring)
        {
            const double rad = Math.PI / 180, a = 6378137, e2 = 0.0066943799901413165;
            var lon = (ring.Min(p => p[0]) + ring.Max(p => p[0])) / 2;
            var lat = (ring.Min(p => p[1]) + ring.Max(p => p[1])) / 2;
            var sin = Math.Sin(lat * rad);
            var w = Math.Sqrt(1 - e2 * sin * sin);
            return new(lon, lat, rad * a * Math.Cos(lat * rad) / w, rad * a * (1 - e2) / (w * w * w));
        }

        public Coordinate Project(double[] p) => new((p[0] - Lon) * East, (p[1] - Lat) * North);
    }

    private readonly record struct Hit(int Edge, double X, double Y, double Distance);

    // Closed ring. Strict comparison keeps the first edge in AE order for ties.
    private static Hit Nearest(double x, double y, Coordinate[] ring)
    {
        double min = double.PositiveInfinity, qx = 0, qy = 0;
        var edge = 0;
        for (var i = 0; i < ring.Length - 1; i++)
        {
            var a = ring[i];
            var b = ring[i + 1];
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var length2 = dx * dx + dy * dy;
            var t = length2 == 0 ? 0 : Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / length2, 0, 1);
            var px = t == 1 ? b.X : a.X + t * dx;
            var py = t == 1 ? b.Y : a.Y + t * dy;
            var distance2 = (x - px) * (x - px) + (y - py) * (y - py);
            if (distance2 >= min) continue;
            (edge, qx, qy, min) = (i, px, py, distance2);
        }
        return new(edge, qx, qy, Math.Sqrt(min));
    }

    // Trapezoidal integration weighted by arc length. Both endpoints of each
    // subinterval contribute half its length, including the closing edge.
    private static (double Mean, double Max, double Gap) Sample(Coordinate[] from, Coordinate[] to, double perimeter)
    {
        var step = Math.Max(TargetGap, perimeter / SampleBudget);
        double integral = 0, maximum = 0, gap = 0;
        for (var i = 0; i < from.Length - 1; i++)
        {
            var a = from[i];
            var b = from[i + 1];
            var length = a.Distance(b);
            var count = Math.Max(1, (int)Math.Ceiling(length / step));
            var width = length / count;
            gap = Math.Max(gap, width);
            for (var j = 0; j <= count; j++)
            {
                var t = (double)j / count;
                var distance = Nearest(j == count ? b.X : a.X + t * (b.X - a.X),
                    j == count ? b.Y : a.Y + t * (b.Y - a.Y), to).Distance;
                integral += width * distance * (j == 0 || j == count ? 0.5 : 1);
                maximum = Math.Max(maximum, distance);
            }
        }
        return (integral / perimeter, maximum, gap);
    }

    // A subsequent draft save or submission may carry no geometry (legacy draft,
    // rework). Refresh only the new working copy, never the source snapshot.
    public static InstallationGeometry Refresh(InstallationGeometry geometry, InstallationSurveyGeometry survey, DateTimeOffset now)
    {
        InstallationBoundary Update(InstallationBoundary shape, BoundaryPolygon? reference) => shape with
        {
            Comparison = Calculate(reference, shape.ConfirmedOnSite ? shape.Boundary : null, now, shape.Comparison)
        };
        var zones = survey.Zones.ToDictionary(z => z.Id);
        return geometry with
        {
            Farm = survey.FarmReadOnly || geometry.Farm is null ? geometry.Farm : Update(geometry.Farm, survey.Boundary),
            Zones = geometry.Zones.Select(z => z with
            {
                Shape = Update(z.Shape, zones.GetValueOrDefault(z.ZoneId)?.Boundary)
            }).ToArray()
        };
    }

    public static BoundaryComparisonResult Calculate(BoundaryPolygon? reference, BoundaryPolygon? actual,
        DateTimeOffset now, BoundaryComparisonResult? previous = null)
    {
        var survey = BoundaryGeometry.Normalize(reference)?.Coordinates[0];
        var measured = BoundaryGeometry.Normalize(actual)?.Coordinates[0];
        var id = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { survey, measured })));
        if (previous is { AlgorithmVersion: Version } && previous.GeometryId == id) return previous;
        if (survey is null || measured is null)
            return new("INSUFFICIENT_DATA", Version, id, now, (survey?.Length ?? 1) - 1,
                (measured?.Length ?? 1) - 1, [], null);

        var frame = Frame.From(survey);
        var ae = survey.Select(frame.Project).ToArray();
        var ktv = measured.Select(frame.Project).ToArray();
        var first = new Polygon(new LinearRing(ae));
        var second = new Polygon(new LinearRing(ktv));
        var intersection = OverlayNGRobust.Overlay(first, second, SpatialFunction.Intersection).Area;
        intersection = Math.Clamp(intersection, 0, Math.Min(first.Area, second.Area));
        var union = first.Area + second.Area - intersection;
        var difference = Math.Abs(first.Area - second.Area);
        var points = new BoundaryPointComparison[ktv.Length - 1];
        for (var i = 0; i < points.Length; i++)
        {
            var hit = Nearest(ktv[i].X, ktv[i].Y, ae);
            points[i] = new(i + 1, measured[i][1], measured[i][0], hit.Edge + 1, (hit.Edge + 1) % (ae.Length - 1) + 1,
                frame.Lat + hit.Y / frame.North, frame.Lon + hit.X / frame.East, hit.Distance);
        }
        var forward = Sample(ktv, ae, second.Length);
        var reverse = Sample(ae, ktv, first.Length);
        return new("COMPUTED", Version, id, now, ae.Length - 1, points.Length, points,
            new(first.Area, second.Area, difference, difference / first.Area * 100, intersection, union,
                first.Area - intersection, second.Area - intersection, intersection / union * 100,
                points.Average(p => p.DistanceMeters), points.Max(p => p.DistanceMeters),
                forward.Mean, reverse.Mean, (forward.Mean + reverse.Mean) / 2,
                Math.Max(forward.Max, reverse.Max), Math.Max(forward.Gap, reverse.Gap)));
    }
}
