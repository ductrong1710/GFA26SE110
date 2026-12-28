using FarmMonitoring.Domain.Entities;
using System.Text.Json.Serialization;

namespace FarmMonitoring.Application.Features.Installations;

public sealed record PrepareInstallationTest(Guid ExecutionId, int ExpectedRevision);
public sealed record RetryInstallationTest(Guid RequestId);
public sealed record InstallationTestRemediationInput(int ExpectedRevision, Guid RequestId, string Action,
    string Reason, string? RepairNotes, int? ReplacementSerialId, FarmMonitoring.Application.Common.EvidenceImageData[]? Images,
    bool ConfirmedDamaged = false);
public sealed record InstallationTestRemediation(Guid RequestId, int SerialId, string Serial, string Action,
    string Reason, string? RepairNotes, int ActorId, DateTimeOffset CreatedAt, int ConfigurationId, string ConfigurationHash,
    int? ReplacementSerialId, string? ReplacementSerial, FarmMonitoring.Application.Common.EvidenceImageData[] Images,
    bool ConfirmedDamaged = false, string? RetestStatus = null, int? RetestNumber = null);
public sealed record InstallationTestDeviceEvent(Guid ExecutionId, string Action, Guid? RequestId,
    InstallationTestRecord[]? Records = null, string[]? ReceiptKeys = null, DateTimeOffset? OccurredAt = null);
public sealed record InstallationTestRecord(string Key, int ConfigurationId, string ConfigurationHash,
    int SerialId, string ChannelCode, string SampleKey, decimal Value, DateTimeOffset MeasuredAt);
public sealed record InstallationTestChannel(int Id, int ConfigurationId, int SerialId, string Code, string Measurement,
    string? Unit = null, string? DeviceName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? GatewayName = null);
public sealed record InstallationTestSnapshot(int GatewayId, string FarmName, FieldZone[] Zones,
    FieldConfigurationVersion[] Configurations, InstallationTestChannel[] Channels, bool IsPartial = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? SampleUavSerialId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    InstallationSampleDevice[]? SampleDevices = null);
public sealed record InstallationSampleDevice(int SerialId, int LineId, int TypeId, string Serial, string? DriverCode);
public sealed record InstallationTestView(int Id, int Number, Guid ExecutionId, InstallationTestState State,
    DateTimeOffset PreparedAt, DateTimeOffset? FlightStartedAt, DateTimeOffset? FlightEndedAt,
    DateTimeOffset? DeadlineAt, int RetriesUsed, InstallationTestSnapshot Snapshot,
    InstallationTestSyncRequest[] Requests, int ReceivedSensors, InstallationTestSensorResult[]? Results,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] InstallationTestRemediation[]? Remediations = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ResultCurrent = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? FromCurrentTrip = null);
public sealed record InstallationTestDeviceResponse(InstallationTestView Attempt, string[] ReceiptKeys);
