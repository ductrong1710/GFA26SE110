using System.Text.Json;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Farms;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Installations;

public sealed record InstallationBoundaryInput(BoundaryPolygon? Boundary, string Method, bool ConfirmedOnSite,
    FieldBoundaryPoint[]? Points = null);
public sealed record InstallationZoneBoundaryInput(int ZoneId, InstallationBoundaryInput Shape);
public sealed record InstallationScopeDiscrepancy(int? ZoneId, string? Discrepancy, bool ChangesAgreedScope);
public sealed record InstallationGeometryInput(int FarmId, InstallationBoundaryInput? Farm,
    InstallationZoneBoundaryInput[] Zones, string? Discrepancy = null, bool ChangesAgreedScope = false,
    InstallationScopeDiscrepancy[]? ScopeDiscrepancies = null);
public sealed record InstallationBoundary(BoundaryPolygon? Boundary, string Method, bool ConfirmedOnSite,
    FieldBoundaryPoint[]? Points, double? AreaM2, decimal? Latitude, decimal? Longitude, int? ConfirmedBy, DateTimeOffset? ConfirmedAt,
    BoundaryComparisonResult? Comparison = null);
public sealed record InstallationZoneBoundary(int ZoneId, InstallationBoundary Shape);
public sealed record InstallationGeometry(int FarmId, InstallationBoundary? Farm, InstallationZoneBoundary[] Zones,
    string? Discrepancy, bool ChangesAgreedScope, InstallationScopeDiscrepancy[]? ScopeDiscrepancies = null)
{
    public bool CompleteFor(IEnumerable<int> zoneIds) => Farm?.Boundary is not null && (Farm.ConfirmedOnSite || Farm.Method == "OFFICIAL") &&
        Zones.All(x => x.Shape is { Boundary: not null, ConfirmedOnSite: true }) &&
        Zones.Select(x => x.ZoneId).Order().SequenceEqual(zoneIds.Order());

    public void ValidateBoundaryNotes()
    {
        void Check(InstallationBoundary? shape, int? zoneId)
        {
            if (shape?.Comparison?.Tolerance is not ("REVIEW" or "LARGE")) return;
            var note = ScopeDiscrepancies is null && zoneId is null ? Discrepancy :
                ScopeDiscrepancies?.FirstOrDefault(item => item.ZoneId == zoneId)?.Discrepancy;
            if (string.IsNullOrWhiteSpace(note))
            {
                var scope = zoneId is null ? "trang trại" : $"Zone #{zoneId}";
                throw new ValidationException($"Ranh giới {scope} vượt 3 m hoặc chênh diện tích trên 5%. Hãy đo lại hoặc lưu giải trình cho phạm vi này trước khi gửi báo cáo.");
            }
        }
        Check(Farm, null);
        foreach (var zone in Zones) Check(zone.Shape, zone.ZoneId);
    }

    public bool ReadyFor(IEnumerable<int> zoneIds) => !ChangesAgreedScope && CompleteFor(zoneIds);
}
public sealed record InstallationSurveyGeometry(int FarmId, string FarmName, string? Address, BoundaryPolygon? Boundary,
    double? AreaM2, decimal? Latitude, decimal? Longitude, FieldZone[] Zones, bool FarmReadOnly = false, SurveyDevicePointReference[]? ProposedDevicePoints = null);
public sealed record SurveyDevicePointReference(Guid Key, int? ZoneId, int ProposalLineId, string? Sku,
    decimal? Latitude, decimal? Longitude, Guid? SensorGatewayKey, string EquipmentScope = "ZONE", string? Name = null,
    Guid? UavLandingPointKey = null);

public static class InstallationGeometryValidation
{
    public static InstallationGeometry Prepare(InstallationGeometryInput input, InstallationSurveyGeometry survey,
        InstallationGeometry? previous, int technician, DateTimeOffset now)
    {
        if (input.FarmId != survey.FarmId || input.Zones is null || input.Zones.Length > survey.Zones.Length ||
            input.Zones.Any(z => z?.Shape is null) || input.Zones.Select(z => z.ZoneId).Distinct().Count() != input.Zones.Length ||
            input.Zones.Any(z => survey.Zones.All(zone => zone.Id != z.ZoneId)))
            throw new ValidationException("Ranh giới phải thuộc đúng trang trại và các Zone đã được giao.");
        var scoped = input.ScopeDiscrepancies ?? previous?.ScopeDiscrepancies;
        if (scoped is not null)
        {
            if (scoped.Length > survey.Zones.Length + 1 ||
                scoped.Any(item => item is null || item.ZoneId is int id && survey.Zones.All(zone => zone.Id != id)) ||
                scoped.Select(item => item.ZoneId).Distinct().Count() != scoped.Length)
                throw new ValidationException("Ghi chú sai lệch phải thuộc đúng trang trại hoặc Zone được giao.");
            scoped = scoped.Select(item => item with { Discrepancy = NormalizeDiscrepancy(item.Discrepancy, item.ChangesAgreedScope) }).ToArray();
        }
        var changesAgreedScope = scoped?.Any(item => item.ChangesAgreedScope) ?? input.ChangesAgreedScope;
        var discrepancy = scoped is null
            ? NormalizeDiscrepancy(input.Discrepancy, changesAgreedScope)
            : scoped.FirstOrDefault(item => item.ChangesAgreedScope)?.Discrepancy ??
              scoped.FirstOrDefault(item => !string.IsNullOrWhiteSpace(item.Discrepancy))?.Discrepancy;
        if (survey.FarmReadOnly && input.Farm is not null)
            throw new ValidationException("Không thể sửa ranh giới trang trại trong nhiệm vụ Zone mới.");
        var farm = survey.FarmReadOnly
            ? new InstallationBoundary(survey.Boundary, "OFFICIAL", false, null, survey.AreaM2, survey.Latitude, survey.Longitude, null, null)
            : PrepareShape(input.Farm, survey.Boundary, previous?.Farm, technician, now);
        var zones = input.Zones.Select(z => new InstallationZoneBoundary(z.ZoneId,
            PrepareShape(z.Shape, survey.Zones.Single(x => x.Id == z.ZoneId).Boundary,
                previous?.Zones.SingleOrDefault(x => x.ZoneId == z.ZoneId)?.Shape, technician, now)!)).ToArray();
        if (zones.Any(z => z.Shape.Boundary is not null) && farm?.Boundary is null)
            throw new ValidationException("Cần ranh giới trang trại hợp lệ trước khi thiết lập ranh giới Zone.");
        ValidateTopology(farm?.Boundary, zones);
        return new(survey.FarmId, farm, zones, discrepancy, changesAgreedScope, scoped);
    }

    private static string? NormalizeDiscrepancy(string? value, bool changesAgreedScope)
    {
        var discrepancy = value?.Trim();
        if (discrepancy?.Length > 4000 || changesAgreedScope && string.IsNullOrWhiteSpace(discrepancy))
            throw new ValidationException("Cần mô tả sai lệch phạm vi thuê, tối đa 4.000 ký tự.");
        return discrepancy;
    }

    public static void ValidateTopology(BoundaryPolygon? farm, InstallationZoneBoundary[] zones)
    {
        for (var i = 0; i < zones.Length; i++)
        {
            var boundary = zones[i].Shape.Boundary;
            BoundaryGeometry.EnsureInside(boundary, farm);
            if (zones.Take(i).Any(other => BoundaryGeometry.InteriorsOverlap(boundary, other.Shape.Boundary)))
                throw new ValidationException("Ranh giới các Zone không được chồng lấn.");
        }
    }

    private static InstallationBoundary? PrepareShape(InstallationBoundaryInput? input, BoundaryPolygon? reference,
        InstallationBoundary? previous, int technician, DateTimeOffset now)
    {
        if (input is null) return null;
        var boundary = BoundaryGeometry.Normalize(input.Boundary);
        var points = input.Points is { Length: > 0 } ? input.Points : null;
        if (input.Method is not ("SURVEY_CONFIRMED" or "SURVEY_EDITED" or "GPS" or "MANUAL") ||
            input.ConfirmedOnSite && boundary is null || points?.Any(x => x is null || x.Source is "SIMULATED" or "UNVERIFIED") == true)
            throw new ValidationException("Phương thức hoặc xác nhận ranh giới thực tế không hợp lệ.");
        if (input.Method == "SURVEY_CONFIRMED" && (!input.ConfirmedOnSite || reference is null || points is not null ||
            BoundaryGeometry.Serialize(reference) != BoundaryGeometry.Serialize(boundary)))
            throw new ValidationException("Hãy xác nhận đã kiểm tra ranh giới khảo sát tại thực địa.");
        if (input.Method == "SURVEY_EDITED" && reference is null ||
            input.Method == "GPS" && input.ConfirmedOnSite && points?.Any(x => x.Source == "GPS") != true ||
            input.Method == "MANUAL" && points?.Any(x => x.Source == "GPS" || x.GpsAccuracy is not null) == true)
            throw new ValidationException("Dữ liệu điểm không khớp với phương thức thiết lập.");
        var surveyPoints = reference is null ? [] : BoundaryGeometry.Normalize(reference)!.Coordinates[0][..^1];
        var origins = new HashSet<string>();
        foreach (var point in points ?? [])
        {
            if (point.OriginPointId is not { } origin) continue;
            if (!origin.StartsWith("AE-", StringComparison.Ordinal) || !int.TryParse(origin.AsSpan(3), out var position) ||
                position < 1 || position > surveyPoints.Length || !origins.Add(origin) ||
                point.Source == "DRAWN" && (point.Longitude != surveyPoints[position - 1][0] ||
                    point.Latitude != surveyPoints[position - 1][1] || point.Accuracy != null || point.GpsAccuracy != null ||
                    point.CollectedAt != null || point.CollectorId != null))
                throw new ValidationException("Điểm kế thừa phải khớp định danh và tọa độ khảo sát.");
        }
        OnlineReportService.ValidateFieldPoints(points, boundary, boundary is null);
        (decimal Latitude, decimal Longitude)? center = boundary is null ? null : BoundaryGeometry.Center(boundary);
        var unchanged = previous is not null && previous.Method == input.Method && previous.ConfirmedOnSite &&
            BoundaryGeometry.Serialize(previous.Boundary) == BoundaryGeometry.Serialize(boundary) &&
            JsonSerializer.Serialize(previous.Points) == JsonSerializer.Serialize(points);
        return new(boundary, input.Method, input.ConfirmedOnSite, points, BoundaryGeometry.AreaSquareMeters(boundary),
            center?.Latitude, center?.Longitude, input.ConfirmedOnSite ? unchanged ? previous!.ConfirmedBy : technician : null,
            input.ConfirmedOnSite ? unchanged ? previous!.ConfirmedAt : now : null,
            BoundaryComparison.Calculate(reference, input.ConfirmedOnSite ? boundary : null, now, previous?.Comparison));
    }
}
