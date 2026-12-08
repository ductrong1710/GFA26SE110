using FarmMonitoring.Application.Features.Farms;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Consultations;

public sealed record ProposedUavLandingPoint(Guid Key, int PublicContentId, decimal Latitude, decimal Longitude);
public sealed record ProposedUavGatewayMount(int PublicContentId, Guid UavLandingPointKey);

public static class ProposedDevicePlacement
{
    public static void ValidateFarmAssets(ApprovedRentalFarm farm,
        IReadOnlyList<ProposedUavLandingPoint> landingPoints, IReadOnlyList<ProposedUavGatewayMount> gatewayMounts)
    {
        if (farm.Devices.Any(line => line.Snapshot.PublicContentId is not > 0 ||
                line.Snapshot.DeploymentRole is not ("UAV" or "UAV_GATEWAY")) ||
            farm.Devices.Select(line => line.Snapshot.PublicContentId).Distinct().Count() != farm.Devices.Count)
            throw new ValidationException("Danh sách thiết bị cấp Farm phải có SKU UAV hoặc UAV Gateway hợp lệ và duy nhất.");

        var uavCounts = farm.Devices.Where(line => line.Snapshot.DeploymentRole == "UAV")
            .ToDictionary(line => line.Snapshot.PublicContentId!.Value, line => line.Snapshot.Quantity);
        var gatewayCounts = farm.Devices.Where(line => line.Snapshot.DeploymentRole == "UAV_GATEWAY")
            .ToDictionary(line => line.Snapshot.PublicContentId!.Value, line => line.Snapshot.Quantity);
        if (landingPoints.Any(point => point.Key == Guid.Empty) ||
            landingPoints.Select(point => point.Key).Distinct().Count() != landingPoints.Count ||
            landingPoints.Any(point => point.Latitude is < -90 or > 90 || point.Longitude is < -180 or > 180))
            throw new ValidationException("Điểm cất/hạ cánh UAV phải có mã duy nhất và tọa độ hợp lệ.");

        var pointKeys = landingPoints.Select(point => point.Key).ToHashSet();
        if (gatewayMounts.Any(mount => !pointKeys.Contains(mount.UavLandingPointKey)))
            throw new ValidationException("UAV Gateway phải gắn với một UAV trong đề xuất của Farm.");

        ValidateCounts(uavCounts, landingPoints.Select(point => point.PublicContentId));
        ValidateCounts(gatewayCounts, gatewayMounts.Select(mount => mount.PublicContentId));
    }

    private static void ValidateCounts(Dictionary<int, int> expected, IEnumerable<int> placements)
    {
        var counts = placements.GroupBy(id => id).ToDictionary(group => group.Key, group => group.Count());
        if (expected.Count != counts.Count ||
            expected.Any(line => counts.GetValueOrDefault(line.Key) != line.Value))
            throw new ValidationException("Số điểm UAV hoặc số liên kết UAV Gateway phải khớp số lượng từng SKU cấp Farm.");
    }

    public static void Validate(OnlineReportContent report, bool requireCompletePlacement = true)
    {
        var points = report.DevicePoints ?? [];
        var recommendations = report.Zones.SelectMany(zone => (zone.DeviceRecommendations ?? [])
            .Select(item => (Zone: zone, Item: item))).ToArray();
        if (recommendations.Any(x => x.Item.DeploymentRole is "UAV" or "UAV_GATEWAY"))
            throw new ValidationException("SKU UAV hoặc UAV Gateway thuộc phạm vi Farm. Chưa thể gửi SKU này dưới phương án của một Zone.");
        if (report.DevicePoints is null && recommendations.All(x => x.Item.DeploymentRole is null)) return;
        ValidateDraft(points);

        var lines = recommendations.ToDictionary(x => (x.Zone.Key, x.Item.PublicContentId));
        var counts = points.GroupBy(point => (point.ZoneKey, (int?)point.PublicContentId))
            .ToDictionary(group => group.Key, group => group.Count());
        if (counts.Any(count => !lines.TryGetValue(count.Key, out var line) || count.Value > line.Item.Quantity) ||
            requireCompletePlacement && lines.Any(line => counts.GetValueOrDefault(line.Key) != line.Value.Item.Quantity))
            throw new ValidationException("Số điểm trên bản đồ phải khớp số lượng của từng SKU trong Zone.");

        var byKey = points.ToDictionary(point => point.Key);
        foreach (var point in points)
        {
            var line = lines[(point.ZoneKey, point.PublicContentId)];
            if (line.Zone.Boundary is not { } boundary || !BoundaryGeometry.Covers(boundary, point.Latitude, point.Longitude))
                throw new ValidationException($"Điểm thiết bị phải nằm trong ranh giới Zone {line.Zone.Name}.");
            if (point.SensorGatewayKey is not Guid gatewayKey) continue;
            if (line.Item.DeploymentRole != "SENSOR" || !byKey.TryGetValue(gatewayKey, out var gateway) ||
                gateway.ZoneKey != point.ZoneKey ||
                lines[(gateway.ZoneKey, gateway.PublicContentId)].Item.DeploymentRole != "SENSOR_GATEWAY")
                throw new ValidationException("Chỉ được gán cảm biến vào một Sensor Gateway dự kiến trong cùng Zone.");
        }
    }
    internal static void ValidateDraft(ProposedDevicePoint[] points)
    {
        if (points.Length > 10000 || points.Any(point => point is null || point.Key == Guid.Empty) ||
            points.Select(point => point.Key).Distinct().Count() != points.Length)
            throw new ValidationException("Danh sách điểm thiết bị trùng hoặc không hợp lệ.");
    }
}
