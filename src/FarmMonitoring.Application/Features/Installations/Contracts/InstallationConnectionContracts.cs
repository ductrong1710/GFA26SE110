using System.Text.Json.Serialization;

namespace FarmMonitoring.Application.Features.Installations;

public sealed record FieldUavAssignment(int ExpectedRevision, int? UavSerialId, int UavGatewaySerialId,
    decimal? Latitude = null, decimal? Longitude = null, string? Notes = null, bool ConfirmFarm = false, bool ConfirmPiOnly = false);
public sealed record FieldClusterInput(int ExpectedRevision, int UavGatewaySerialId, FieldClusterSensorInput[] Sensors, DynamicSensorInput[]? SetupSensors = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FieldClusterSensorInput(int SerialId, FieldClusterChannelInput[]? Channels = null, string? SignalPin = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FieldClusterChannelInput(string MeasurementCode, string ChannelCode, string? Pin = null);

public sealed record FieldConnectionAsset(int SerialId, string Serial, string? Sku, string Name, string Kind, int? ZoneId,
    decimal? Latitude, decimal? Longitude, int? MountedOnUavSerialId, string[] Measurements,
    string? DriverCode = null, string? SensorBoardCode = null, bool CanConnectSensors = false, bool ExistingRental = false);
public sealed record FieldBootstrapAvailability(int SerialId, string BoardType, bool CanCopy, string? BlockedReason);
public sealed record InstallationBootstrapTarget(int JobId, int SerialId, int GatewayId, int SensorGatewayId,
    int SensorNodeId, string SensorNodeCode, int FarmId, int ZoneId, PreviousEnrollment? PreviousEnrollment = null)
{
    // Never send the previous farm or node to a different Pi.
    [JsonIgnore] public PreviousEnrollment? TransferSource { get; init; }
    public bool RequiresWirelessTransfer => TransferSource is not null;
}
public sealed record PreviousEnrollment(int SensorNodeId, string SensorNodeCode, int FarmId, int ZoneId)
{
    [JsonIgnore] public int GatewayId { get; init; }
}
public sealed record FieldConnectionView(FieldConnectionAsset[] Assets, FieldConfigurationVersion[] Configurations, bool CanEdit, int Revision,
    FieldBootstrapAvailability[]? Bootstrap = null);
public sealed record FieldClusterSensor(int SetupId, int SerialId, string Serial, string? Sku, string? DriverCode,
    decimal Latitude, decimal Longitude, FieldClusterChannelInput[] Channels, string? SignalPin = null);
public sealed record FieldClusterConfiguration(int FarmId, int ZoneId, int? MountedUavId, int UavGatewaySerialId, string UavGatewaySerial,
    int SensorGatewaySerialId, string SensorGatewaySerial, string? SensorGatewaySku, string NodeCode, decimal Latitude, decimal Longitude,
    bool WiringValidated, FieldClusterSensor[] Sensors, string? SensorBoardCode = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DynamicSensorInput[]? SetupSensors = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CommissioningScope = null);
public sealed record FieldConfigurationVersion(int Id, int? JobId, int Version, string Hash, FieldClusterConfiguration Configuration,
    DateTimeOffset SavedAt, DateTimeOffset? UavGatewayAcknowledgedAt, DateTimeOffset? SensorGatewayAcknowledgedAt, bool RequiresReview = false, int? ServicePlanId = null);
public sealed record FieldConfigurationAcknowledgement(int Version, string Hash);

public sealed record DeviceSetupSensor(int SerialId, string Serial, string Name, string? DriverCode,
    System.Text.Json.JsonElement? Definition, string? BlockedReason);
public sealed record DeviceSetupCheck(string Code, string Label, string Status, string? Message = null, DateTimeOffset? UpdatedAt = null);
public sealed record DeviceSetupView(int JobId, int SerialId, int Revision, string FarmName, string ZoneName,
    string Serial, string Name, string? BoardCode, bool CanEdit, string? BlockedReason,
    FieldConnectionAsset[] Gateways, DeviceSetupSensor[] Sensors, FieldConfigurationVersion? Configuration,
    DeviceSetupCheck[] Checks, bool BootstrapReady = false);
