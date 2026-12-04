using FarmMonitoring.Application.Features.Installations;

namespace FarmMonitoring.UnitTests;

public sealed class InstallationTestEvaluationTests
{
    private static readonly DateTimeOffset Started = new(2026, 12, 5, 1, 0, 0, TimeSpan.Zero);
    private static readonly InstallationTestSensorTarget Soil = new(10, "SOIL-001", 100, 200, [new(1, "soil_moisture")]);
    private static readonly InstallationTestSensorTarget Dht = new(11, "DHT-001", 101, 201,
        [new(2, "air_temperature"), new(3, "air_humidity")]);

    private static InstallationTestObservation Reading(int attempt, int channel, decimal value = 10, string sample = "sample-1",
        int offsetSeconds = 1, bool valid = true) => new(attempt, channel, sample, value, Started.AddSeconds(offsetSeconds), valid);

    [Fact]
    public void KeepsReadingsAndSerialsSeparateAcrossAttemptsAndZones()
    {
        var replacement = Dht with { SetupId = 12, Serial = "DHT-005" };
        var readings = new[] { Reading(1, 1, 10), Reading(2, 1, 11), Reading(2, 2, 19), Reading(2, 3, 55) };
        var first = InstallationTestEvaluation.Evaluate(1, Started, null, true, [Soil, Dht], readings);
        var second = InstallationTestEvaluation.Evaluate(2, Started, null, true, [Soil, replacement], readings);
        Assert.Equal(10m, Assert.Single(first[0].Observations).Value);
        Assert.Equal(11m, Assert.Single(second[0].Observations).Value);
        Assert.Equal("DHT-001", first[1].Target.Serial);
        Assert.Equal("DHT-005", second[1].Target.Serial);
        Assert.Equal(InstallationTestSensorStatus.NoData, first[1].Status);
        Assert.All(second, result => Assert.Equal(InstallationTestSensorStatus.Passed, result.Status));
    }

    [Fact]
    public void RequiresACompleteFreshSampleAndKeepsOpenResultsPending()
    {
        var readings = new[] { Reading(1, 2), Reading(2, 2, offsetSeconds: -1),
            Reading(2, 2, sample: "one"), Reading(2, 3, sample: "two"), Reading(2, 3, offsetSeconds: 8) };
        var open = Assert.Single(InstallationTestEvaluation.Evaluate(2, Started, Started.AddSeconds(5), false, [Dht], readings));
        var closed = Assert.Single(InstallationTestEvaluation.Evaluate(2, Started, Started.AddSeconds(5), true, [Dht], readings));
        Assert.Equal(InstallationTestSensorStatus.WaitingForData, open.Status);
        Assert.Equal(InstallationTestSensorStatus.MissingMeasurements, closed.Status);
        Assert.Equal(2, closed.Observations.Count);
    }

    [Fact]
    public void DoesNotCarryForwardPassingReadingsOrCountInvalidReadings()
    {
        var results = InstallationTestEvaluation.Evaluate(2, Started, null, true, [Soil, Dht],
            [Reading(1, 1), Reading(2, 2, valid: false), Reading(2, 3, valid: false)]);
        Assert.Equal(InstallationTestSensorStatus.NoData, results[0].Status);
        Assert.Equal(InstallationTestSensorStatus.InvalidData, results[1].Status);
    }
}
