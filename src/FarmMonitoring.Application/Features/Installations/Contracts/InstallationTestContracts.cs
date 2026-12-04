using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Features.Installations;

public sealed record PrepareInstallationTest(Guid ExecutionId, int ExpectedRevision);
public sealed record RetryInstallationTest(Guid RequestId);
public sealed record InstallationTestDeviceEvent(Guid ExecutionId, string Action, Guid? RequestId,
    InstallationTestRecord[]? Records = null, string[]? ReceiptKeys = null, DateTimeOffset? OccurredAt = null);
public sealed record InstallationTestRecord(string Key, int ConfigurationId, string ConfigurationHash,
    int SerialId, string ChannelCode, string SampleKey, decimal Value, DateTimeOffset MeasuredAt);
public sealed record InstallationTestChannel(int Id, int ConfigurationId, int SerialId, string Code, string Measurement,
    string? Unit = null, string? DeviceName = null);
public sealed record InstallationTestSnapshot(int GatewayId, string FarmName, FieldZone[] Zones,
    FieldConfigurationVersion[] Configurations, InstallationTestChannel[] Channels);
public sealed record InstallationTestView(int Id, int Number, Guid ExecutionId, InstallationTestState State,
    DateTimeOffset PreparedAt, DateTimeOffset? FlightStartedAt, DateTimeOffset? FlightEndedAt,
    DateTimeOffset? DeadlineAt, int RetriesUsed, InstallationTestSnapshot Snapshot,
    InstallationTestSyncRequest[] Requests, int ReceivedSensors, InstallationTestSensorResult[]? Results);
public sealed record InstallationTestDeviceResponse(InstallationTestView Attempt, string[] ReceiptKeys);
