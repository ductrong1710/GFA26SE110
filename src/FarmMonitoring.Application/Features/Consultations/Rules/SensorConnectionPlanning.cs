using FarmMonitoring.Application.Features.Equipment;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Consultations;

public static class SensorConnectionPlanning
{
    public static void Validate(OnlineReportContent report)
    {
        foreach (var zone in report.Zones)
        {
            var lines = zone.DeviceRecommendations ?? [];
            if (!lines.Any(line => line.DriverCode is not null)) continue;

            if (lines.Any(line => line.DeploymentRole == "SENSOR" && line.DriverCode is null))
                throw new ValidationException([new($"zones.{zone.Key}.devices",
                    $"Zone {zone.Name}: cần cài driver cho các SKU cảm biến trước khi kiểm tra phương án.")]);
            var byProduct = lines.GroupBy(line => line.PublicContentId ?? 0).ToDictionary(group => group.Key, group => group.First());
            var points = (report.DevicePoints ?? []).Where(point => point.ZoneKey == zone.Key).ToArray();
            var gateways = points.Where(point => byProduct.TryGetValue(point.PublicContentId, out var line) &&
                line.DeploymentRole == "SENSOR_GATEWAY").ToDictionary(point => point.Key);
            foreach (var signal in new[] { InstallationHardwareCatalog.Analog, InstallationHardwareCatalog.Digital })
            {
                var demand = lines.Where(line => InstallationHardwareCatalog.Driver(line.DriverCode)?.Signal == signal).Sum(line => line.Quantity);
                var capacity = lines.Where(line => line.DeploymentRole == "SENSOR_GATEWAY").Sum(line => line.Quantity * Capacity(line, signal));
                var assigned = points.Where(point => point.SensorGatewayKey.HasValue &&
                    byProduct.TryGetValue(point.PublicContentId, out var line) && InstallationHardwareCatalog.Driver(line.DriverCode)?.Signal == signal)
                    .GroupBy(point => point.SensorGatewayKey!.Value);
                if (demand > capacity || assigned.Any(group => !gateways.TryGetValue(group.Key, out var gateway) ||
                    group.Count() > Capacity(byProduct[gateway.PublicContentId], signal)))
                    throw new ValidationException([new($"zones.{zone.Key}.devices",
                        $"Zone {zone.Name}: thiếu chân {signal} hoặc Sensor Gateway được gán vượt số chân khả dụng.")]);
            }
        }
    }

    private static int Capacity(OnlineReportDeviceRecommendation line, string signal) =>
        InstallationHardwareCatalog.Board(line.SensorBoardCode)?.Pins.Count(pin => pin.Signal == signal) ?? 0;
}
