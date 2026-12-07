using FluentValidation;
using FluentValidation.Results;

namespace FarmMonitoring.Application.Features.Consultations;

internal static class OnlineReportSubmissionValidation
{
    internal static void EnsureComplete(OnlineReportContent report, DateTimeOffset now)
    {
        var errors = new List<ValidationFailure>();
        void Check(bool valid, string field, string message)
        {
            if (!valid) errors.Add(new(field, message) { ErrorCode = "survey_validation" });
        }

        var onSite = report.SurveyChannel == "ON_SITE";
        Check(Entered(report.FarmName), "farm.farmName", "Chưa nhập tên trang trại.");
        Check(Entered(report.Address), "farm.address", "Chưa nhập địa chỉ trang trại.");
        Check(report.IsZoneExpansion || report.IsCropConversion || ValidArea(report.DeclaredArea), "farm.declaredArea", "Nhập diện tích khai báo lớn hơn 0 và không vượt quá 10¹².");
        Check(report.AreaUnit is "ha" or "m2", "farm.areaUnit", "Chọn đơn vị diện tích hợp lệ.");
        Check(report.IsZoneExpansion || Entered(report.Crop), "farm.crop", "Chưa nhập cây trồng chính.");
        Check(ValidSource(report.Verification, onSite), "farm.verification", "Chọn nguồn thông tin phù hợp.");
        Check(report.IsZoneExpansion || (onSite && !report.IsCropConversion) || Entered(report.Description),
            "farm.description", "Chưa nhập tình trạng trang trại.");
        Check(report.IsZoneExpansion || Entered(report.MonitoringNeeds), "farm.monitoringNeeds", "Chưa nhập nhu cầu giám sát.");
        Check(report.IsCropConversion || report.RequestedInstallationAt > now, "farm.requestedInstallationAt",
            report.RequestedInstallationAt is null ? "Chưa chọn thời gian lắp đặt mong muốn." : "Chọn thời gian lắp đặt hợp lệ trong tương lai.");
        Check(report.IsCropConversion || report.Boundary is not null, "map.boundary", "Chưa xác định ranh giới trang trại trên bản đồ.");
        Check(report.DraftEditor is null, "report.workspace", "Hoàn tất hoặc hủy thao tác đang chỉnh sửa trước khi gửi.");
        Check(report.IsZoneExpansion ? report.Zones.Length == 1 && report.Zones[0].Boundary is not null : report.Zones.Length > 0,
            "map.zones", report.IsZoneExpansion ? "Hãy xác định ranh giới của đúng một Zone mới." : "Hãy thêm ít nhất một khu vực canh tác.");

        foreach (var zone in report.Zones)
        {
            var prefix = $"zones.{zone.Key}.";
            Check(Entered(zone.Name), prefix + "name", "Chưa nhập tên khu vực.");
            Check(Entered(zone.Crop), prefix + "crop", "Chưa nhập loại cây trồng.");
            Check(Entered(zone.Growth), prefix + "growth", "Chưa nhập tuổi cây hoặc giai đoạn sinh trưởng.");
            Check(Entered(zone.Description), prefix + "description", "Chưa nhập mô tả khu vực.");
            Check(Entered(zone.CropCondition), prefix + "cropCondition", "Chưa nhập tình trạng cây trồng.");
            Check(Entered(zone.Notes), prefix + "notes", "Chưa nhập ghi chú kỹ thuật (ghi “Không có” nếu phù hợp).");
            Check(ValidSource(zone.Verification, onSite), prefix + "verification", "Chọn nguồn thông tin phù hợp.");
            Check(zone.Power is "GRID" or "NO_GRID" or "UNKNOWN", prefix + "power", "Chưa chọn tình trạng nguồn điện.");
            Check(zone.Power != "NO_GRID" || Entered(zone.PowerNotes), prefix + "powerNotes",
                "Ghi rõ tình trạng cấp nguồn (ghi “Không có” nếu phù hợp).");
            Check(report.IsCropConversion || zone.Boundary is not null && zone.DeclaredAreaHa is null || ValidArea(zone.DeclaredAreaHa),
                prefix + (zone.Boundary is null ? "declaredAreaHa" : "boundary"), "Nhập diện tích hợp lệ hoặc xác định ranh giới khu vực.");
            var items = zone.DeviceRecommendations ?? [];
            Check(report.IsCropConversion || items.Length > 0, prefix + "devices", "Chưa chọn thiết bị đề xuất.");
            Check(items.All(item => item is { PublicContentId: > 0, Quantity: >= 1 and <= 1000 }) &&
                items.Select(item => item?.PublicContentId).Distinct().Count() == items.Length,
                prefix + "devices", "Kiểm tra thiết bị trùng hoặc số lượng đề xuất không hợp lệ.");
            if (!report.IsZoneExpansion && items.Length > 0 && report.RentalPlanVersion > 0)
                Check(zone.RentalMonths is >= 1 and <= 12, prefix + "rentalMonths", "Chọn thời hạn thuê là số nguyên từ 1 đến 12 tháng.");
            Check(zone.CropFlex is null || zone.CropFlex.PackageCode == "NONE" ||
                (zone.CropFlex.PackageCode is "BASIC" or "STANDARD" or "PREMIUM" && items.Length > 0 &&
                    zone.CropFlex.PolicyVersionId > 0), prefix + "cropFlex", "Kiểm tra gói CropFlex và xác nhận chính sách.");
        }

        if (errors.Count > 0) throw new ValidationException(errors);
    }

    private static bool Entered(string? value) => !string.IsNullOrWhiteSpace(value) &&
        !value.All(character => char.IsWhiteSpace(character) || character is '-' or '–' or '—') &&
        value.Trim().ToLowerInvariant() is not ("chọn" or "chọn…" or "chọn..." or "n/a");
    private static bool ValidSource(string? source, bool onSite) =>
        source is "CUSTOMER" or "ESTIMATED" or "UNVERIFIED" || onSite && source == "ON_SITE_OBSERVED";
    private static bool ValidArea(decimal? value) => value is > 0 and <= 1000000000000m;
}
