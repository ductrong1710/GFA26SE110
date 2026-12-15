using System.Globalization;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Installations;

public static class InstallationGroundEvidence
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public static string Hash<T>(T input) =>
        DynamicSensorRules.Hash(DynamicSensorRules.Canonical(JsonSerializer.SerializeToElement(input, Web)));

    public static string SampleKey(GroundSource source) =>
        FormattableString.Invariant($"r{source.RegistrationId}:s{source.Sequence}");

    public static void Validate(GroundScope scope, GroundSource record, DateTimeOffset start, DateTimeOffset received)
    {
        var target = scope.Targets.SingleOrDefault(t => t.RegistrationId == record.RegistrationId);
        if (target is null || record.SensorNodeId != target.SensorNodeId || record.SensorGatewayId != target.SensorGatewayId ||
            record.DeviceCode != target.DeviceCode || record.Sequence is < 1 or > uint.MaxValue ||
            record.RecordId != record.DeviceCode + "-" + record.Sequence.ToString(CultureInfo.InvariantCulture))
            throw new ValidationException("SOURCE_MISMATCH");
        if (record.SchemaVersion != 2 || record.ConfigurationId != target.SensorConfigurationId ||
            record.ConfigurationVersion != target.SensorVersion || record.ConfigurationHash != target.PayloadHash ||
            record.ClusterConfigurationId != target.ClusterConfigurationId || record.ClusterConfigurationHash != target.ClusterHash)
            throw new ConflictException("CONFIGURATION_MISMATCH");
        // ESP reports integer Unix seconds. Discard the partial first second rather than rounding start down.
        if (!record.TimeSynced || record.MeasuredAt < 0 || record.MeasuredAt > record.CollectedAt ||
            record.CollectedAt > received.ToUnixTimeSeconds() || DateTimeOffset.FromUnixTimeSeconds(record.MeasuredAt) < start)
            throw new ValidationException("INVALID_SAMPLE_TIME");
        if (record.Measurements is not { Length: > 0 and <= 32 }) throw new ValidationException("INVALID_MEASUREMENTS");
        var channels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var point in record.Measurements)
        {
            if (point is null || !channels.Add(point.ChannelCode) ||
                !target.Sensors.Any(s => s.Serial == point.SensorInstanceCode && s.Channels.Any(c => c.ChannelCode == point.ChannelCode)))
                throw new ValidationException("CHANNEL_MISMATCH");
            if (point is not ({ QualityStatus: "VALID", Value: >= -1000000000000m and <= 1000000000000m }
                or { QualityStatus: "SENSOR_ERROR", Value: null }))
                throw new ValidationException("INVALID_QUALITY");
        }
    }
}
