using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Domain.Entities;
using static FarmMonitoring.Application.Features.Installations.GroundSensorStatus;

namespace FarmMonitoring.Application.Features.Installations;

public static class InstallationGroundEvaluation
{
    // Validate the live plan before it becomes evidence. Historical results use
    // the frozen channels even if the hardware catalog changes later.
    public static bool CoversDriver(string driverCode, GroundChannel[] channels)
    {
        var driver = InstallationHardwareCatalog.Driver(driverCode);
        return channels.Length != 0 && (driver == null || driver.Measurements.All(required =>
            channels.Any(c => DeviceSetupRules.Measurement(c.MeasurementCode) == DeviceSetupRules.Measurement(required))));
    }

    public static GroundEvaluation Evaluate(GroundScope scope, InstallationGroundTestSession session,
        IReadOnlyList<GroundSource> sources, IReadOnlyList<string>? sealedReceipts)
    {
        var sealedSession = session.SealedAt.HasValue;
        if (sealedSession != (sealedReceipts != null) || scope.Targets.Length == 0 ||
            scope.Targets.Any(t => t.Sensors.Length == 0 || t.Sensors.Any(s => s.Channels.Length == 0)))
            throw new ConflictException("INVALID_GROUND_EVIDENCE");

        var keys = new HashSet<string>(StringComparer.Ordinal);
        var latest = new Dictionary<(int RegistrationId, string Serial), GroundSource>();
        foreach (var source in sources)
        {
            if (session.StartedAt is not { } start || !keys.Add(InstallationGroundEvidence.SampleKey(source)))
                throw new ConflictException("INVALID_GROUND_EVIDENCE");
            InstallationGroundEvidence.Validate(scope, source, start, session.CollectionEndedAt ?? session.ExpiresAt);
            // Order by source time, not HTTP arrival. Keep one complete source identity
            // per serial even when several serials report in the same ESP record.
            foreach (var point in source.Measurements)
            {
                var key = (source.RegistrationId, point.SensorInstanceCode);
                if (!latest.TryGetValue(key, out var prior) || source.MeasuredAt > prior.MeasuredAt ||
                    source.MeasuredAt == prior.MeasuredAt && source.Sequence > prior.Sequence)
                    latest[key] = source;
            }
        }
        if (sealedReceipts != null && (keys.Count == 0 || sealedReceipts.Count != keys.Count || !keys.SetEquals(sealedReceipts)))
            throw new ConflictException("RECEIPT_MISMATCH");

        var finalized = sealedSession && session.State is GroundTestState.SYNCING or GroundTestState.VERIFIED or GroundTestState.FAILED;
        var results = new List<GroundSensorResult>();
        foreach (var target in scope.Targets)
        foreach (var sensor in target.Sensors)
        {
            latest.TryGetValue((target.RegistrationId, sensor.Serial), out var source);
            var channels = sensor.Channels.Select(c =>
            {
                var point = source?.Measurements.SingleOrDefault(p => p.SensorInstanceCode == sensor.Serial &&
                    p.ChannelCode == c.ChannelCode);
                return new GroundChannelResult(c.ChannelId, c.ChannelCode, c.MeasurementCode, point?.QualityStatus, point?.Value);
            }).ToArray();
            var status = session.State switch
            {
                GroundTestState.INVALIDATED => CONFIGURATION_INVALIDATED,
                GroundTestState.CANCELLED or GroundTestState.EXPIRED or GroundTestState.FAILED when !sealedSession => FAILED,
                _ when source == null => NO_DATA,
                _ when !finalized => IN_PROGRESS,
                _ when channels.Any(c => c.QualityStatus == null) => MISSING_CHANNELS,
                _ when channels.Any(c => c.QualityStatus != "VALID" || !c.Value.HasValue) => INVALID_DATA,
                _ => PASSED
            };
            results.Add(new(target.ZoneId, target.SensorGatewayId, target.SensorNodeId, target.RegistrationId,
                sensor.SetupId, sensor.SerialId, sensor.Serial, sensor.DriverCode, status,
                source == null ? null : InstallationGroundEvidence.SampleKey(source), source?.RecordId,
                source?.MeasuredAt, source?.CollectedAt, channels));
        }
        var passed = results.Count(r => r.Status == PASSED);
        return new(finalized, passed, finalized ? results.Count - passed : results.Count(r => r.Status == FAILED),
            results.ToArray());
    }
}
