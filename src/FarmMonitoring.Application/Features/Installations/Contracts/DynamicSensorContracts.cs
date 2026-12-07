using System.Text.Json;
using System.Text.Json.Serialization;

namespace FarmMonitoring.Application.Features.Installations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DynamicSensorInput(int SerialId, Dictionary<string, string> Pins,
    Dictionary<string, string> Channels, int SamplingIntervalMs, JsonElement Configuration);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveDynamicSensors(int ExpectedRevision, int ExpectedConfigurationVersion, DynamicSensorInput[] Sensors,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MeasurementSchemaVersion = null);
public sealed record DynamicSensorOption(int SerialId, int SetupId, string Serial, string Name, int? DriverId,
    string? DriverCode, string? DriverVersion, JsonElement? Definition, bool Available, string? UnavailableReason);
public sealed record DynamicSensorSnapshot(int SerialId, int SetupId, string Serial, int DriverId, string DriverCode,
    string DriverVersion, Dictionary<string, string> Pins, Dictionary<string, string> Channels,
    int SamplingIntervalMs, JsonElement Configuration);
public sealed record DynamicSensorPayload(int SchemaVersion, int FarmId, int ZoneId, int SensorGatewayId,
    string SensorGatewayCode, int SensorNodeId, string SensorNodeCode, string BoardType, string FirmwareVersion,
    string ManifestHash, DynamicSensorSnapshot[] Sensors,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MeasurementSchemaVersion = null);
public sealed record DynamicSensorRevision(int Id, int Version, string PayloadHash, string Status,
    int SavedByUserId, DateTimeOffset SavedAt, DynamicSensorPayload Configuration);
public sealed record DynamicSensorView(int JobRevision, bool CanEdit, string? BlockedReason,
    int? SensorNodeId, string? SensorNodeCode, string? BoardType, string? FirmwareVersion,
    DynamicSensorOption[] Sensors, DynamicSensorRevision[] History);
