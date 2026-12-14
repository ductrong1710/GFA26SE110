using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Farms;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Installations;

public sealed record SurveyCheck(string Id, string Scope, string Kind, string Title, string? SurveyValue,
    bool Required, bool VerifiedBySurvey = false, int? ZoneId = null, bool ConfirmOnSite = false);
public sealed record VerificationInput(string Id, string Outcome, string? Actual = null, string? Note = null,
    string? Impact = null, EvidenceImageData[]? Images = null);
public sealed record VerificationResult(string Id, string Outcome, string? Actual, string? Note, string? Impact,
    EvidenceImageData[]? Images, int VerifiedBy, DateTimeOffset VerifiedAt);
public sealed record SurveyVerificationView(SurveyCheck[] Checks, VerificationResult[] Results, int? ReportId = null);

public static class SurveyVerification
{
    public static string ZoneKey(Guid key, string kind) => $"zone:{key:D}:{kind}";

    public static SurveyCheck[] Build(OnlineReportContent report, IReadOnlyDictionary<Guid, int>? zoneIds = null,
        bool includeSurveyZoneNames = false)
    {
        List<SurveyCheck> list = [];
        void Add(string id, string scope, string kind, string title, string? value, bool required, bool verified = false, int? zoneId = null)
            => list.Add(new(id, scope, kind, title, value, (required && !verified) || (report.VerificationVersion > 0 && verified), verified, zoneId, report.VerificationVersion > 0));

        var onSite = report.SurveyChannel == "ON_SITE";
        void Farm(string kind, string title, string? value, bool required = true, bool legacyVerified = false) =>
            Add($"farm:{kind}", "Trang trại", kind, title, value, required,
                onSite && !string.IsNullOrWhiteSpace(value) && (report.VerifiedFarmChecks?.Contains(kind) ?? legacyVerified));

        Farm("boundary", "Ranh giới và diện tích", BoundaryValue(report.Boundary), !report.IsZoneExpansion);
        var checkFarmConditions = report.SurveyChannel != "ON_SITE" || report.IsCropConversion || !string.IsNullOrWhiteSpace(report.Description);
        if (checkFarmConditions && !report.IsZoneExpansion && report.Verification is ("ESTIMATED" or "UNVERIFIED"))
            Farm("conditions", "Tình trạng trang trại", report.Description);
        if (report.VerificationVersion > 0)
        {
            Farm("address", "Địa chỉ", report.Address);
            Farm("crop", "Cây trồng chính", report.Crop);
            Farm("monitoring", "Nhu cầu giám sát", report.MonitoringNeeds);
            if (checkFarmConditions && report.Verification is not ("ESTIMATED" or "UNVERIFIED"))
                Farm("conditions", "Tình trạng trang trại", report.Description, legacyVerified: report.Verification == "ON_SITE_OBSERVED");
        }
        foreach (var zone in report.Zones)
        {
            if (zoneIds is not null && !zoneIds.ContainsKey(zone.Key)) continue;
            int? id = zoneIds?[zone.Key];
            var verified = report.SurveyChannel == "ON_SITE" ? zone.VerifiedChecks ?? [] : [];
            var observed = onSite && zone.Verification == "ON_SITE_OBSERVED";
            bool ZoneVerified(string kind, string? value) => !string.IsNullOrWhiteSpace(value) &&
                (verified.Contains(kind) || (observed && kind is ("name" or "crop-type" or "growth" or "description" or "crop")));
            void Zone(string kind, string title, string? value, bool required = true)
                => Add(ZoneKey(zone.Key, kind), zone.Name, kind, title, value, required, ZoneVerified(kind, value), id);
            Zone("boundary", "Ranh giới và diện tích", BoundaryValue(zone.Boundary));
            if (onSite && includeSurveyZoneNames)
                Zone("name", "Tên khu vực", zone.Name);
            if (report.VerificationVersion > 0)
            {
                Zone("crop-type", "Cây trồng", zone.Crop);
                Zone("growth", "Giai đoạn sinh trưởng", zone.Growth);
                Zone("description", "Điều kiện khu vực", zone.Description);
            }
            if (!string.IsNullOrWhiteSpace(zone.CropCondition) || report.RentalPlanVersion > 0)
                Zone("crop", "Tình trạng canh tác", zone.CropCondition);
            if (zone.DeviceRecommendations?.Length > 0 || zone.Power is "GRID" or "NO_GRID")
                Zone("power", "Nguồn điện", zone.Power switch
                {
                    "GRID" => "Có điện lưới", "NO_GRID" => "Không có điện lưới", _ => null
                });
            if (zone.DeviceRecommendations?.Length > 0 && (!onSite || !includeSurveyZoneNames || !string.IsNullOrWhiteSpace(zone.Terrain)))
                Zone("terrain", "Địa hình lắp đặt", zone.Terrain);
            if (!string.IsNullOrWhiteSpace(zone.ToVerify))
                Zone("additional", zone.ToVerify, null);
        }
        if (report.VerificationVersion > 0)
        {
            foreach (var point in report.DevicePoints ?? [])
            {
                var zone = report.Zones.SingleOrDefault(item => item.Key == point.ZoneKey);
                if (zone is null || zoneIds is not null && !zoneIds.ContainsKey(zone.Key)) continue;
                var item = zone.DeviceRecommendations?.FirstOrDefault(device => device.PublicContentId == point.PublicContentId);
                if (item is null) continue;
                var position = FormattableString.Invariant($"{point.Latitude}, {point.Longitude}");
                Add($"device:{point.Key:D}:position", zone.Name, "device-position",
                    $"Vị trí dự kiến · {item.Sku ?? item.ProductName}", position, true, zoneId: zoneIds?[zone.Key]);
                if (item.DeploymentRole == "SENSOR")
                    Add($"device:{point.Key:D}:connection", zone.Name, "device-connection",
                        $"Kết nối dự kiến · {item.Sku ?? item.ProductName}",
                        point.SensorGatewayKey is Guid gateway ? $"Điểm Sensor Gateway {gateway:D}" : "Chưa phân bổ",
                        true, zoneId: zoneIds?[zone.Key]);
            }
        }
        return report.VerificationVersion > 0 ? list.OrderBy(x => x.VerifiedBySurvey).ToArray() : list.ToArray();
    }

    private static string? BoundaryValue(BoundaryPolygon? polygon) => BoundaryGeometry.AreaSquareMeters(polygon) is double area
        ? area.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("vi-VN")) + " m²" : null;

    public static VerificationResult[] Merge(SurveyCheck[] checks, VerificationResult[] previous,
        VerificationInput[]? inputs, int actor, DateTimeOffset now)
    {
        if (inputs is null) return previous;
        if (inputs.Length > checks.Length || inputs.Any(x => x is null || string.IsNullOrEmpty(x.Id))
            || inputs.Select(x => x.Id).Distinct().Count() != inputs.Length)
            throw new ValidationException("Danh sách xác minh không hợp lệ hoặc trùng mục.");
        var results = previous.ToDictionary(x => x.Id);
        foreach (var input in inputs)
        {
            var check = checks.FirstOrDefault(x => x.Id == input.Id && x.Kind != "boundary")
                ?? throw new ValidationException("Mục xác minh không thuộc nhiệm vụ.");
            var actual = input.Actual?.Trim();
            if (check.ConfirmOnSite && input.Outcome == "VERIFIED" && !string.IsNullOrWhiteSpace(check.SurveyValue))
                actual = check.SurveyValue;
            var note = input.Note?.Trim();
            var impact = input.Impact?.Trim();
            if (actual?.Length > 2000 || note?.Length > 2000 || input.Outcome is not ("VERIFIED" or "DIFFERENT" or "UNAVAILABLE") ||
                check.VerifiedBySurvey && !check.ConfirmOnSite && input.Outcome != "DIFFERENT" ||
                input.Outcome == "DIFFERENT" && string.IsNullOrWhiteSpace(actual) ||
                input.Outcome == "UNAVAILABLE" && string.IsNullOrWhiteSpace(note) ||
                input.Outcome != "VERIFIED" && impact is not ("NONE" or "SCOPE" or "INSTALLATION" or "OPERATION") ||
                input.Outcome == "VERIFIED" && impact is not (null or "" or "NONE"))
                throw new ValidationException("Nhập kết quả thực tế hoặc lý do và đánh giá ảnh hưởng của mục xác minh.");
            var images = input.Images is null ? results.GetValueOrDefault(input.Id)?.Images ?? [] : EvidenceImages.Encode(EvidenceImages.Decode(input.Images));
            if (images.Length > 3) throw new ValidationException("Mỗi mục xác minh tối đa 3 ảnh minh chứng.");
            results[input.Id] = new(input.Id, input.Outcome, actual, note, impact, images, actor, now);
        }
        return results.Values.ToArray();
    }

    public static SurveyVerificationView View(SurveyCheck[] checks, VerificationResult[] saved, InstallationGeometry? actual,
        InstallationSurveyGeometry? survey)
    {
        var results = saved.Where(x => checks.Any(c => c.Id == x.Id && c.Kind != "boundary")).ToList();
        foreach (var check in checks.Where(x => x.Kind == "boundary" && x.Required))
        {
            var shape = check.ZoneId is int id ? actual?.Zones.FirstOrDefault(x => x.ZoneId == id)?.Shape : actual?.Farm;
            if (shape is not { ConfirmedOnSite: true, ConfirmedBy: int actor, ConfirmedAt: DateTimeOffset at }) continue;
            var before = check.ZoneId is int zoneId ? survey?.Zones.FirstOrDefault(x => x.Id == zoneId)?.Boundary : survey?.Boundary;
            var scoped = actual?.ScopeDiscrepancies?.FirstOrDefault(item => item.ZoneId == check.ZoneId);
            var legacyFarmNote = check.ZoneId is null && actual?.ScopeDiscrepancies is null;
            var note = legacyFarmNote ? actual?.Discrepancy : scoped?.Discrepancy;
            var changesAgreedScope = legacyFarmNote ? actual?.ChangesAgreedScope : scoped?.ChangesAgreedScope;
            var different = changesAgreedScope == true || (shape.Comparison?.Tolerance switch
            {
                "WITHIN" => false,
                "REVIEW" or "LARGE" => true,
                _ => before is not null && shape.Boundary is { } boundary && !BoundaryGeometry.SameArea(before, boundary)
            });
            results.Add(new(check.Id, different ? "DIFFERENT" : "VERIFIED", BoundaryValue(shape.Boundary), note,
                different && changesAgreedScope == true ? "SCOPE" : null, null, actor, at));
        }
        return new(checks, results.ToArray());
    }
}
