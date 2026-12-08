using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Installations;
using FluentValidation;

namespace FarmMonitoring.UnitTests;

public sealed class B913ProposalPlacementTests
{
    private static readonly Guid ZoneKey = Guid.NewGuid();
    private static readonly Guid GatewayKey = Guid.NewGuid();
    private static readonly BoundaryPolygon Boundary = new("Polygon", [[[105, 10], [106, 10], [106, 11], [105, 11], [105, 10]]]);

    private static OnlineReportContent Report() => new("Farm", "Address", 1, "ha", "Coffee", "Field", "Moisture", null,
        "UNVERIFIED", Boundary, 9, 104,
        [new(ZoneKey, "North", "Coffee", 1, null, null, null, null, "UNKNOWN", null, [], null, null, null, null,
            null, "UNVERIFIED", Boundary, DeviceRecommendations:
            [new(1, 1, null, Sku: "GW", DeploymentRole: "SENSOR_GATEWAY"),
             new(2, 1, null, Sku: "TEMP", DeploymentRole: "SENSOR")])],
        VerificationVersion: 1, DevicePoints:
        [new(GatewayKey, ZoneKey, 1, 10.5m, 105.5m), new(Guid.NewGuid(), ZoneKey, 2, 10.6m, 105.6m, GatewayKey)]);

    [Fact]
    public void VerifiesPointCountsBoundariesAndGatewayReferences()
    {
        var report = Report();
        ProposedDevicePlacement.Validate(report);
        Assert.Throws<ValidationException>(() => ProposedDevicePlacement.Validate(report with { DevicePoints = report.DevicePoints![..1] }));
        Assert.Throws<ValidationException>(() => ProposedDevicePlacement.Validate(report with
            { DevicePoints = [report.DevicePoints![0], report.DevicePoints[1] with { Longitude = 104 }] }));
        Assert.Throws<ValidationException>(() => ProposedDevicePlacement.Validate(report with
            { DevicePoints = [report.DevicePoints![0], report.DevicePoints[1] with { SensorGatewayKey = Guid.NewGuid() }] }));
        ProposedDevicePlacement.Validate(report with
            { DevicePoints = [report.DevicePoints![0], report.DevicePoints[1] with { SensorGatewayKey = null }] });
    }

    [Fact]
    public void CapacitiesAreCheckedPerZoneAndPerAssignedGateway()
    {
        var report = Report();
        var zone = report.Zones[0];
        var gateway = zone.DeviceRecommendations![0] with { SensorBoardCode = InstallationHardwareCatalog.NodeMcu };
        var soil = zone.DeviceRecommendations![1] with { DriverCode = InstallationHardwareCatalog.SoilMoisture };
        var dht = new OnlineReportDeviceRecommendation(3, 5, null, DeploymentRole: "SENSOR", DriverCode: InstallationHardwareCatalog.Dht11);
        OnlineReportContent Plan(params OnlineReportDeviceRecommendation[] lines) =>
            report with { Zones = [zone with { DeviceRecommendations = lines }] };
        SensorConnectionPlanning.Validate(Plan(gateway, soil, dht));
        Assert.Throws<ValidationException>(() => SensorConnectionPlanning.Validate(Plan(soil)));
        Assert.Throws<ValidationException>(() => SensorConnectionPlanning.Validate(Plan(gateway, soil with { Quantity = 2 })));
        Assert.Throws<ValidationException>(() => SensorConnectionPlanning.Validate(Plan(gateway, dht with { Quantity = 6 })));
        var evenlyDistributable = Plan(gateway with { Quantity = 3 }, soil with { Quantity = 3 });
        SensorConnectionPlanning.Validate(evenlyDistributable);
        Assert.Throws<ValidationException>(() => SensorConnectionPlanning.Validate(evenlyDistributable with
        {
            DevicePoints = [.. report.DevicePoints!, report.DevicePoints![1] with { Key = Guid.NewGuid() }]
        }));
        Assert.Throws<ValidationException>(() => SensorConnectionPlanning.Validate(evenlyDistributable with
        {
            Zones = [zone with { DeviceRecommendations = [soil] },
                zone with { Key = Guid.NewGuid(), DeviceRecommendations = [gateway] }]
        }));
        SensorConnectionPlanning.Validate(report);
    }

    [Fact]
    public void FarmGatewayUsesUavLandingReferenceAndNeedsNoCoordinates()
    {
        var zone = new ApprovedRentalZone(ZoneKey, 1, "North", 6, 0, 0, null, []);
        var farm = RentalDepositCalculator.PriceFarmAssets([zone],
        [
            new(21, 1, null, MonthlyRentVnd: 150_000, InventoryDeviceTypeId: 21, DeploymentRole: "UAV"),
            new(22, 1, null, MonthlyRentVnd: 50_000, InventoryDeviceTypeId: 22, DeploymentRole: "UAV_GATEWAY")
        ]);
        var landing = new ProposedUavLandingPoint(Guid.NewGuid(), 21, 10.5m, 105.5m);
        var mount = new ProposedUavGatewayMount(22, landing.Key);
        ProposedDevicePlacement.ValidateFarmAssets(farm, [landing], [mount]);
        Assert.Throws<ValidationException>(() => ProposedDevicePlacement.ValidateFarmAssets(farm, [landing], []));
        Assert.Throws<ValidationException>(() => ProposedDevicePlacement.ValidateFarmAssets(farm,
            [landing], [mount with { UavLandingPointKey = Guid.NewGuid() }]));
        Assert.Throws<ValidationException>(() => ProposedDevicePlacement.ValidateFarmAssets(farm,
            [landing with { Longitude = 181 }], [mount]));
    }

    [Fact]
    public void ChecklistRetainsOriginalLocationAndAcceptsUnchangedValue()
    {
        var report = Report();
        var checks = SurveyVerification.Build(report);
        var position = Assert.Single(checks, item => item.Id == $"device:{GatewayKey:D}:position");
        Assert.True(position.Required);
        Assert.Equal("10.5, 105.5", position.SurveyValue);
        Assert.Single(checks, item => item.Kind == "device-connection");
        var result = Assert.Single(SurveyVerification.Merge(checks, [], [new(position.Id, "VERIFIED")], 1, DateTimeOffset.UtcNow));
        Assert.Equal(position.SurveyValue, result.Actual);
        var changed = Assert.Single(SurveyVerification.Merge(checks, [],
            [new(position.Id, "DIFFERENT", "10.4, 105.5", Impact: "INSTALLATION")], 1, DateTimeOffset.UtcNow));
        Assert.Equal("10.4, 105.5", changed.Actual);
        Assert.Equal("INSTALLATION", changed.Impact);
        Assert.Null(changed.Note);
        Assert.Throws<ValidationException>(() => SurveyVerification.Merge(checks, [],
            [new(position.Id, "DIFFERENT", "", Impact: "INSTALLATION")], 1, DateTimeOffset.UtcNow));
    }
}
