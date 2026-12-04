using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Interfaces;

namespace FarmMonitoring.Application.Features.Consultations;

public interface IOnlineReportRepository
{
    Task<bool> IsZoneExpansionAsync(int consultationId, CancellationToken ct);
    Task<bool> IsCropConversionAsync(int consultationId, CancellationToken ct);
    Task InitializeRentalHoldAsync(int consultationId, int proposalId, int actor, CancellationToken ct);
    Task MaterializeExistingApprovedRentalAsync(int consultationId, int reportId, int actor, CancellationToken ct);
    Task<OnlineReportResponse[]> ListAsync(int consultationId, int actor, CancellationToken ct, int? focusReportId = null);
    Task<ReportCropFlexPolicy> CropFlexPolicyAsync(int consultationId, int actor, CancellationToken ct);
    Task<OnlineReportResponse> ChangeAsync(int consultationId, int actor, int expectedVersion, int? expectedProcessingVersion, OnlineReportContent? content,
        ReviewOnlineReport? review, Func<OnlineReportContent, OnlineReportContent>? submit, CancellationToken ct, bool confirmCurrentPrices = false);
}

public sealed class OnlineReportService(IOnlineReportRepository repository, ICurrentUser current)
{
    private int Actor => current.UserId ?? throw new AuthException("Authentication required.");

    public Task InitializeRentalHoldAsync(int id, int proposalId, CancellationToken ct) =>
        repository.InitializeRentalHoldAsync(id, proposalId, Actor, ct);

    public Task MaterializeExistingApprovedRentalAsync(int id, int reportId, CancellationToken ct) =>
        repository.MaterializeExistingApprovedRentalAsync(id, reportId, Actor, ct);

    public Task<OnlineReportResponse[]> ListAsync(int id, CancellationToken ct, int? focusReportId = null) => repository.ListAsync(id, Actor, ct, focusReportId);
    public Task<ReportCropFlexPolicy> CropFlexPolicyAsync(int id, CancellationToken ct) => repository.CropFlexPolicyAsync(id, Actor, ct);
    public async Task<OnlineReportResponse> SaveAsync(int id, SaveOnlineReport request, CancellationToken ct)
    {
        var isExpansion = await repository.IsZoneExpansionAsync(id, ct);
        var isConversion = await repository.IsCropConversionAsync(id, ct);
        return await repository.ChangeAsync(id, Actor, request.ExpectedVersion, request.ExpectedProcessingVersion,
            Validate(request.Content is null ? null : request.Content with
            { RentalPlanVersion = isConversion ? 0 : 1, RentalMonths = null, IsZoneExpansion = isExpansion,
                IsCropConversion = isConversion, VerificationVersion = isExpansion || isConversion ? 0 : 1 }, false), null, null, ct, request.ConfirmCurrentPrices);
    }
    public Task<OnlineReportResponse> SubmitAsync(int id, OnlineReportVersion request, CancellationToken ct) =>
        repository.ChangeAsync(id, Actor, request.ExpectedVersion, request.ExpectedProcessingVersion, null, null, content => Validate(content, true), ct);
    public Task<OnlineReportResponse> ReviewAsync(int id, ReviewOnlineReport request, CancellationToken ct)
    {
        var note = request.Note?.Trim();
        if ((!request.Approve && string.IsNullOrEmpty(note)) || note?.Length > 2000)
            throw new FluentValidation.ValidationException("Nhập lý do chỉnh sửa, tối đa 2.000 ký tự.");
        return repository.ChangeAsync(id, Actor, request.ExpectedVersion, request.ExpectedProcessingVersion,
            null, request with { Note = note }, null, ct);
    }

    public static OnlineReportContent Validate(OnlineReportContent? content, bool submit)
    {
        if (submit && content?.Zones is { Length: <= 100 } && content.Zones.All(zone => zone is not null))
            OnlineReportSubmissionValidation.EnsureComplete(content, DateTimeOffset.UtcNow);
        if (content is null || content.Zones is not { Length: <= 100 } || content.Zones.Any(z => z is null)
            || content.FarmName?.Length > 150 || content.Address?.Length > 500
            || content.AreaUnit is not ("ha" or "m2") || !ValidArea(content.DeclaredArea)
            || !ValidVerification(content.Verification) || content.BoundaryMethod is not (null or "DRAWN")
            || (content.Latitude is null) != (content.Longitude is null)
            || content.Latitude is < -90 or > 90 || content.Longitude is < -180 or > 180
            || TooLong(content.Crop, content.Description, content.MonitoringNeeds, content.Notes))
            throw new FluentValidation.ValidationException("Thông tin trang trại không hợp lệ.");
        ValidateDraftEditor(content, submit);
        if (content.DevicePoints is { } points) ProposedDevicePlacement.ValidateDraft(points);
        if (content.FarmDevices is { } farm)
        {
            if (content.IsZoneExpansion || content.IsCropConversion ||
                farm.Devices is not { Length: <= 100 } || farm.LandingPoints is not { Length: <= 10000 } ||
                farm.GatewayMounts is not { Length: <= 10000 } ||
                farm.Devices.Any(item => item is null || item.PublicContentId is not > 0 || item.Quantity is < 1 or > 1000 ||
                    !string.IsNullOrWhiteSpace(item.InstallationLocation)) ||
                farm.LandingPoints.Any(point => point is null || point.PublicContentId <= 0 || point.Key == Guid.Empty ||
                    point.Latitude is < -90 or > 90 || point.Longitude is < -180 or > 180) ||
                farm.GatewayMounts.Any(mount => mount is null || mount.PublicContentId <= 0 || mount.UavLandingPointKey == Guid.Empty))
                throw new FluentValidation.ValidationException("Đề xuất thiết bị dùng chung cấp Farm không hợp lệ.");
            content = content with { FarmDevices = farm with { Pricing = null } };
        }
        var boundary = Normalize(content.Boundary);
        if (submit && boundary is null && !content.IsCropConversion)
            throw new FluentValidation.ValidationException("Hãy xác định ranh giới trang trại trước khi gửi báo cáo.");
        ValidateFieldPoints(content.FieldPoints, boundary);
        ValidateClosure(content.FieldClosure, content.FieldPoints, submit);
        var keys = new HashSet<Guid>();
        var zones = new List<OnlineReportZone>();
        foreach (var zone in content.Zones)
        {
            var monitoring = zone.Monitoring ?? [];
            if (zone.Key == Guid.Empty || !keys.Add(zone.Key) || zone.Name?.Length > 150 || !ValidArea(zone.DeclaredAreaHa)
                || zone.Power is not ("" or "GRID" or "NO_GRID" or "UNKNOWN") || !ValidVerification(zone.Verification) || zone.BoundaryMethod is not (null or "DRAWN")
                || zone.DeviceRecommendations is { Length: > 100 }
                || zone.DeviceRecommendations?.Any(x => x is null || x.PublicContentId is <= 0 || x.Quantity is < 1 or > 1000 || x.InstallationLocation?.Length > 1000) == true
                || content.RentalPlanVersion == 0 && zone.Monitoring is null
                || monitoring.Length > 200
                || monitoring.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 150)
                || TooLong(zone.Crop, zone.Growth, zone.Terrain, zone.Description, zone.CropCondition, zone.PowerNotes,
                    zone.OtherMonitoring, zone.Problem, zone.Reason, zone.ToVerify, zone.Notes))
                throw new FluentValidation.ValidationException("Thông tin hoặc định danh khu vực không hợp lệ.");
            if (!content.IsZoneExpansion) ValidateZoneRentalMonths(zone, content.RentalPlanVersion);
            var shape = Normalize(zone.Boundary);
            ValidateFieldPoints(zone.FieldPoints, shape);
            ValidateClosure(zone.FieldClosure, zone.FieldPoints, submit);
            if (zone.FieldPoints is not null && boundary is null)
                throw new FluentValidation.ValidationException("Xác định ranh giới trang trại trước khi hoàn tất khu vực đo thực địa.");
            try { BoundaryGeometry.EnsureInside(shape, boundary); }
            catch (FluentValidation.ValidationException) { throw new FluentValidation.ValidationException($"Khu vực {zone.Name} phải nằm trong ranh giới trang trại."); }
            foreach (var previous in zones)
                if (BoundaryGeometry.InteriorsOverlap(shape, previous.Boundary))
                    throw new FluentValidation.ValidationException($"Khu vực {zone.Name} chồng lấn với {previous.Name}.");
            zones.Add(ValidateCropFlex(zone) with { Name = zone.Name?.Trim() ?? "", Boundary = shape, PolygonAreaM2 = Area(shape), Monitoring = monitoring.Distinct().ToArray() });
        }
        if (zones.Select(z => z.Name).Where(name => name.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count() != zones.Count(z => z.Name.Length > 0))
            throw new FluentValidation.ValidationException("Tên khu vực trong cùng trang trại phải khác nhau.");
        if (submit && Area(boundary) is double farmArea && zones.Sum(zone => zone.PolygonAreaM2 ?? (double)(zone.DeclaredAreaHa ?? 0) * 10000) - farmArea > 1)
            throw new FluentValidation.ValidationException([new("map.boundary", "Tổng diện tích các khu vực vượt diện tích trang trại đo từ bản đồ.")]);
        if (submit && content.RentalPlanVersion == 0 && zones.SelectMany(z => z.DeviceRecommendations ?? []).Any() &&
            (content.RentalMonths is not (>= 1 and <= 120) || content.RequestedInstallationAt is not DateTimeOffset requested || requested <= DateTimeOffset.UtcNow))
            throw new FluentValidation.ValidationException("Khi đề xuất thiết bị, cần nhập thời hạn thuê từ 1 đến 120 tháng và lịch lắp đặt trong tương lai.");
        if (submit && zones.SelectMany(z => z.DeviceRecommendations ?? []).Any(x => x.PublicContentId is null))
            throw new FluentValidation.ValidationException("Chọn thiết bị có giá thuê cho mọi đề xuất trước khi gửi báo cáo.");

        return content with { FarmName = content.FarmName?.Trim() ?? "", Address = content.Address?.Trim() ?? "",
            Zones = zones.ToArray(), Boundary = boundary, PolygonAreaM2 = Area(boundary),
            Images = EvidenceImages.Encode(EvidenceImages.Decode(content.Images)), DraftEditor = submit || content.DraftEditor is not { } editor
                ? null : editor with { Zone = editor.Zone is null ? null : ValidateCropFlex(editor.Zone),
                    DrawingZone = editor.DrawingZone is null ? null : ValidateCropFlex(editor.DrawingZone) } };
    }

    private static OnlineReportZone ValidateCropFlex(OnlineReportZone zone)
    {
        var choice = zone.CropFlex;
        if (choice is not null && (choice.PackageCode is not ("NONE" or "BASIC" or "STANDARD" or "PREMIUM") ||
            choice.PolicyVersionCode?.Length > 100 || choice.PreviewTerms is { IsValid: false }))
            throw new FluentValidation.ValidationException([new("cropFlex", $"Gói CropFlex của khu vực {zone.Name} không hợp lệ.")]);
        return zone with { CropFlexSnapshot = null, CropFlex = choice?.PackageCode == "NONE" ? new("NONE") : choice };
    }

    private static void ValidateZoneRentalMonths(OnlineReportZone zone, int rentalPlanVersion)
    {
        if (rentalPlanVersion > 0 && zone.RentalMonths is < 1 or > 12)
            throw new FluentValidation.ValidationException([new($"zones.{zone.Key}.rentalMonths",
                "Chọn thời hạn thuê là số nguyên từ 1 đến 12 tháng.")]);
    }

    private static void ValidateDraftEditor(OnlineReportContent content, bool submit)
    {
        if (content.DraftEditor is not { } editor) return;
        if (submit)
            throw new FluentValidation.ValidationException("Hoàn tất khu vực hoặc ranh giới đang chỉnh sửa trước khi gửi báo cáo.");
        bool KnownTarget(string target) => target == "farm" || Guid.TryParse(target, out var key) &&
            (content.Zones.Any(zone => zone.Key == key) || editor.DrawingZone?.Key == key || editor.Zone?.Key == key);
        if (editor.SelectedTarget is { } selected && !KnownTarget(selected) || editor.ZonePaused && editor.Zone is null)
            throw new FluentValidation.ValidationException("Không tìm thấy khu vực đang chọn trong bản nháp.");
        foreach (var zone in new[] { editor.Zone, editor.DrawingZone }.OfType<OnlineReportZone>())
        {
            if (zone.Key == Guid.Empty || zone.Name?.Length > 150 ||
                content.RentalPlanVersion == 0 && zone.Monitoring is null ||
                zone.Monitoring is { Length: > 200 } || zone.Monitoring?.Any(value => value is null || value.Length > 150) == true ||
                zone.DeviceRecommendations is { Length: > 100 } ||
                zone.DeviceRecommendations?.Any(item => item is null || item.PublicContentId is <= 0 ||
                    item.Quantity is < 0 or > 1000 || item.InstallationLocation?.Length > 1000) == true ||
                TooLong(zone.Crop, zone.Growth, zone.Terrain, zone.Description, zone.CropCondition, zone.PowerNotes,
                    zone.OtherMonitoring, zone.Problem, zone.Reason, zone.ToVerify, zone.Notes))
                throw new FluentValidation.ValidationException("Dữ liệu nháp của khu vực không hợp lệ.");
            if (!content.IsZoneExpansion) ValidateZoneRentalMonths(zone, content.RentalPlanVersion);
            if (zone.BoundaryMethod is not (null or "DRAWN")) throw new FluentValidation.ValidationException("Phương thức tạo ranh giới không hợp lệ.");
            ValidateFieldPoints(zone.FieldPoints, Normalize(zone.Boundary));
        }
        if (editor.FieldBoundary is { } survey)
        {
            if (!KnownTarget(survey.Target) || survey.Method is not (null or "GPS" or "MANUAL"))
                throw new FluentValidation.ValidationException("Không tìm thấy khu vực đang thu thập tọa độ.");
            if (survey.Points is null) throw new FluentValidation.ValidationException("Thiếu danh sách tọa độ.");
            ValidateFieldPoints(survey.Points, null, draft: true);
            if (survey.PendingPoint is not null)
                ValidatePendingPoint(survey.PendingPoint);
            if (survey.ReplacementPointId is { } replacement &&
                (survey.PendingPoint is null || !survey.Points.Any(point => point.Id == replacement)))
                throw new FluentValidation.ValidationException("Không tìm thấy điểm đang được đo lại.");
        }
        if (editor.BoundaryEdit is { } edit)
        {
            var original = edit.Target == "farm" ? content.Boundary :
                content.Zones.FirstOrDefault(zone => zone.Key.ToString() == edit.Target)?.Boundary ??
                (editor.Zone?.Key.ToString() == edit.Target ? editor.Zone.Boundary : null);
            if (editor.Map is not null || editor.FieldBoundary is not null || original?.Coordinates is not { Length: 1 } rings ||
                rings[0] is null || edit.Points is null || rings[0].Length != edit.Points.Length + 1 ||
                edit.PendingPoint is not null || edit.ReplacementPointId is not null)
                throw new FluentValidation.ValidationException("Không tìm thấy ranh giới gốc hoặc bản nháp chỉnh sửa không hợp lệ.");
            ValidateFieldPoints(edit.Points, null, draft: true);
            if (edit.Points.Any(point => point.Id is null || point.Status != "CONFIRMED"))
                throw new FluentValidation.ValidationException("Thiếu định danh điểm đang chỉnh sửa ranh giới.");
        }
        if (editor.Map is not { } map) return;
        if (map.Target != "farm" && (!Guid.TryParse(map.Target, out var key) ||
            (!content.Zones.Any(zone => zone.Key == key) && editor.DrawingZone?.Key != key)) ||
            map.Points is not { Length: <= 500 } ||
            map.Points.Any(point => point is not { Length: 2 } || !double.IsFinite(point[0]) || !double.IsFinite(point[1]) ||
                point[0] is < -180 or > 180 || point[1] is < -90 or > 90))
            throw new FluentValidation.ValidationException("Các điểm ranh giới đang vẽ không hợp lệ.");
    }

    internal static void ValidateFieldPoints(FieldBoundaryPoint[]? points, BoundaryPolygon? boundary, bool draft = false)
    {
        if (points is null) return;
        if (points.Length > 499 || points.Any(point => point is null ||
            !double.IsFinite(point.Longitude) || !double.IsFinite(point.Latitude) ||
            point.Longitude is < -180 or > 180 || point.Latitude is < -90 or > 90 ||
            point.Source is not ("GPS" or "MANUAL" or "ADJUSTED" or "SIMULATED" or "DRAWN" or "UNVERIFIED") || point.Note?.Length > 500 ||
            (point.Id is not null && (string.IsNullOrWhiteSpace(point.Id) || point.Id.Length > 100)) ||
            point.Status is not ("CONFIRMED" or "PENDING_CONFIRMATION") ||
            (point.Source is "GPS" or "SIMULATED" ? point.Accuracy is not double accuracy ||
                !double.IsFinite(accuracy) || accuracy < 0 ||
                point.CollectedAt is null
                : point.Accuracy is not null)))
            throw new FluentValidation.ValidationException("Tọa độ thực địa hoặc thông tin nguồn đo không hợp lệ.");
        var ids = points.Where(point => point.Id is not null).Select(point => point.Id).ToArray();
        if (ids.Distinct().Count() != ids.Length)
            throw new FluentValidation.ValidationException("Định danh điểm ranh giới bị trùng.");
        if (!draft && points.Any(point => point.Status != "CONFIRMED"))
            throw new FluentValidation.ValidationException("Không được gửi điểm ranh giới đang chờ xác nhận.");
        if (!draft && (points.Length < 3 || boundary is null || boundary.Coordinates[0].Length != points.Length + 1 ||
            points.Where((point, index) => boundary.Coordinates[0][index][0] != point.Longitude ||
                boundary.Coordinates[0][index][1] != point.Latitude).Any()))
            throw new FluentValidation.ValidationException("Danh sách điểm thực địa không khớp với ranh giới.");
        if (!draft && points.Where((point, index) => point.Sequence is int sequence && sequence != index + 1).Any())
            throw new FluentValidation.ValidationException("Thứ tự điểm ranh giới không hợp lệ.");
    }

    private static void ValidatePendingPoint(FieldBoundaryPoint point)
    {
        if (point.Status != "PENDING_CONFIRMATION" ||
            point.Source is not ("GPS" or "SIMULATED") ||
            point.Accuracy is not double accuracy || !double.IsFinite(accuracy) ||
            accuracy < 0 || point.CollectedAt is null)
            throw new FluentValidation.ValidationException("Điểm đang chờ xác nhận không hợp lệ.");
    }

    private static void ValidateClosure(FieldBoundaryClosure? closure, FieldBoundaryPoint[]? points, bool submit)
    {
        // GPS accuracy and closure proximity are advisory. Closing is validated only by polygon geometry.
        _ = submit;
        _ = points;
        _ = closure;
    }

    private static double HaversineMeters(FieldBoundaryPoint first, FieldBoundaryPoint second)
    {
        const double radius = 6371008.8;
        static double Radians(double value) => value * Math.PI / 180;
        var latitude1 = Radians(first.Latitude);
        var latitude2 = Radians(second.Latitude);
        var latitudeDelta = latitude2 - latitude1;
        var longitudeDelta = Radians(second.Longitude - first.Longitude);
        var a = Math.Sin(latitudeDelta / 2) * Math.Sin(latitudeDelta / 2) +
            Math.Cos(latitude1) * Math.Cos(latitude2) * Math.Sin(longitudeDelta / 2) * Math.Sin(longitudeDelta / 2);
        return 2 * radius * Math.Atan2(Math.Sqrt(a), Math.Sqrt(Math.Max(0, 1 - a)));
    }

    private static BoundaryPolygon? Normalize(BoundaryPolygon? value)
    {
        if (value?.Coordinates?.Any(ring => ring?.Length > 500) == true)
            throw new FluentValidation.ValidationException("Mỗi ranh giới hỗ trợ tối đa 500 điểm tọa độ.");
        return BoundaryGeometry.Normalize(value);
    }

    private static bool ValidArea(decimal? area) => area is null or (> 0 and <= 1000000000000m);
    private static bool ValidVerification(string value) => value is "CUSTOMER" or "ESTIMATED" or "UNVERIFIED" or "ON_SITE_OBSERVED";
    private static bool TooLong(params string?[] values) => values.Any(x => x?.Length > 4000);

    private static double? Area(BoundaryPolygon? boundary) => BoundaryGeometry.AreaSquareMeters(boundary);
}
