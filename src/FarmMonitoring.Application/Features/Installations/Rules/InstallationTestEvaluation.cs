namespace FarmMonitoring.Application.Features.Installations;

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<InstallationTestSensorStatus>))]
public enum InstallationTestSensorStatus
{
    WaitingForData,
    Passed,
    MissingMeasurements,
    NoData,
    InvalidData
}

public sealed record InstallationTestMeasurement(int ChannelId, string MeasurementCode);
public sealed record InstallationTestSensorTarget(int SetupId, string Serial, int ZoneId, int SensorGatewayId,
    IReadOnlyList<InstallationTestMeasurement> Measurements);
public sealed record InstallationTestObservation(int AttemptId, int ChannelId, string SampleKey, decimal Value,
    DateTimeOffset MeasuredAt, bool IsValid);
public sealed record InstallationTestSensorResult(InstallationTestSensorTarget Target, InstallationTestSensorStatus Status,
    IReadOnlyList<InstallationTestObservation> Observations);

public static class InstallationTestEvaluation
{
    public static InstallationTestSensorResult[] Evaluate(int attemptId, DateTimeOffset startedAt,
        DateTimeOffset? collectionEndedAt, bool resultsClosed, IReadOnlyList<InstallationTestSensorTarget> targets,
        IEnumerable<InstallationTestObservation> observations)
    {
        var scoped = observations.Where(reading => reading.AttemptId == attemptId && reading.MeasuredAt >= startedAt &&
            (collectionEndedAt is null || reading.MeasuredAt <= collectionEndedAt.Value))
            .ToLookup(reading => reading.ChannelId);
        return targets.Select(target =>
        {
            var channels = target.Measurements.Select(measurement => measurement.ChannelId).Distinct().ToArray();
            var received = channels.SelectMany(channel => scoped[channel]).OrderBy(reading => reading.MeasuredAt).ToArray();
            var valid = received.Where(reading => reading.IsValid).ToArray();
            var hasCompleteSample = channels.Length > 0 && valid.GroupBy(reading => reading.SampleKey, StringComparer.Ordinal)
                .Any(sample => !string.IsNullOrWhiteSpace(sample.Key) &&
                    sample.Select(reading => reading.ChannelId).Distinct().Count() == channels.Length);
            var status = hasCompleteSample ? InstallationTestSensorStatus.Passed :
                !resultsClosed ? InstallationTestSensorStatus.WaitingForData :
                received.Length == 0 ? InstallationTestSensorStatus.NoData :
                valid.Length == 0 ? InstallationTestSensorStatus.InvalidData :
                InstallationTestSensorStatus.MissingMeasurements;
            return new InstallationTestSensorResult(target, status, received);
        }).ToArray();
    }
}
