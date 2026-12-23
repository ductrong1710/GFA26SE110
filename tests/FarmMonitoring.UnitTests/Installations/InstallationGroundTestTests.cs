using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using static FarmMonitoring.Domain.Entities.InstallationGroundTestLifecycle;

namespace FarmMonitoring.UnitTests;

public sealed class InstallationGroundTestTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1800000000);
    private static InstallationGroundTestSession Session() => new() { CreatedAt = Now, ExpiresAt = Now.AddMinutes(15) };

    [Fact]
    public void Start_hash_matches_the_documented_cross_language_vector()
    {
        var input = new GroundCommand(Guid.Parse("8a2b5b17-9f36-434d-af60-d9bcd6cb7991"),
            Guid.Parse("dc86b6eb-f4ab-4d98-a38c-c00ddf80222f"));
        Assert.Equal("a92271de9a791fb7c5db204260dbd4722e8708d239cb2d4ad7311e1fdd72d27f",
            InstallationGroundEvidence.Hash(new { action = "start", input }));
    }

    [Fact]
    public void Seal_requires_collection_end_and_cannot_verify_or_restart()
    {
        var s = Session();
        Assert.False(Apply(s, "complete", Now));
        Assert.False(Apply(s, "flight-start", Now));
        Assert.True(Apply(s, "start", Now));
        Assert.False(Apply(s, "start", Now));
        Assert.True(Apply(s, "records", Now));
        Assert.False(Apply(s, "complete", Now));
        Assert.True(Apply(s, "end-collection", Now));
        Assert.False(Apply(s, "records", Now));
        Assert.True(Apply(s, "complete", Now));
        Assert.Equal(Now, s.SealedAt);
        Assert.False(Apply(s, "failure", s.ExpiresAt.AddMinutes(1)));
        Assert.Null(s.ClosedAt);
        Assert.Equal(GroundTestState.SYNCING, s.State);
        Assert.False(Close(s, GroundTestState.VERIFIED, Now, "forged"));
        Assert.False(Apply(s, "start", Now));
    }

    [Theory]
    [InlineData(GroundTestState.FAILED)]
    [InlineData(GroundTestState.CANCELLED)]
    [InlineData(GroundTestState.EXPIRED)]
    [InlineData(GroundTestState.INVALIDATED)]
    public void Closed_sessions_cannot_reopen(GroundTestState terminal)
    {
        var s = Session();
        Assert.True(Close(s, terminal, Now, "stop"));
        Assert.False(Apply(s, "start", Now));
        Assert.False(Close(s, GroundTestState.FAILED, Now, "rewrite"));
    }

    [Fact]
    public void Expiry_is_exclusive_and_never_extended()
    {
        var s = Session();
        Assert.True(Apply(s, "start", Now.AddMinutes(14)));
        Assert.False(Apply(s, "records", Now.AddMinutes(15)));
        Assert.Equal(GroundTestState.EXPIRED, s.State);
    }

    [Fact]
    public void Evidence_is_bound_to_registration_serial_time_and_both_hashes()
    {
        GroundScope scope = new(1, 2, 3, [new(4, 5, 6, 7, 8, "NODE", 9, "ESP8266", "1", "manifest",
            10, 1, "cluster", 11, 2, "dynamic", [new(12, 13, "S1", 14, "DHT11", "1", 60000,
                [new(15, "T", "temperature"), new(16, "H", "humidity")])])]);
        GroundSource sample = new(9, 8, 7, "NODE", "NODE-1", 1, Now.ToUnixTimeSeconds(), Now.ToUnixTimeSeconds(),
            true, 2, 10, "cluster", 11, 2, "dynamic", [new("S1", "T", "VALID", 24)]);
        void Validate(GroundSource r) => InstallationGroundEvidence.Validate(scope, r, Now, Now);
        Validate(sample); // A partial DHT11 sample remains evidence only.
        Assert.Equal("r9:s1", InstallationGroundEvidence.SampleKey(sample));
        Assert.Throws<ConflictException>(() => Validate(sample with { ConfigurationHash = "cluster" }));
        Assert.Throws<ConflictException>(() => Validate(sample with { ClusterConfigurationHash = "dynamic" }));
        Assert.Throws<ValidationException>(() => Validate(sample with { MeasuredAt = sample.MeasuredAt - 1 }));
        Assert.Throws<ValidationException>(() => Validate(sample with { RegistrationId = 8 }));
        Assert.Throws<ValidationException>(() => Validate(sample with { SensorNodeId = 22 }));
        Assert.Throws<ValidationException>(() => Validate(sample with { Measurements = [new("S2", "T", "VALID", 24)] }));
        Assert.Throws<ValidationException>(() => Validate(sample with { Measurements = [new("S1", "H", "SENSOR_ERROR", 0)] }));
        Assert.NotEqual(InstallationGroundEvidence.Hash(sample), InstallationGroundEvidence.Hash(sample with { Sequence = 2 }));
    }

    private static readonly GroundSensor Air = new(12, 13, "DHT-A", 14, "DHT11", "1", 60000,
        [new(15, "T", "air_temperature"), new(16, "H", "air_humidity")]);
    private static readonly GroundSensor Soil = new(21, 22, "SOIL", 23, "SOIL_MOISTURE", "1", 60000,
        [new(24, "S", "soil_moisture")]);
    private static GroundScope Scope(params GroundSensor[] sensors) =>
        new(1, 2, 3, [new(4, 5, 6, 7, 8, "NODE", 9, "ESP8266", "1", "manifest",
            10, 1, "cluster", 11, 2, "dynamic", sensors)]);

    private static GroundSource Sample(long sequence, params GroundMeasurement[] points) =>
        new(9, 8, 7, "NODE", $"NODE-{sequence}", sequence, Now.ToUnixTimeSeconds(), Now.ToUnixTimeSeconds(),
            true, 2, 10, "cluster", 11, 2, "dynamic", points);

    private static InstallationGroundTestSession Sealed()
    {
        var s = Session();
        Assert.True(Apply(s, "start", Now));
        Assert.True(Apply(s, "end-collection", Now.AddSeconds(5)));
        Assert.True(Apply(s, "complete", Now.AddSeconds(7)));
        return s;
    }

    private static GroundEvaluation Grade(GroundScope scope, params GroundSource[] records) =>
        InstallationGroundEvaluation.Evaluate(scope, Sealed(), records,
            records.Select(InstallationGroundEvidence.SampleKey).ToArray());

    [Fact]
    public void One_node_preserves_both_DHT_pairs_and_soil_in_one_record()
    {
        var second = Air with { Serial = "DHT-B", SerialId = 31, SetupId = 30,
            Channels = [new(32, "T2", "air_temperature"), new(33, "H2", "air_humidity")] };
        var scope = Scope(Air, second, Soil);
        var sample = Sample(2, new("DHT-A", "T", "VALID", 21), new("DHT-A", "H", "VALID", 60),
            new("DHT-B", "T2", "VALID", 25), new("DHT-B", "H2", "VALID", 70), new("SOIL", "S", "VALID", 45));
        var result = Grade(scope, sample);
        Assert.Equal(3, result.Passed);
        Assert.All(result.Sensors, s => Assert.Equal("r9:s2", s.SampleKey));
        Assert.Equal(25m, result.Sensors.Single(s => s.SerialId == 31).Channels[0].Value);
        var partial = Grade(scope, Sample(3, new("DHT-A", "T", "VALID", 21), new("DHT-A", "H", "VALID", 60),
            new("DHT-B", "T2", "VALID", 25), new("SOIL", "S", "VALID", 45)));
        Assert.Equal(2, partial.Passed);
        Assert.Equal(GroundSensorStatus.MISSING_CHANNELS, partial.Sensors.Single(s => s.SerialId == 31).Status);
    }

    [Fact]
    public void Live_scope_requires_both_DHT_channels_and_recognizes_firmware_aliases()
    {
        Assert.False(InstallationGroundEvaluation.CoversDriver(Air.DriverCode, [Air.Channels[0]]));
        Assert.False(InstallationGroundEvaluation.CoversDriver(Air.DriverCode, [Air.Channels[0], Soil.Channels[0]]));
        Assert.True(InstallationGroundEvaluation.CoversDriver(Air.DriverCode,
            [Air.Channels[0], Air.Channels[1] with { MeasurementCode = "HUMIDITY" }]));
        Assert.True(InstallationGroundEvaluation.CoversDriver(Soil.DriverCode, Soil.Channels));
    }

    [Fact]
    public void Evaluator_requires_seal_and_never_rewrites_a_verdict()
    {
        var s = Session();
        Assert.False(FinishEvaluation(s, true, Now));
        Assert.True(Apply(s, "start", Now));
        Assert.True(Apply(s, "end-collection", Now));
        Assert.False(FinishEvaluation(s, true, Now));
        Assert.True(Apply(s, "complete", Now));
        Assert.True(FinishEvaluation(s, true, Now));
        Assert.Equal(GroundTestState.VERIFIED, s.State);
        Assert.Equal(Now, s.ClosedAt);
        Assert.False(FinishEvaluation(s, false, Now.AddSeconds(1)));
        Assert.False(Apply(s, "failure", Now));
        Assert.Equal(GroundTestState.VERIFIED, s.State);
        var failed = Sealed();
        Assert.True(FinishEvaluation(failed, false, Now.AddSeconds(8)));
        Assert.Equal(GroundTestState.FAILED, failed.State);
        Assert.Equal("SENSOR_TEST_FAILED", failed.Reason);
        Assert.False(FinishEvaluation(failed, true, Now.AddMinutes(1)));
    }

    [Fact]
    public void A_complete_pair_is_provisional_until_receipt_closure()
    {
        var s = Session();
        var scope = Scope(Air);
        var empty = InstallationGroundEvaluation.Evaluate(scope, s, [], null);
        Assert.Equal(GroundSensorStatus.NO_DATA, Assert.Single(empty.Sensors).Status);
        Assert.True(Apply(s, "start", Now));
        var data = Sample(1, new("DHT-A", "T", "VALID", 0), new("DHT-A", "H", "VALID", 0));
        foreach (var action in new[] { "records", "end-collection" })
        {
            Assert.True(Apply(s, action, Now));
            var pending = InstallationGroundEvaluation.Evaluate(scope, s, [data], null);
            Assert.False(pending.Finalized);
            Assert.Equal(0, pending.Passed);
            Assert.Equal(GroundSensorStatus.IN_PROGRESS, Assert.Single(pending.Sensors).Status);
        }
        Assert.Equal(1, Grade(scope, data).Passed);
    }

    [Fact]
    public void Partial_DHT_samples_cannot_be_stitched_and_soil_uses_its_own_serial()
    {
        var result = Grade(Scope(Air, Soil),
            Sample(2, new("DHT-A", "H", "VALID", 60), new("SOIL", "S", "VALID", 0)),
            Sample(1, new GroundMeasurement("DHT-A", "T", "VALID", 21)));
        Assert.True(result.Finalized);
        Assert.Equal(1, result.Passed);
        Assert.Equal(1, result.Failed);
        Assert.Equal(GroundSensorStatus.MISSING_CHANNELS, result.Sensors[0].Status);
        Assert.Equal("r9:s2", result.Sensors[0].SampleKey);
        Assert.Null(result.Sensors[0].Channels[0].QualityStatus);
        Assert.Equal(60m, result.Sensors[0].Channels[1].Value);
        Assert.Equal(GroundSensorStatus.PASSED, result.Sensors[1].Status);
        Assert.Equal(0m, Assert.Single(result.Sensors[1].Channels).Value);
    }

    [Fact]
    public void A_newer_sensor_error_overrides_an_older_success_and_absent_serial_fails()
    {
        var previous = Sample(3, new("DHT-A", "T", "VALID", 21), new("DHT-A", "H", "VALID", 60));
        var recent = Sample(2, new("DHT-A", "T", "VALID", 22), new("DHT-A", "H", "SENSOR_ERROR", null))
            with { MeasuredAt = Now.ToUnixTimeSeconds() + 1, CollectedAt = Now.ToUnixTimeSeconds() + 1 };
        var result = Grade(Scope(Air, Soil), recent, previous);
        Assert.Equal(2, result.Failed);
        Assert.Equal(GroundSensorStatus.INVALID_DATA, result.Sensors[0].Status);
        Assert.Equal("NODE-2", result.Sensors[0].RecordId);
        Assert.Equal("SENSOR_ERROR", result.Sensors[0].Channels[1].QualityStatus);
        Assert.Equal(GroundSensorStatus.NO_DATA, result.Sensors[1].Status);
        Assert.Null(result.Sensors[1].SampleKey);
    }

    [Fact]
    public void Identically_named_channels_on_two_nodes_cannot_supply_each_other()
    {
        var scope = Scope(Air);
        var other = scope.Targets[0] with { RegistrationId = 19, SensorNodeId = 18, SensorGatewayId = 17,
            DeviceCode = "OTHER", ZoneId = 20, Sensors = [Air with { Serial = "DHT-B", SetupId = 40, SerialId = 41 }] };
        var result = Grade(scope with { Targets = [scope.Targets[0], other] },
            Sample(1, new("DHT-A", "T", "VALID", 22), new("DHT-A", "H", "VALID", 71)));
        Assert.Equal(GroundSensorStatus.PASSED, result.Sensors[0].Status);
        Assert.Equal(GroundSensorStatus.NO_DATA, result.Sensors[1].Status);
        Assert.Equal(20, result.Sensors[1].ZoneId);
        Assert.Equal(41, result.Sensors[1].SerialId);
    }

    [Fact]
    public void Receipt_and_provenance_mismatches_block_evaluation()
    {
        var r = Sample(1, new GroundMeasurement("SOIL", "S", "VALID", 55));
        var scope = Scope(Soil);
        foreach (var receipts in new string[][] { [], ["r9:s1", "r9:s1"], ["r10:s1"] })
            Assert.Throws<ConflictException>(() => InstallationGroundEvaluation.Evaluate(scope, Sealed(), [r], receipts));
        Assert.Throws<ConflictException>(() => Grade(scope, r, r));
        Assert.Throws<ConflictException>(() => Grade(scope, r with { ConfigurationHash = "stale" }));
        Assert.Throws<ValidationException>(() => Grade(scope, r with { RegistrationId = 77 }));
        Assert.Throws<ValidationException>(() => Grade(scope, r with { MeasuredAt = r.MeasuredAt - 1 }));
        Assert.Throws<ValidationException>(() => Grade(scope, r with { CollectedAt = r.CollectedAt + 6 }));
    }

    [Theory]
    [InlineData(GroundTestState.EXPIRED, GroundSensorStatus.FAILED)]
    [InlineData(GroundTestState.FAILED, GroundSensorStatus.FAILED)]
    [InlineData(GroundTestState.CANCELLED, GroundSensorStatus.FAILED)]
    [InlineData(GroundTestState.INVALIDATED, GroundSensorStatus.CONFIGURATION_INVALIDATED)]
    public void Interrupted_sessions_never_show_passing_results(GroundTestState state, GroundSensorStatus status)
    {
        var s = Session();
        Assert.True(Apply(s, "start", Now));
        Assert.True(Close(s, state, Now, "stop"));
        var r = Sample(1, new GroundMeasurement("SOIL", "S", "VALID", 55));
        var result = InstallationGroundEvaluation.Evaluate(Scope(Soil), s, [r], null);
        Assert.Equal(status, Assert.Single(result.Sensors).Status);
        Assert.Equal(0, result.Passed);
    }
}
