using System.Text.Json;
using FarmMonitoring.Application.Features.Alerts;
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
        var (service, channel, readings) = CreateSyncService(_ => new RentalEntitlementDecision(
            authorized, "TEST", RentalEntitlementSource.Mf01, ContractId: 11, SetupId: 22, SerialId: 33,
            EffectiveFrom: DateTimeOffset.UtcNow.AddDays(-1), EffectiveUntil: DateTimeOffset.UtcNow.AddDays(1), SensorInstanceCode: "SERIAL-CO2"));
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Batch_resolves_each_reading_at_its_collection_time(bool reverseOrder)
    {
        var removedAt = new DateTimeOffset(2026, 1, 15, 8, 0, 0, TimeSpan.Zero);
        var approvedAt = removedAt.AddMinutes(5);
        var oldGrant = new RentalEntitlementDecision(true, "AUTHORIZED", RentalEntitlementSource.Mf01,
            ContractId: 11, SetupId: 22, SerialId: 33, EffectiveFrom: removedAt.AddDays(-1),
            EffectiveUntil: removedAt, SensorInstanceCode: "OLD-SERIAL");
        var newGrant = oldGrant with { SetupId = 44, SerialId = 55, SensorInstanceCode = "NEW-SERIAL",
            EffectiveFrom = approvedAt, EffectiveUntil = approvedAt.AddDays(1) };
        RentalEntitlementDecision Resolve(RentalEntitlementRequest request)
        {
            if (request.At < removedAt) return oldGrant;
            if (request.At < approvedAt) return new(false, "NO_ENTITLEMENT");
            return newGrant;
        }

        var (service, _, readings) = CreateSyncService(Resolve);
        SyncRecordRequest Record(string key, DateTimeOffset collectedAt) => new("node", "co2", key,
            JsonSerializer.SerializeToElement(401), collectedAt.AddSeconds(-1).ToString("O"), collectedAt.ToString("O"), "VALID");
        SyncRecordRequest[] records = [
            Record("before-removal", removedAt.AddSeconds(-1)),
            Record("at-approval", approvedAt),
            Record("at-removal", removedAt)
        ];
        if (reverseOrder) Array.Reverse(records);
        var result = await service.SynchronizeAsync(1, 1, new SyncRequest("collection-times", null, records, null), default);

        Assert.Equal(2, result.Accepted);
        Assert.Equal(1, result.Rejected);
        foreach (var outcome in result.Records)
        {
            Assert.Equal(records[outcome.Index].SourceRecordKey, outcome.SourceRecordKey);
            Assert.Equal(outcome.SourceRecordKey == "at-removal" ? SyncOutcomeStatuses.Rejected : SyncOutcomeStatuses.Accepted, outcome.Status);
        }
        Assert.Equal(2, readings.Count);
        var before = Assert.Single(readings, r => r.SourceRecordKey == "before-removal");
        Assert.Equal(oldGrant.SetupId, before.HistoricalSetupId);
        Assert.Equal(oldGrant.SerialId, before.HistoricalSerialId);
        Assert.Equal(oldGrant.SensorInstanceCode, before.HistoricalSensorSerial);
        Assert.Equal(removedAt, before.HistoricalEntitlementEndsAt);
        var after = Assert.Single(readings, r => r.SourceRecordKey == "at-approval");
        Assert.Equal(newGrant.SetupId, after.HistoricalSetupId);
        Assert.Equal(newGrant.SerialId, after.HistoricalSerialId);
        Assert.Equal(newGrant.SensorInstanceCode, after.HistoricalSensorSerial);
        Assert.Equal(approvedAt, after.HistoricalEntitlementStartsAt);
    }

    [Fact]
    public async Task Batch_deduplicates_new_readings_and_rejects_conflicts_without_losing_index_or_key_identity()
    {
        var calls = new List<string>();
        var (service, _, readings) = CreateSyncService(_ => new RentalEntitlementDecision(true, "AUTHORIZED",
            EffectiveFrom: DateTimeOffset.UtcNow.AddDays(-1), EffectiveUntil: DateTimeOffset.UtcNow.AddDays(1)), calls);
        var timestamp = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O");
        var first = new SyncRecordRequest("node", "co2", "event", JsonSerializer.SerializeToElement(401), timestamp, timestamp, "VALID");
        var result = await service.SynchronizeAsync(1, 1, new SyncRequest("batch", null,
            [first, first, first with { Value = JsonSerializer.SerializeToElement(402) },
             first with { SourceRecordKey = "EVENT" }, first with { SourceRecordKey = "bad\0key" }, null], null), default);

        Assert.Equal(["ACCEPTED", "DUPLICATE", "REJECTED", "ACCEPTED", "REJECTED", "REJECTED"],
            result.Records.Select(x => x.Status));
        Assert.Equal(Enumerable.Range(0, 6), result.Records.Select(x => x.Index));
        Assert.Equal(["event", "EVENT"], readings.Select(x => x.SourceRecordKey));
        Assert.Null(result.Records[4].SourceRecordKey);
        Assert.Single(calls, name => name == "FindReadingsAsync");
    }

    private static (SyncService Service, SensorChannel Channel, List<SensorReading> Readings) CreateSyncService(
        Func<RentalEntitlementRequest, RentalEntitlementDecision> resolve, List<string>? calls = null)
    {
        var channel = new SensorChannel { Id = 1, ChannelCode = "co2", IsActive = true, SensorNodeId = 1,
            SensorNode = new SensorNode { Id = 1, DeviceCode = "node", SerialNumber = "SHARED-NODE", IsActive = true,
                ZoneId = 1, Zone = new Zone { Id = 1, FarmId = 1 } } };
        var readings = new List<SensorReading>();
        SyncBatch? batch = null;
        var repo = SyncRetryTests.Proxy<ISyncRepository>((method, args) =>
        {
            calls?.Add(method.Name);
            return Resolve(method.Name, args);
        });
        object? Resolve(string name, object?[] args) => name switch
        {
            "FindBatchAsync" => Task.FromResult(batch),
            "LockSensorsAsync" => Task.FromResult(new LockedSyncSources([channel.SensorNode], [channel])),
            "FindReadingsAsync" => Task.FromResult(readings.ToDictionary(x => (x.SensorChannelId, x.SourceRecordKey))),
            "AddReading" => Add((SensorReading)args[0]!),
            "AddBatch" => batch = (SyncBatch)args[0]!,
            "SaveAsync" => Task.CompletedTask,
            _ => throw new NotSupportedException(name)
        };
        object? Add(SensorReading reading) { readings.Add(reading); return null; }
        var missions = SyncRetryTests.Proxy<IMissionRepository>((method, args) => method.Name switch
        {
            "InTransactionAsync" => ((Delegate)args[0]!).DynamicInvoke(),
            "LockGatewayAsync" => Task.FromResult<Gateway?>(new Gateway { Id = 1, IsActive = true, GatewayType = GatewayTypes.Uav }),
            _ => throw new NotSupportedException(method.Name)
        });
        var alerts = new AlertService(null!, SyncRetryTests.Proxy<IAlertRepository>((_, _) => Task.FromResult<SensorThreshold?>(null)), null!, null!, TimeProvider.System, null!);
        var (registration, _, registrationService) = SyncRetryTests.AuthorizedRegistration(SyncRetryTests.AuthorizedTargets(channel));
        var entitlement = SyncRetryTests.Proxy<IRentalEntitlementService>((_, args) =>
            Task.FromResult(resolve((RentalEntitlementRequest)args[0]!)));
        var service = new SyncService(repo, missions, registration, registrationService, entitlement, new SyncValidator(), TimeProvider.System, alerts);
        return (service, channel, readings);
    }
}
