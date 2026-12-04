using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    private static DateTimeOffset TestTimestamp(DateTimeOffset timestamp) =>
        timestamp.ToUniversalTime().AddTicks(-(timestamp.Ticks % 10));
    private DbSet<InstallationTestAttempt> TestAttempts => db.Set<InstallationTestAttempt>();
    private sealed record TestEvidence(InstallationTestRecord[] Receipts, InstallationTestSensorResult[]? Results = null);

    private async Task RequireNoTestInProgressAsync(int jobId, CancellationToken ct)
    {
        if (await TestAttempts.AnyAsync(attempt => attempt.InstallationJobId == jobId &&
            (attempt.State == InstallationTestState.Prepared || attempt.State == InstallationTestState.Flying ||
             attempt.State == InstallationTestState.Syncing), ct))
            throw new ConflictException("Chờ lần kiểm thử đang thực hiện kết thúc trước khi đổi thiết bị hoặc cấu hình.");
    }

    public async Task<InstallationTestView[]> TestsAsync(int jobId, int actor, CancellationToken ct)
    {
        await ScopeAsync(jobId, actor, false, ct);
        return (await TestAttempts.AsNoTracking().Where(x => x.InstallationJobId == jobId)
            .OrderByDescending(x => x.Number).ToArrayAsync(ct)).Select(TestView).ToArray();
    }

    public async Task<InstallationTestView> PrepareTestAsync(int jobId, int actor, PrepareInstallationTest input,
        DateTimeOffset now, CancellationToken ct)
    {
        if (input.ExecutionId == Guid.Empty) throw new ConflictException("Thiếu định danh lần kiểm thử.");
        now = TestTimestamp(now);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        Require(scope, false, input.ExpectedRevision);
        var previous = await TestAttempts.Where(x => x.InstallationJobId == jobId)
            .OrderByDescending(x => x.Number).ToArrayAsync(ct);
        var duplicate = previous.FirstOrDefault(x => x.ExecutionId == input.ExecutionId);
        if (duplicate is not null) return TestView(duplicate);
        await RequireInstallationAsync(jobId, ct);
        if (scope.Job.Status != InstallationJobStatus.IN_PROGRESS ||
            scope.Expansion is not null || scope.Request.RentalSupplementId is not null ||
            previous.Any(x => x.State != InstallationTestState.SyncFailed && x.State != InstallationTestState.Synchronized))
            throw new ConflictException("Chưa đủ điều kiện chuẩn bị lần kiểm thử toàn Farm mới.");
        var layout = await LayoutAsync(scope, ct);
        var trip = await LatestTripAsync(jobId, ct);
        layout = WithActualGeometry(layout, Draft(trip.ReportDraftJson)?.Geometry ?? (await LatestSnapshotAsync(jobId, ct))?.ActualGeometry);
        var assets = await ConnectionAssetsAsync(scope, layout, now, ct);
        var gateways = assets.Where(x => x.View.Kind == "UAV_GATEWAY").ToArray();
        if (gateways.Length != 1 || gateways[0].Setup.GatewayId is not int gatewayId)
            throw new ConflictException("Cần một UAV Gateway đã xác nhận cho toàn bộ phạm vi kiểm thử.");
        var competing = await TestAttempts.FromSqlInterpolated($"""
            SELECT *, xmin FROM installation_test_attempts
            WHERE ("SnapshotJson"->>'gatewayId')::int = {gatewayId}
              AND "State" IN ('Prepared', 'Flying', 'Syncing')
            """).AsNoTracking().AnyAsync(ct);
        if (competing || await FlightReservation.Active(db, now).AnyAsync(x => x.GatewayId == gatewayId, ct))
            throw new ConflictException("UAV Gateway đang được giữ cho một lượt bay khác.");
        var rows = await DeviceConfigurationRows(gatewayId).Where(x => x.JobId == jobId && x.Registration.UavGatewayId == gatewayId)
            .OrderBy(x => x.Id).ToArrayAsync(ct);
        var configurations = new List<FieldConfigurationVersion>();
        var channels = new List<InstallationTestChannel>();
        foreach (var row in rows)
        {
            var version = ConfigurationView(row);
            if (row.UavGatewayAcknowledgedAt is null || row.SensorGatewayAcknowledgedAt is null ||
                !version.Configuration.WiringValidated || !await ConfigurationCurrentAsync(row, now, ct))
                throw new ConflictException("Cần cấu hình còn hiệu lực và ACK của cả hai gateway.");
            configurations.Add(version);
            foreach (var sensor in version.Configuration.Sensors)
            {
                var binding = await (from link in db.Set<InstallationChannelBinding>()
                    join channel in db.SensorChannels on link.SensorChannelId equals channel.Id
                    where link.SetupId == sensor.SetupId && link.ReleasedAt == null && channel.IsActive &&
                        channel.SensorNodeId == row.Registration.SensorNodeId
                    select new { channel.Id, channel.ChannelCode, channel.SensorType.Unit }).ToDictionaryAsync(x => x.ChannelCode, ct);
                foreach (var channel in sensor.Channels)
                {
                    if (!binding.TryGetValue(channel.ChannelCode, out var bound))
                        throw new ConflictException("Kênh trong cấu hình chưa được gắn hợp lệ.");
                    channels.Add(new(bound.Id, row.Id, sensor.SerialId, channel.ChannelCode, channel.MeasurementCode,
                        channel.MeasurementCode == "soil_moisture" ? null : bound.Unit,
                        assets.FirstOrDefault(asset => asset.Setup.Id == sensor.SetupId)?.View.Name));
                }
            }
        }
        var included = configurations.SelectMany(x => x.Configuration.Sensors).Select(x => x.SetupId)
            .Concat(rows.Select(x => x.SensorGatewaySetupId)).ToHashSet();
        var required = layout.Lines.Where(line => line.DeploymentRole is "SENSOR" or "SENSOR_GATEWAY" || line.Measurements.Length > 0).ToArray();
        if (channels.Count == 0 || channels.Select(x => x.Id).Distinct().Count() != channels.Count ||
            included.Any(id => assets.All(asset => asset.Setup.Id != id)) ||
            required.Any(line => assets.Count(asset => included.Contains(asset.Setup.Id) &&
                asset.Setup.StockSerial.LineKey == line.Id && asset.Setup.ZoneId == line.ZoneId) != line.Quantity) ||
            layout.Zones.Any(zone => configurations.All(config => config.Configuration.ZoneId != zone.Id)))
            throw new ConflictException("Cần cấu hình và xác nhận đầy đủ cảm biến, Sensor Gateway trong mọi Zone.");
        var attempt = new InstallationTestAttempt
        {
            InstallationJobId = jobId, FarmId = scope.Request.FarmId, TechnicianId = actor,
            Number = (previous.FirstOrDefault()?.Number ?? 0) + 1, ExecutionId = input.ExecutionId, PreparedAt = now,
            SnapshotJson = Write(new InstallationTestSnapshot(gatewayId, scope.Request.Farm.Name, layout.Zones, [.. configurations], [.. channels]))
        };
        db.Add(attempt);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return TestView(attempt);
    }

    public async Task<InstallationTestView> RetryTestAsync(int jobId, int attemptId, int actor, Guid requestId,
        DateTimeOffset now, CancellationToken ct)
    {
        now = TestTimestamp(now);
        var scope = await ScopeAsync(jobId, actor, false, ct);
        if (!scope.Technician) throw AccessDeniedException.OutsideScope();
        await RequireInstallationAsync(jobId, ct);
        InstallationTestAttempt? changed = null;
        if (!await new InstallationTestAttemptStore(db).TransitionVerifiedAsync(attemptId, async (attempt, lifecycle) =>
            {
                var current = await ScopeAsync(jobId, actor, false, ct);
                if (!current.Technician || attempt.InstallationJobId != jobId || attempt.TechnicianId != actor) return false;
                var snapshot = Read<InstallationTestSnapshot>(attempt.SnapshotJson);
                if (!await TestSnapshotCurrentAsync(attempt, snapshot, snapshot.GatewayId, now, ct)) return false;
                if (lifecycle.RequestRetry(requestId, now) is null) return false;
                changed = attempt;
                return true;
            }, ct)) throw new ConflictException("Chưa thể yêu cầu đồng bộ lại lần kiểm thử này.");
        return TestView(changed!);
    }

    public async Task<InstallationTestView[]> PollTestsAsync(int gatewayId, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await TestAttempts.FromSqlInterpolated($"""
            SELECT *, xmin FROM installation_test_attempts
            WHERE ("SnapshotJson"->>'gatewayId')::int = {gatewayId}
              AND "State" IN ('Prepared', 'Flying', 'Syncing')
            ORDER BY "Id"
            """).AsNoTracking().ToArrayAsync(ct);
        var result = new List<InstallationTestView>();
        foreach (var row in rows)
        {
            var snapshot = Read<InstallationTestSnapshot>(row.SnapshotJson);
            if (await TestSnapshotCurrentAsync(row, snapshot, gatewayId, now, ct)) result.Add(TestView(row));
        }
        return [.. result];
    }

    private static TestEvidence Evidence(InstallationTestAttempt attempt) =>
        attempt.ResultsJson is null ? new([]) : Read<TestEvidence>(attempt.ResultsJson);

    public async Task<InstallationTestDeviceResponse> TestDeviceEventAsync(int gatewayId, int attemptId,
        InstallationTestDeviceEvent input, TimeSpan timeout, DateTimeOffset now, CancellationToken ct)
    {
        now = TestTimestamp(now);
        InstallationTestAttempt? changed = null;
        string[] receiptKeys = [];
        var applied = await new InstallationTestAttemptStore(db).TransitionVerifiedAsync(attemptId, async (attempt, lifecycle) =>
        {
            var snapshot = Read<InstallationTestSnapshot>(attempt.SnapshotJson);
            if (snapshot.GatewayId != gatewayId || attempt.ExecutionId != input.ExecutionId)
                throw AccessDeniedException.OutsideScope();
            if (!await TestSnapshotCurrentAsync(attempt, snapshot, gatewayId, now, ct)) return false;

            changed = attempt;
            var occurred = TestTimestamp(input.OccurredAt ?? now);
            if (input.Action is "flight-start" or "flight-end" && (occurred < attempt.PreparedAt || occurred > now)) return false;
            if (input.Action == "flight-start")
                return lifecycle.RecordFlightStart(occurred) || lifecycle.State == InstallationTestState.Flying;
            if (input.RequestId is not Guid id || id == Guid.Empty) return false;
            if (input.Action == "flight-end")
                return lifecycle.RecordFlightEnd(id, occurred, now) || lifecycle.Requests.FirstOrDefault()?.Id == id;

            var current = lifecycle.Requests.LastOrDefault();
            if (current?.Id != id) return false;
            if (input.Action == "sync-start")
                return (current.DeadlineAt is null || now < current.DeadlineAt) && lifecycle.BeginSync(id, now, timeout);
            if (input.Action == "sync-failed")
                return lifecycle.RecordVerifiedSyncOutcome(id, false, now);

            var evidence = Evidence(attempt);
            var receipts = evidence.Receipts.ToDictionary(record => record.Key, StringComparer.Ordinal);
            if (input.Action == "records")
            {
                if (input.Records is not { Length: > 0 and <= 500 }) return false;
                foreach (var record in input.Records)
                {
                    if (record is null || string.IsNullOrWhiteSpace(record.Key) || record.Key.Length > 150 ||
                        string.IsNullOrWhiteSpace(record.SampleKey) || record.SampleKey.Length > 150 ||
                        !snapshot.Configurations.Any(config => config.Id == record.ConfigurationId && config.Hash == record.ConfigurationHash) ||
                        !snapshot.Channels.Any(channel => channel.ConfigurationId == record.ConfigurationId &&
                            channel.SerialId == record.SerialId && channel.Code == record.ChannelCode) ||
                        record.MeasuredAt < lifecycle.FlightStartedAt || record.MeasuredAt > lifecycle.FlightEndedAt)
                        return false;
                    if (receipts.TryGetValue(record.Key, out var previous))
                    {
                        if (previous != record) return false;
                    }
                    else
                    {
                        if (current.State != InstallationTestSyncState.Processing || now >= current.DeadlineAt || receipts.Count >= 20000)
                            return false;
                        receipts.Add(record.Key, record);
                    }
                }
                receiptKeys = input.Records.Select(record => record.Key).ToArray();
                attempt.ResultsJson = Write(evidence with { Receipts = [.. receipts.Values] });
                return true;
            }
            if (input.Action != "sync-complete" || input.ReceiptKeys is not { Length: <= 20000 } ||
                input.ReceiptKeys.Length != receipts.Count || !receipts.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(input.ReceiptKeys) ||
                !lifecycle.RecordVerifiedSyncOutcome(id, true, now))
                return false;
            if (evidence.Results is null)
            {
                var channelIds = snapshot.Channels.ToDictionary(channel => (channel.ConfigurationId, channel.SerialId, channel.Code));
                var targets = snapshot.Configurations.SelectMany(version => version.Configuration.Sensors.Select(sensor =>
                    new InstallationTestSensorTarget(sensor.SetupId, sensor.Serial, version.Configuration.ZoneId, version.Configuration.SensorGatewaySerialId,
                        sensor.Channels.Select(channel => new InstallationTestMeasurement(
                            channelIds[(version.Id, sensor.SerialId, channel.ChannelCode)].Id, channel.MeasurementCode)).ToArray()))).ToArray();
                var observations = receipts.Values.Select(record => new InstallationTestObservation(attempt.Id,
                    channelIds[(record.ConfigurationId, record.SerialId, record.ChannelCode)].Id, record.SampleKey, record.Value, record.MeasuredAt, true));
                attempt.ResultsJson = Write(evidence with { Results = InstallationTestEvaluation.Evaluate(attempt.Id,
                    lifecycle.FlightStartedAt!.Value, lifecycle.FlightEndedAt, true, targets, observations) });
            }
            return true;
        }, ct);
        if (!applied) throw new ConflictException("Sự kiện kiểm thử không khớp cấu hình, yêu cầu đồng bộ, biên nhận hoặc thời hạn hiện tại.");
        return new(TestView(changed!), receiptKeys);
    }

    private async Task<bool> TestSnapshotCurrentAsync(InstallationTestAttempt attempt, InstallationTestSnapshot snapshot,
        int gatewayId, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await DeviceConfigurationRows(gatewayId).Where(row => row.JobId == attempt.InstallationJobId &&
            row.Registration.UavGatewayId == gatewayId).AsNoTracking().ToArrayAsync(ct);
        if (rows.Length != snapshot.Configurations.Length ||
            await db.InstallationJobs.AnyAsync(job => job.Id == attempt.InstallationJobId && job.TechnicianId != attempt.TechnicianId, ct))
            return false;
        foreach (var row in rows)
            if (!snapshot.Configurations.Any(version => version.Id == row.Id && version.Hash == row.PayloadHash) ||
                !await ConfigurationCurrentAsync(row, now, ct)) return false;
        return true;
    }

    private static InstallationTestView TestView(InstallationTestAttempt attempt)
    {
        var requests = Read<InstallationTestSyncRequest[]>(attempt.SyncHistoryJson);
        var evidence = Evidence(attempt);
        return new(attempt.Id, attempt.Number, attempt.ExecutionId, attempt.State, attempt.PreparedAt,
            attempt.FlightStartedAt, attempt.FlightEndedAt, attempt.SyncDeadlineAt, Math.Max(0, requests.Length - 1),
            Read<InstallationTestSnapshot>(attempt.SnapshotJson), requests,
            evidence.Receipts.Select(record => record.SerialId).Distinct().Count(), evidence.Results);
    }
}
