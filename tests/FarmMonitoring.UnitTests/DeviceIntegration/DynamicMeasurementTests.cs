using System.Text.Json;
using FarmMonitoring.Application.Features.Alerts;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Features.Sync;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.UnitTests;

public class DynamicMeasurementTests
{
    [Fact]
    public void Instance_identity_survives_transport_without_changing_legacy_serialization()
    {
        var json = """{"SensorNodeCode":"node","ChannelCode":"co2","SourceRecordKey":"node-1:co2","Value":401,"MeasuredAt":"2026-12-06T01:00:00Z","CollectedAt":"2026-12-06T01:00:01Z","QualityStatus":"VALID","OfflineEvidence":null}""";
        var legacy = JsonSerializer.Deserialize<SyncRecordRequest>(json)!;
        Assert.Equal(json, JsonSerializer.Serialize(legacy));
        var v2 = JsonSerializer.Deserialize<SyncRecordRequest>(json[..^1] + ",\"SensorInstanceCode\":\"SERIAL-CO2\"}")!;
        Assert.Contains("\"SensorInstanceCode\":\"SERIAL-CO2\"", JsonSerializer.Serialize(v2));
    }

    [Theory]
    [InlineData("SERIAL-CO2", "co2", true, true)]
    [InlineData("OTHER-SERIAL", "co2", true, false)]
    [InlineData("SERIAL-CO2", "unknown", true, false)]
    [InlineData("SERIAL-CO2", "co2", false, false)]
    [InlineData("", "co2", true, false)]
    [InlineData(null, "co2", true, true)]
    public async Task Sync_checks_physical_instance_and_real_channel_entitlement(string? instance, string code, bool authorized, bool accepted)
    {
        var channel = new SensorChannel { Id = 1, ChannelCode = "co2", IsActive = true, SensorNodeId = 1,
            SensorNode = new SensorNode { Id = 1, DeviceCode = "node", SerialNumber = "SHARED-NODE", IsActive = true,
                ZoneId = 1, Zone = new Zone { Id = 1, FarmId = 1 } } };
        var readings = new List<SensorReading>();
        SyncBatch? batch = null;
        var repo = SyncRetryTests.Proxy<ISyncRepository>((method, args) => method.Name switch
        {
            "FindBatchAsync" => Task.FromResult(batch),
            "LockChannelsAsync" => Task.FromResult<IReadOnlyList<SensorChannel>>([channel]),
            "FindReadingAsync" => Task.FromResult<SensorReading?>(null),
            "AddReading" => Add((SensorReading)args[0]!),
            "AddBatch" => batch = (SyncBatch)args[0]!,
            "SaveAsync" => Task.CompletedTask,
            _ => throw new NotSupportedException(method.Name)
        });
        object? Add(SensorReading reading) { readings.Add(reading); return null; }
        var missions = SyncRetryTests.Proxy<IMissionRepository>((method, args) => method.Name switch
        {
            "InTransactionAsync" => ((Delegate)args[0]!).DynamicInvoke(),
            "LockGatewayAsync" => Task.FromResult<Gateway?>(new Gateway { Id = 1, IsActive = true, GatewayType = GatewayTypes.Uav }),
            _ => throw new NotSupportedException(method.Name)
        });
        var alerts = new AlertService(null!, SyncRetryTests.Proxy<IAlertRepository>((_, _) => Task.FromResult<SensorThreshold?>(null)), null!, null!, TimeProvider.System, null!);
        var (registration, _, registrationService) = SyncRetryTests.AuthorizedRegistration(SyncRetryTests.AuthorizedTargets(channel));
        var entitlement = SyncRetryTests.Proxy<IRentalEntitlementService>((_, _) => Task.FromResult(new RentalEntitlementDecision(
            authorized, "TEST", RentalEntitlementSource.Mf01, ContractId: 11, SetupId: 22, SerialId: 33,
            EffectiveFrom: DateTimeOffset.UtcNow.AddDays(-1), EffectiveUntil: DateTimeOffset.UtcNow.AddDays(1), SensorInstanceCode: "SERIAL-CO2")));
        var service = new SyncService(repo, missions, registration, registrationService, entitlement, new SyncValidator(), TimeProvider.System, alerts);
        var timestamp = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O");
        var record = new SyncRecordRequest("node", code, "node-1:co2", JsonSerializer.SerializeToElement(401), timestamp, timestamp, "VALID", SensorInstanceCode: instance);
        var request = new SyncRequest("batch-v2", null, [record], null);
        var result = await service.SynchronizeAsync(1, 1, request, default);
        Assert.Equal(accepted ? 1 : 0, result.Accepted);
        Assert.Equal(accepted ? 0 : 1, result.Rejected);
        if (!accepted) { Assert.Empty(readings); return; }
        var reading = Assert.Single(readings);
        Assert.Equal("SERIAL-CO2", reading.HistoricalSensorSerial);
        Assert.Equal(33, reading.HistoricalSerialId);
        Assert.Equal("co2", reading.HistoricalChannelCode);
        channel.SensorNode.SerialNumber = "REASSIGNED-NODE";
        channel.ChannelCode = "renamed";
        Assert.Equal(JsonSerializer.Serialize(result), JsonSerializer.Serialize(await service.SynchronizeAsync(1, 1, request, default)));
        Assert.Single(readings);
        Assert.Equal("SERIAL-CO2", reading.HistoricalSensorSerial);
    }
}
