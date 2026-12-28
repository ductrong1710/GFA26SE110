using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    private static DateTimeOffset TestTimestamp(DateTimeOffset timestamp) =>
        timestamp.ToUniversalTime().AddTicks(-(timestamp.Ticks % 10));
    private DbSet<InstallationTestAttempt> TestAttempts => db.Set<InstallationTestAttempt>();
    private sealed record TestEvidence(InstallationTestRecord[] Receipts, InstallationTestSensorResult[]? Results = null,
        InstallationTestRemediation[]? Remediations = null, int? TripId = null);

    private static bool IsFromTrip(InstallationTestAttempt attempt, InstallationTrip trip) =>
        Evidence(attempt).TripId is int tripId ? tripId == trip.Id : attempt.PreparedAt >= trip.InstallationStartedAt;

    private async Task RequireNoTestInProgressAsync(int jobId, CancellationToken ct)
    {
        if (await TestAttempts.AnyAsync(attempt => attempt.InstallationJobId == jobId &&
            (attempt.State == InstallationTestState.Prepared || attempt.State == InstallationTestState.Flying ||
             attempt.State == InstallationTestState.Syncing), ct))
            throw new ConflictException("Chờ lần kiểm thử đang thực hiện kết thúc trước khi đổi thiết bị hoặc cấu hình.");
    }

    public async Task<InstallationTestView[]> TestsAsync(int jobId, int actor, DateTimeOffset now, CancellationToken ct)
    {
        await ScopeAsync(jobId, actor, false, ct);
        var attempts = await TestAttempts.AsNoTracking().Where(x => x.InstallationJobId == jobId)
            .OrderByDescending(x => x.Number).ToArrayAsync(ct);
        var result = attempts.Select(attempt => TestView(attempt) with
        {
            Remediations = (Evidence(attempt).Remediations ?? []).Select(item => item with { Images = [] }).ToArray(),
            ResultCurrent = false
        }).ToArray();
        if (attempts.FirstOrDefault() is { } latest)
        {
            var trip = await LatestTripAsync(jobId, ct);
            var currentTrip = IsFromTrip(latest, trip);
            result[0] = result[0] with { FromCurrentTrip = currentTrip };
            if (latest.State is InstallationTestState.Synchronized or InstallationTestState.Simulated && currentTrip &&
                Evidence(latest).Remediations is not { Length: > 0 })
            {
                result[0] = result[0] with
                {
                    ResultCurrent = await TestSnapshotCurrentAsync(latest, result[0].Snapshot, result[0].Snapshot.GatewayId, now, ct)
                };
            }
        }
        for (var index = 0; index < result.Length; index++)
        {
            var source = result[index];
            result[index] = source with { Remediations = source.Remediations!.Select(entry =>
                RemediationStatus(entry, source, result.Take(index))).ToArray() };
        }
        return result;
    }

    private static InstallationTestRemediation RemediationStatus(InstallationTestRemediation entry,
        InstallationTestView source, IEnumerable<InstallationTestView> newer)
    {
        if (entry.Action == "unresolved") return entry with { RetestStatus = "Unresolved" };
        var original = source.Snapshot.Configurations.Single(version => version.Id == entry.ConfigurationId);
        var serialId = entry.ReplacementSerialId ?? entry.SerialId;
        foreach (var attempt in newer)
        {
            if (attempt.State != InstallationTestState.Synchronized || attempt.Results is null) continue;
            var configuration = attempt.Snapshot.Configurations.FirstOrDefault(version =>
                version.Configuration.ZoneId == original.Configuration.ZoneId &&
                version.Configuration.Sensors.Any(sensor => sensor.SerialId == serialId));
            var sensor = configuration?.Configuration.Sensors.First(sensor => sensor.SerialId == serialId);
            if (sensor is null || attempt.Results.FirstOrDefault(row => row.Target.SetupId == sensor.SetupId &&
                row.Target.Serial == sensor.Serial) is not { } result) continue;
            return entry with
            {
                RetestStatus = result.Status == InstallationTestSensorStatus.Passed ? "Verified" : "Failed",
                RetestNumber = attempt.Number
            };
        }
        return entry with { RetestStatus = "Pending" };
    }

    public async Task<InstallationTestRemediation> RemediationDetailAsync(int jobId, int attemptId, Guid requestId,
        int actor, CancellationToken ct)
    {
        await ScopeAsync(jobId, actor, false, ct);
        var attempt = await TestAttempts.AsNoTracking().SingleOrDefaultAsync(row =>
            row.Id == attemptId && row.InstallationJobId == jobId, ct);
        return (attempt is null ? null : Evidence(attempt).Remediations?.SingleOrDefault(item => item.RequestId == requestId))
            ?? throw new NotFoundException("Không tìm thấy lịch sử xử lý.");
    }

    public async Task<InstallationTestRemediation> RemediateTestAsync(int jobId, int attemptId, int serialId, int actor,
        InstallationTestRemediationInput input, DateTimeOffset now, CancellationToken ct)
    {
        var reason = input.Reason?.Trim();
        var notes = input.RepairNotes?.Trim();
        if (input.RequestId == Guid.Empty || reason is not { Length: > 0 and <= 2000 } ||
            input.Action is not ("repair" or "replace" or "unresolved") ||
            (input.Action == "repair" ? notes is not { Length: > 0 and <= 2000 } : !string.IsNullOrEmpty(notes)) ||
            (input.Action == "replace") != input.ReplacementSerialId.HasValue ||
            input.ConfirmedDamaged && input.Action != "unresolved")
            throw new ValidationException("Kiểm tra mô tả lỗi, nội dung sửa chữa hoặc serial thay thế.");
        var images = Images(input.Images);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        Require(scope, false, scope.Job.Revision);
        var attempt = (await TestAttempts.FromSqlInterpolated($"""
            SELECT *, xmin FROM installation_test_attempts
            WHERE "Id" = {attemptId} AND "InstallationJobId" = {jobId} FOR UPDATE
            """).ToArrayAsync(ct)).SingleOrDefault();
        if (attempt is null || attempt.State != InstallationTestState.Synchronized)
            throw new ConflictException("Chỉ xử lý cảm biến từ kết quả đã đồng bộ.");
        var evidence = Evidence(attempt);
        var history = evidence.Remediations ?? [];
        var previous = history.SingleOrDefault(item => item.RequestId == input.RequestId);
        if (previous is not null)
        {
            if (previous.ActorId != actor || previous.SerialId != serialId || previous.Action != input.Action ||
                previous.Reason != reason || previous.RepairNotes != notes || previous.ReplacementSerialId != input.ReplacementSerialId ||
                previous.ConfirmedDamaged != input.ConfirmedDamaged || !previous.Images.SequenceEqual(images))
                throw new ConflictException("Yêu cầu xử lý trùng mã nhưng khác nội dung.");
            return previous;
        }
        Require(scope, false, input.ExpectedRevision);
        await RequireInstallationAsync(jobId, ct);
        var trip = await LatestTripAsync(jobId, ct);
        if (!IsFromTrip(attempt, trip) || await TestAttempts.AnyAsync(row => row.InstallationJobId == jobId && row.Number > attempt.Number, ct) ||
            history.Any(item => item.SerialId == serialId && (item.Action != "unresolved" || item.ConfirmedDamaged ||
                input.Action == "unresolved" && !input.ConfirmedDamaged)))
            throw new ConflictException("Cảm biến đã được xử lý hoặc lần kiểm thử không còn là lần mới nhất.");
        var snapshot = Read<InstallationTestSnapshot>(attempt.SnapshotJson);
        var version = snapshot.Configurations.SingleOrDefault(version => version.Configuration.Sensors.Any(sensor => sensor.SerialId == serialId));
        var target = version?.Configuration.Sensors.Single(sensor => sensor.SerialId == serialId);
        if (version is null || target is null || evidence.Results?.Any(result => result.Target.SetupId == target.SetupId &&
                result.Status is not (InstallationTestSensorStatus.Passed or InstallationTestSensorStatus.WaitingForData)) != true ||
            !await Setups.AnyAsync(setup => setup.Id == target.SetupId && setup.StockSerialId == serialId && setup.ReleasedAt == null, ct))
            throw new ConflictException("Cảm biến chưa có kết quả cần xử lý hoặc vị trí lắp đặt đã thay đổi.");
        var replacement = input.Action == "replace" || input.ConfirmedDamaged
            ? await ApplyFaultAsync(scope, serialId, actor, input.ReplacementSerialId, reason, images, now, ct) : null;
        var entry = new InstallationTestRemediation(input.RequestId, serialId, target.Serial, input.Action, reason, notes,
            actor, TestTimestamp(now), version.Id, version.Hash, input.ReplacementSerialId, replacement, images, input.ConfirmedDamaged);
        attempt.ResultsJson = Write(evidence with { Remediations = [.. history, entry] });
        scope.Job.Revision++;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return entry;
    }

    private bool AllowsSample(int? jobId) => environment.AllowsSampleJob(groundSettings, jobId);
    private bool AllowsSamplePayment(int jobId, bool inventory) =>
        environment.AllowsSampleJob(groundSettings, jobId, payment: true, inventory: inventory);

    // Once wiring has started, never fall back to issued stock to hide a stale or invalid configuration.
    private async Task<bool> CanUseInventoryAsync(int jobId, InstallationTrip trip, CancellationToken ct) =>
        environment.AllowsInventorySample(groundSettings, jobId) &&
        Draft(trip.ReportDraftJson)?.Report.Wiring is not { Length: > 0 } &&
        !await Configurations.AnyAsync(c => c.JobId == jobId && c.ServicePlanId == null, ct);

    private bool CanCreateSample(Scope scope) => AllowsSample(scope.Job.Id) && scope.Technician &&
        scope.Job.Status == InstallationJobStatus.IN_PROGRESS && scope.Crop is null && scope.Expansion is null &&
        scope.Request.RentalSupplementId is null;

    public Task<InstallationTestView> CreateSampleAsync(int jobId, int actor, PrepareInstallationTest input,
        DateTimeOffset now, CancellationToken ct) => PrepareTestCoreAsync(jobId, actor, input, now, true, ct);

    public Task<InstallationTestView> PrepareTestAsync(int jobId, int actor, PrepareInstallationTest input,
        DateTimeOffset now, CancellationToken ct) => PrepareTestCoreAsync(jobId, actor, input, now, false, ct);

    private async Task<InstallationTestView> PrepareTestCoreAsync(int jobId, int actor, PrepareInstallationTest input,
        DateTimeOffset now, bool sample, CancellationToken ct)
    {
        if (sample && !AllowsSample(jobId)) throw AccessDeniedException.OutsideScope();
        if (input.ExecutionId == Guid.Empty) throw new ConflictException("Thiếu định danh lần kiểm thử.");
        now = TestTimestamp(now);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        Require(scope, false, input.ExpectedRevision);
        if (sample && !CanCreateSample(scope)) throw AccessDeniedException.OutsideScope();
        var previous = await TestAttempts.Where(x => x.InstallationJobId == jobId)
            .OrderByDescending(x => x.Number).ToArrayAsync(ct);
        var duplicate = previous.FirstOrDefault(x => x.ExecutionId == input.ExecutionId);
        if (duplicate is not null)
        {
            if (sample != (duplicate.State == InstallationTestState.Simulated))
                throw new ConflictException("Mã lần kiểm thử đã được sử dụng.");
            return TestView(duplicate);
        }
        await RequireInstallationAsync(jobId, ct);
        var trip = await LatestTripAsync(jobId, ct);
        if (scope.Job.Status != InstallationJobStatus.IN_PROGRESS ||
            scope.Expansion is not null || scope.Request.RentalSupplementId is not null ||
            previous.Any(x => x.State is InstallationTestState.Prepared or InstallationTestState.Flying or InstallationTestState.Syncing) ||
            previous.FirstOrDefault() is { State: InstallationTestState.RetryAvailable } latest && IsFromTrip(latest, trip))
            throw new ConflictException("Chưa đủ điều kiện chuẩn bị lần kiểm thử toàn Farm mới.");
        var layout = await LayoutAsync(scope, ct);
        if (layout.Survey is not null)
            layout = WithActualGeometry(layout, Draft(trip.ReportDraftJson)?.Geometry ?? (await LatestSnapshotAsync(jobId, ct))?.ActualGeometry);
        if (sample && await CanUseInventoryAsync(jobId, trip, ct))
        {
            var result = await InventorySampleAsync(scope, layout, trip, previous.FirstOrDefault(), input.ExecutionId, now, ct);
            await tx.CommitAsync(ct);
            return result;
        }
        var assets = await ConnectionAssetsAsync(scope, layout, now, ct);
        var gateways = assets.Where(x => x.View.Kind == "UAV_GATEWAY").ToArray();
        if (gateways.Length != 1 || gateways[0].Setup.GatewayId is not int gatewayId)
            throw new ConflictException("Cần một UAV Gateway đã xác nhận cho toàn bộ phạm vi kiểm thử.");
        int? sampleUav = null;
        if (sample)
        {
            if (await OpenGround.AnyAsync(x => (x.JobId == jobId || x.GatewayId == gatewayId) && x.ExpiresAt > now, ct))
                throw new ConflictException("Chờ phiên kiểm thử mặt đất kết thúc trước khi tạo dữ liệu mẫu.");
            if (previous.FirstOrDefault() is { } last && IsFromTrip(last, trip))
            {
                if (last.State != InstallationTestState.Simulated)
                    throw new ConflictException("Đã có lượt kiểm thử thật trong chuyến này.");
                if (await SampleMatchesAsync(last, trip, ct)) return TestView(last);
            }
            var devices = await DevicesAsync(scope, layout, ct);
            var uavs = devices.Where(d => d.ZoneId is null && d.DeploymentRole == "UAV" && d.LineId.HasValue).ToArray();
            if (uavs.Length == 1 && layout.Lines.Any(l => l.Id == uavs[0].LineId && l.DeploymentRole == "UAV" && l.Quantity == 1))
                sampleUav = uavs[0].SerialId;
        }
        else if (!await db.Gateways.AnyAsync(g => g.Id == gatewayId && g.Uav != null && g.Uav.IsActive, ct) ||
            CanLinkFarm(scope, layout) && gateways[0].View.MountedOnUavSerialId is null)
            throw new ConflictException("Phải ghép Raspberry Pi với UAV đang hoạt động trước khi kiểm thử bay.");
        var competing = await TestAttempts.FromSqlInterpolated($"""
            SELECT *, xmin FROM installation_test_attempts
            WHERE ("SnapshotJson"->>'gatewayId')::int = {gatewayId}
              AND "State" IN ('Prepared', 'Flying', 'Syncing')
            """).AsNoTracking().AnyAsync(ct);
        if (competing || await FlightReservation.Active(db, now).AnyAsync(x => x.GatewayId == gatewayId, ct))
            throw new ConflictException("UAV Gateway đang được giữ cho một lượt bay khác.");
        // A saved wiring plan is enough to preview readings. Flight checks still use DeviceConfigurationRows.
        var source = sample ? SampleConfigurations().Include(x => x.Registration).ThenInclude(r => r.SensorGateway)
            : DeviceConfigurationRows(gatewayId);
        var rows = await source.Where(x => x.JobId == jobId && x.Registration.UavGatewayId == gatewayId)
            .OrderBy(x => x.Id).ToArrayAsync(ct);
        var configurations = new List<FieldConfigurationVersion>();
        var channels = new List<InstallationTestChannel>();
        foreach (var row in rows)
        {
            var version = ConfigurationView(row);
            if (sample)
            {
                var cluster = version.Configuration;
                if (!cluster.WiringValidated || cluster.FarmId != scope.Request.FarmId ||
                    !layout.Zones.Any(z => z.Id == cluster.ZoneId) ||
                    !assets.Any(a => a.Setup.Id == row.SensorGatewaySetupId && a.View.Kind == "SENSOR_GATEWAY" &&
                        a.View.SerialId == cluster.SensorGatewaySerialId && a.View.ZoneId == cluster.ZoneId) ||
                    cluster.Sensors.Any(s => !assets.Any(a => a.Setup.Id == s.SetupId && a.View.SerialId == s.SerialId &&
                        a.View.Kind == "SENSOR" && a.View.ZoneId == cluster.ZoneId)))
                    throw new ConflictException("Cấu hình cảm biến không còn khớp thiết bị và khu vực đã lưu.");
            }
            else if ((version.Configuration.MountedUavId is null || row.UavGatewayAcknowledgedAt is null ||
                ((scope.Crop is not null || version.Configuration.SetupSensors is null) && row.SensorGatewayAcknowledgedAt is null)) ||
                !version.Configuration.WiringValidated || !await ConfigurationCurrentAsync(row, now, ct))
                throw new ConflictException("Cần cấu hình hợp lệ và Raspberry Pi xác nhận đúng phiên bản trước khi bay.");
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
                        sample ? channel.MeasurementCode == "air_temperature" ? "°C" : "%" :
                            channel.MeasurementCode == "soil_moisture" ? null : bound.Unit,
                        assets.FirstOrDefault(asset => asset.Setup.Id == sensor.SetupId)?.View.Name,
                        sample ? row.Registration.SensorGateway.Name : null));
                }
            }
        }
        var included = configurations.SelectMany(x => x.Configuration.Sensors).Select(x => x.SetupId)
            .Concat(rows.Select(x => x.SensorGatewaySetupId)).ToHashSet();
        var required = layout.Lines.Where(line => line.DeploymentRole is "SENSOR" or "SENSOR_GATEWAY" || line.Measurements.Length > 0).ToArray();
        var counts = required.Select(line => (line.Quantity, TrueCount: assets.Count(asset => included.Contains(asset.Setup.Id) &&
            asset.Setup.StockSerial.LineKey == line.Id && asset.Setup.ZoneId == line.ZoneId))).ToArray();
        var partial = counts.Any(line => line.TrueCount < line.Quantity) ||
            layout.Zones.Any(zone => configurations.All(config => config.Configuration.ZoneId != zone.Id));
        if (channels.Count == 0 || channels.Select(x => x.Id).Distinct().Count() != channels.Count ||
            included.Any(id => assets.All(asset => asset.Setup.Id != id)) || counts.Any(line => line.TrueCount > line.Quantity) ||
            (sample || scope.Crop is not null) && partial)
            throw new ConflictException(sample ? "Cần xác nhận đủ vị trí và đấu nối tất cả cảm biến và bộ thu đã cấp cho từng Zone." :
                "Cần phạm vi kiểm thử hợp lệ, kết nối và ACK trước khi bay.");
        var savedWiring = Draft(trip.ReportDraftJson)?.Report.Wiring;
        if (scope.Crop is null && configurations.Any(c => c.Configuration.SetupSensors is not null) &&
            savedWiring is not { Length: > 0 })
            throw new ConflictException("Chưa xác nhận đấu nối thiết bị tại khu vực lắp đặt.");
        if (savedWiring is { } wiring && scope.Crop is null)
        {
            if (!sample && layout.Survey is not null && (assets.All(a => a.View.Kind != "UAV") || gateways[0].View.MountedOnUavSerialId is null ||
                layout.Lines.Where(l => l.ZoneId == null).Any(l => assets.Count(a => a.Setup.StockSerial.LineKey == l.Id) != l.Quantity)))
                throw new ConflictException("Xác nhận đủ thiết bị cấp Farm và kiểm tra liên kết UAV với Raspberry Pi.");
            if (partial || configurations.Any(c => (!sample && c.Configuration.SetupSensors is null) || !AutomaticWiring.Matches(c.Configuration, wiring)) ||
                configurations.Sum(c => c.Configuration.Sensors.Length) != wiring.Length)
                throw new ConflictException("Cần xác nhận đủ vị trí và cấu hình đúng đấu nối hiện tại trước khi bay.");
            if (!sample && !await db.Set<GatewayCredential>().AnyAsync(c => c.GatewayId == gatewayId && c.IsActive && c.RevokedAt == null, ct))
                throw new ConflictException("Raspberry Pi thiếu credential hoạt động. Liên hệ quản trị viên.");
        }
        var attempt = new InstallationTestAttempt
        {
            InstallationJobId = jobId, FarmId = scope.Request.FarmId, TechnicianId = actor,
            Number = (previous.FirstOrDefault()?.Number ?? 0) + 1, ExecutionId = input.ExecutionId, PreparedAt = now,
            SnapshotJson = Write(new InstallationTestSnapshot(gatewayId, scope.Request.Farm.Name, layout.Zones, [.. configurations], [.. channels], partial, sampleUav)),
            ResultsJson = Write(new TestEvidence([], TripId: trip.Id))
        };
        if (sample) attempt.State = InstallationTestState.Simulated;
        db.Add(attempt);
        await db.SaveChangesAsync(ct);
        if (sample)
        {
            var snapshot = Read<InstallationTestSnapshot>(attempt.SnapshotJson);
            var versions = snapshot.Configurations.ToDictionary(v => v.Id);
            var records = snapshot.Channels.Select(c => new InstallationTestRecord(
                $"sample-{attempt.Id}-{c.Id}", c.ConfigurationId, versions[c.ConfigurationId].Hash, c.SerialId,
                c.Code, $"sample-{attempt.Id}-{c.SerialId}", SampleValue(c.Measurement), now)).ToArray();
            var results = EvaluateReadings(attempt.Id, snapshot, records, versions.Keys.ToHashSet(), now, now);
            if (results.Length == 0 || results.Any(r => r.Status != InstallationTestSensorStatus.Passed))
                throw new ConflictException("Dữ liệu mẫu không đủ kênh cho cấu hình đã lưu.");
            attempt.ResultsJson = Write(new TestEvidence(records, results, TripId: trip.Id));
            await db.SaveChangesAsync(ct);
        }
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
                var trip = await LatestTripAsync(jobId, ct);
                if (!IsFromTrip(attempt, trip) || trip.InstallationCompletedAt is not null ||
                    await TestAttempts.AnyAsync(row => row.InstallationJobId == jobId && row.Number > attempt.Number, ct)) return false;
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

    private Task<InstallationTestAttempt?> LatestTestAsync(int jobId, CancellationToken ct) =>
        TestAttempts.AsNoTracking().Where(attempt => attempt.InstallationJobId == jobId)
            .OrderByDescending(attempt => attempt.Number).FirstOrDefaultAsync(ct);

    private async Task<bool> TestPermitsCompletionAsync(InstallationTestAttempt? attempt, DateTimeOffset now, CancellationToken ct,
        bool requireOpenInstallation = true)
    {
        if (attempt is null) return true;
        var evidence = Evidence(attempt);
        if (attempt.State is not (InstallationTestState.Synchronized or InstallationTestState.Simulated) || evidence.Remediations is { Length: > 0 } ||
            evidence.Results is not { Length: > 0 } results || results.Any(result => result.Status != InstallationTestSensorStatus.Passed))
            return false;
        if (!IsFromTrip(attempt, await LatestTripAsync(attempt.InstallationJobId!.Value, ct))) return false;
        var snapshot = Read<InstallationTestSnapshot>(attempt.SnapshotJson);
        return !snapshot.IsPartial && await TestSnapshotCurrentAsync(attempt, snapshot, snapshot.GatewayId, now, ct, requireOpenInstallation);
    }

    public async Task<InstallationTestDeviceResponse> TestDeviceEventAsync(int gatewayId, int attemptId,
        InstallationTestDeviceEvent input, TimeSpan timeout, DateTimeOffset now, CancellationToken ct)
    {
        now = TestTimestamp(now);
        InstallationTestAttempt? changed = null;
        string[] receiptKeys = [];
        var applied = await new InstallationTestAttemptStore(db).TransitionVerifiedAsync(attemptId, async (attempt, lifecycle) =>
        {
            var snapshot = Read<InstallationTestSnapshot>(attempt.SnapshotJson);
            if (attempt.State == InstallationTestState.Simulated || snapshot.GatewayId != gatewayId || attempt.ExecutionId != input.ExecutionId)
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
                var verified = new HashSet<int>();
                foreach (var version in snapshot.Configurations)
                    if (await AppliedForTestAsync(version, gatewayId, now, ct)) verified.Add(version.Id);
                attempt.ResultsJson = Write(evidence with { Results = EvaluateReadings(attempt.Id, snapshot,
                    receipts.Values, verified, lifecycle.FlightStartedAt!.Value, lifecycle.FlightEndedAt) });
            }
            return true;
        }, ct);
        if (!applied) throw new ConflictException("Sự kiện kiểm thử không khớp cấu hình, yêu cầu đồng bộ, biên nhận hoặc thời hạn hiện tại.");
        return new(TestView(changed!), receiptKeys);
    }

    private static InstallationTestSensorResult[] EvaluateReadings(int attemptId, InstallationTestSnapshot snapshot,
        IEnumerable<InstallationTestRecord> records, HashSet<int> verified, DateTimeOffset start, DateTimeOffset? end)
    {
        var channelIds = snapshot.Channels.ToDictionary(channel => (channel.ConfigurationId, channel.SerialId, channel.Code));
        var targets = snapshot.Configurations.SelectMany(version => version.Configuration.Sensors.Select(sensor =>
            new InstallationTestSensorTarget(sensor.SetupId, sensor.Serial, version.Configuration.ZoneId, version.Configuration.SensorGatewaySerialId,
                sensor.Channels.Select(channel => new InstallationTestMeasurement(
                    channelIds[(version.Id, sensor.SerialId, channel.ChannelCode)].Id, channel.MeasurementCode)).ToArray()))).ToArray();
        var observations = records.Select(record => new InstallationTestObservation(attemptId,
            channelIds[(record.ConfigurationId, record.SerialId, record.ChannelCode)].Id, record.SampleKey, record.Value,
            record.MeasuredAt, verified.Contains(record.ConfigurationId)));
        return InstallationTestEvaluation.Evaluate(attemptId, start, end, true, targets, observations);
    }

    private async Task<bool> AppliedForTestAsync(FieldConfigurationVersion version, int gatewayId, DateTimeOffset now, CancellationToken ct)
    {
        var cluster = await Configurations.AsNoTracking().Include(x => x.Registration)
            .SingleOrDefaultAsync(x => x.Id == version.Id && x.JobId == version.JobId && x.Version == version.Version && x.PayloadHash == version.Hash &&
                x.SupersededAt == null && x.HardwareInvalidatedAt == null && x.Registration.UavGatewayId == gatewayId &&
                x.Registration.RevokedAt == null && x.UavGatewayAcknowledgedAt != null, ct);
        if (cluster is null) return false;
        var direct = cluster.SensorGatewayAcknowledgedAt.HasValue;
        if (version.Configuration.SetupSensors is not { } desired) return direct;
        // Only ordinary MF01 installations can use the authenticated Pi receipt instead of direct ESP ACK.
        if (!direct && (desired.Length == 0 || cluster.ServicePlanId != null || cluster.JobId == null ||
            !version.Configuration.WiringValidated || version.Configuration.MountedUavId is null ||
            !await db.InstallationJobs.AnyAsync(j => j.Id == cluster.JobId &&
                j.TechnicianId == cluster.SavedByUserId && j.InstallationRequest.CropConversionEstimateId == null &&
                j.InstallationRequest.RentalSupplementId == null, ct) ||
            !await db.Set<GatewayCredential>().AnyAsync(c => c.GatewayId == gatewayId && c.IsActive && c.RevokedAt == null, ct)))
            return false;
        var head = await db.Set<SensorConfigurationRevision>().AsNoTracking()
            .Where(r => r.JobId == cluster.JobId && r.SensorGatewaySetupId == cluster.SensorGatewaySetupId)
            .OrderByDescending(r => r.Version).FirstOrDefaultAsync(ct);
        if (head is null || head.SavedAt < cluster.SavedAt || !await ProvisioningCurrentAsync(head, gatewayId, now, ct)) return false;
        var payload = Read<DynamicSensorPayload>(head.PayloadJson);
        if (!AutomaticWiring.SameIntent(desired, payload)) return false;
        if (!direct)
        {
            var report = await InstalledReportAsync(cluster.Registration.SensorGatewayId, ct);
            if (report is null || report.DemoMode || report.BoardType != "ESP8266" ||
                report.BoardType != payload.BoardType || report.FirmwareVersion != payload.FirmwareVersion ||
                report.ManifestHash != payload.ManifestHash || payload.MeasurementSchemaVersion != 2 ||
                payload.SensorNodeCode != version.Configuration.NodeCode || payload.ZoneId != version.Configuration.ZoneId ||
                payload.FarmId != version.Configuration.FarmId || payload.SensorGatewayId != cluster.Registration.SensorGatewayId ||
                payload.SensorNodeId != cluster.Registration.SensorNodeId || payload.SensorNodeId != head.SensorNodeId ||
                payload.Sensors.Length != version.Configuration.Sensors.Length ||
                DynamicSensorRules.Hash(DynamicSensorRules.Canonical(System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(head.PayloadJson))) != head.PayloadHash)
                return false;
        }
        var latest = await db.Set<SensorProvisioningReceipt>().AsNoTracking()
            .Where(r => r.ConfigurationId == head.Id).OrderByDescending(r => r.Id).FirstOrDefaultAsync(ct);
        return MatchesAppliedReceipt(latest, head, gatewayId, cluster.Registration.SensorGatewayId);
    }

    private static bool MatchesAppliedReceipt(SensorProvisioningReceipt? receipt, SensorConfigurationRevision revision,
        int piId, int sensorGatewayId) =>
        receipt is { Status: "APPLIED" } && receipt.ConfigurationId == revision.Id &&
        receipt.GatewayId == piId && receipt.SensorGatewayId == sensorGatewayId &&
        receipt.SensorNodeId == revision.SensorNodeId && receipt.Version == revision.Version &&
        receipt.PayloadHash == revision.PayloadHash;

    private async Task<bool> TestSnapshotCurrentAsync(InstallationTestAttempt attempt, InstallationTestSnapshot snapshot,
        int gatewayId, DateTimeOffset now, CancellationToken ct, bool requireOpenInstallation = true)
    {
        var sample = attempt.State == InstallationTestState.Simulated;
        if (snapshot.SampleDevices is { } devices)
            return sample && attempt.InstallationJobId is int jobId && attempt.ServicePlanId is null &&
                devices.Length > 0 && !snapshot.IsPartial && snapshot.Configurations.Length == 0 &&
                await LatestTripAsync(jobId, ct) is { } currentTrip && IsFromTrip(attempt, currentTrip) &&
                await CanUseInventoryAsync(jobId, currentTrip, ct) &&
                await db.InstallationJobs.AnyAsync(j => j.Id == jobId && j.TechnicianId == attempt.TechnicianId &&
                    j.InstallationRequest.FarmId == attempt.FarmId, ct) &&
                (await SampleInventoryAsync(jobId, ct)).SequenceEqual(devices);
        if (sample && (snapshot.Configurations.Length == 0 || !AllowsSample(attempt.InstallationJobId) || attempt.ServicePlanId != null || snapshot.SampleUavSerialId is null))
            return false;
        var sampleReviewJobId = sample && !requireOpenInstallation ? attempt.InstallationJobId : null;
        var rows = await DeviceConfigurationRows(gatewayId, requireOpenInstallation, sampleReviewJobId).Where(row => row.JobId == attempt.InstallationJobId && row.ServicePlanId == attempt.ServicePlanId &&
            row.Registration.UavGatewayId == gatewayId).AsNoTracking().ToArrayAsync(ct);
        if (attempt.ServicePlanId != null && !await db.ServicePlans.AnyAsync(p => p.Id == attempt.ServicePlanId && p.Job.TechnicianId == attempt.TechnicianId, ct)) return false;
        if (rows.Length != snapshot.Configurations.Length ||
            await db.InstallationJobs.AnyAsync(job => job.Id == attempt.InstallationJobId && job.TechnicianId != attempt.TechnicianId, ct))
            return false;
        foreach (var row in rows)
            if (!sample && (ConfigurationView(row).Configuration.MountedUavId is null || row.UavGatewayAcknowledgedAt is null) ||
                (attempt.State == InstallationTestState.Synchronized && !await AppliedForTestAsync(ConfigurationView(row), gatewayId, now, ct)) ||
                !snapshot.Configurations.Any(version => version.Id == row.Id && version.Hash == row.PayloadHash) ||
                !await ConfigurationCurrentAsync(row, now, ct, sampleReviewJobId)) return false;
        return true;
    }

    private IQueryable<InstallationGatewayConfiguration> SampleConfigurations() =>
        Configurations.AsNoTracking().Where(x => x.ServicePlanId == null && x.SupersededAt == null &&
            x.HardwareInvalidatedAt == null && x.Registration.RevokedAt == null &&
            x.SensorGatewaySetup.ReleasedAt == null && x.UavGatewaySetup.ReleasedAt == null);

    // Preview eligibility only. Never substitute this check for flight or report readiness.
    private async Task<bool> SampleMatchesAsync(InstallationTestAttempt attempt, InstallationTrip trip, CancellationToken ct)
    {
        if (attempt.State != InstallationTestState.Simulated || !AllowsSample(attempt.InstallationJobId) ||
            !IsFromTrip(attempt, trip) || Evidence(attempt).Results is not { Length: > 0 } results ||
            results.Any(r => r.Status != InstallationTestSensorStatus.Passed)) return false;
        var snapshot = Read<InstallationTestSnapshot>(attempt.SnapshotJson);
        if (snapshot.SampleDevices is not null)
            return await TestSnapshotCurrentAsync(attempt, snapshot, snapshot.GatewayId, clock.GetUtcNow(), ct);
        var wiring = Draft(trip.ReportDraftJson)?.Report.Wiring;
        if (snapshot.IsPartial || snapshot.Configurations.Length == 0 ||
            wiring != null && (snapshot.Configurations.Sum(c => c.Configuration.Sensors.Length) != wiring.Length ||
                snapshot.Configurations.Any(c => !AutomaticWiring.Matches(c.Configuration, wiring)))) return false;
        var current = await SampleConfigurations().Where(x => x.JobId == attempt.InstallationJobId &&
            x.Registration.UavGatewayId == snapshot.GatewayId)
            .ToDictionaryAsync(x => x.Id, x => x.PayloadHash, ct);
        return current.Count == snapshot.Configurations.Length &&
            snapshot.Configurations.All(c => current.TryGetValue(c.Id, out var hash) && hash == c.Hash);
    }

    internal static InstallationTestView TestView(InstallationTestAttempt attempt)
    {
        var requests = Read<InstallationTestSyncRequest[]>(attempt.SyncHistoryJson);
        var evidence = Evidence(attempt);
        return new(attempt.Id, attempt.Number, attempt.ExecutionId, attempt.State, attempt.PreparedAt,
            attempt.FlightStartedAt, attempt.FlightEndedAt, attempt.SyncDeadlineAt, Math.Max(0, requests.Length - 1),
            Read<InstallationTestSnapshot>(attempt.SnapshotJson), requests,
            evidence.Receipts.Select(record => record.SerialId).Distinct().Count(), evidence.Results);
    }
}
