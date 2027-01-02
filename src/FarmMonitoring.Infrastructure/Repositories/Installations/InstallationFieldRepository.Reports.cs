using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    internal sealed record ReportSnapshot(FieldZone[] Zones, FieldRequirement[] Requirements, FieldDevice[] Devices, FieldFaultView[] Faults,
        BoundaryPolygon? FarmBoundary = null, InstallationGeometry? ActualGeometry = null, InstallationSurveyGeometry? SurveyGeometry = null,
        int GeometryVersion = 0, SurveyVerificationView? Verification = null, InstallationTestView[]? Tests = null,
        int? BasisTestId = null, string? FarmName = null, FieldTripView? Trip = null, CropFieldAction[]? CropActions = null,
        FieldShortage[]? Shortages = null, FieldWiring[]? Wiring = null,
        InstallationTripPlan? ReturnPlan = null, string? ReturnCondition = null, string? ReturnReason = null);

    private static bool Complete(Layout layout, FieldDevice[] devices, InstallationGeometry? actual) => (layout.Lines.Length != 0 || layout.Crop is not null) &&
        (layout.Survey is null || actual?.CompleteFor(layout.Zones.Select(x => x.Id)) == true) &&
        layout.Lines.All(line => devices.Count(x => x.LineId == line.Id && x.ZoneId == line.ZoneId &&
            x.TypeId == line.TypeId && x.Passed) == line.Quantity &&
            devices.Count(x => x.LineId == line.Id) == line.Quantity);

    private static FieldReportView ReportView(InstallationReport report) => new(report.Id, report.FieldTripId!.Value, report.Revision,
        report.FieldComplete!.Value, report.Notes, report.Issues, report.ProposedReturnVisitAt,
        report.Approved switch { true => Approved, false => Returned, _ => Pending }, report.ReviewNote, report.CreatedAt,
        report.TechnicianId, report.ReviewedAt);

    public async Task<EvidenceImageData[]> ArrivalImagesAsync(int jobId, int tripId, int actor, CancellationToken ct)
    {
        await ScopeAsync(jobId, actor, false, ct);
        var trip = await Trips.AsNoTracking().Where(x => x.JobId == jobId && x.Id == tripId)
            .Select(x => new { x.ArrivalImagesJson }).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy chuyến công tác của nhiệm vụ.");
        return trip.ArrivalImagesJson is { } json ? Read<EvidenceImageData[]>(json) : [];
    }

    public async Task<FieldReportDetail> ReportAsync(int jobId, int reportId, int actor, CancellationToken ct)
    {
        await ScopeAsync(jobId, actor, false, ct);
        var row = await db.InstallationReports.AsNoTracking().Include(x => x.Images)
            .SingleOrDefaultAsync(x => x.Id == reportId && x.JobId == jobId && x.FieldTripId != null, ct)
            ?? throw new NotFoundException("Không tìm thấy báo cáo của nhiệm vụ.");
        var trip = await Trips.AsNoTracking().SingleAsync(x => x.Id == row.FieldTripId, ct);
        var snapshot = Read<ReportSnapshot>(row.FieldSnapshotJson!);
        return new(ReportView(row), snapshot.Trip ?? TripView(trip), snapshot.Zones, snapshot.Requirements, snapshot.Devices, snapshot.Faults,
            EvidenceImages.Encode(row.Images).ToArray(),
            trip.ArrivalImagesJson is { } json ? Read<EvidenceImageData[]>(json) : [], snapshot.FarmBoundary,
            snapshot.ActualGeometry, snapshot.SurveyGeometry, snapshot.Verification, snapshot.Tests, snapshot.BasisTestId,
            snapshot.FarmName, snapshot.CropActions, snapshot.Shortages, snapshot.Wiring);
    }

    // Checkout only needs the basis of the approved report, never its images or observation history.
    private sealed record SampleSource(InstallationSampleDevice[]? SampleDevices);
    private sealed record ReportTestState(int Id, InstallationTestState State, SampleSource? Snapshot);
    private sealed record ReportBasis(int? BasisTestId, ReportTestState[]? Tests);

    internal static bool HasInventorySampleBasis(string? json) =>
        json is not null && Read<ReportBasis>(json) is { BasisTestId: int id, Tests: { } tests } &&
        tests.Any(test => test.Id == id && test.Snapshot?.SampleDevices != null);

    internal static bool HasSampleBasis(string? json) =>
        json is not null && Read<ReportBasis>(json) is { BasisTestId: int id, Tests: { } tests } &&
        tests.Any(test => test.Id == id && test.State == InstallationTestState.Simulated);

    private async Task<(string? Reason, string? WorkArea)> ReportBlockAsync(Layout layout, FieldDevice[] devices,
        InstallationGeometry? actual, SurveyVerificationView? verification, InstallationTestAttempt? attempt,
        DateTimeOffset now, CancellationToken ct, bool review = false, CropFieldAction[]? cropActions = null)
    {
        if (layout.Crop is { } crop)
        {
            if (await CropConversionInstallation.HasSharedGatewayAsync(db, crop.Conversion.ZoneId,
                CropConversionInstallation.AffectedSetups(crop.Plan.Items), now, ct))
                return (CropConversionInstallation.SharedGatewayConflict, "devices");
            if (CropRequirements(crop).Any(x => cropActions?.Any(action => action.SetupId == x.SetupId) != true))
                return ("Xác nhận kết quả tháo, thay thế hoặc di chuyển từng thiết bị trong báo cáo.", "devices");
            if (!await CropConfigurationReadyAsync(crop, devices, cropActions, ct))
                return ("Cần cấu hình đúng phiên bản và ACK của Gateway cho thiết bị thuộc công tác.", "connections");
            if ((crop.Plan.Input.ConfigureZone || devices.Any(x => x.LineId.HasValue && x.Measurements.Length > 0 && x.DeploymentRole == "SENSOR")) &&
                (attempt is null || !await TestPermitsCompletionAsync(attempt, now, ct, requireOpenInstallation: !review)))
                return ("Cần kết quả đồng bộ dữ liệu cảm biến hợp lệ từ lần kiểm thử công tác.", "tests");
            var testedDevices = ReportDevices(devices, attempt is null ? null : TestView(attempt));
            if (!Complete(layout, testedDevices, actual))
                return ("Thiết bị chưa đủ hoặc chưa đạt kiểm tra tại chỗ.", "devices");
            return (null, null);
        }
        if (IsInventorySample(attempt))
        {
            var snapshot = Read<InstallationTestSnapshot>(attempt!.SnapshotJson);
            if (!MatchesPlan(layout, snapshot.SampleDevices!) ||
                !await TestPermitsCompletionAsync(attempt, now, ct, requireOpenInstallation: !review))
                return ("Dữ liệu mẫu đã mất hiệu lực. Kiểm tra thiết bị đã cấp phát và tạo lại mẫu trên Development.", "tests");
            return (null, null);
        }
        if (attempt is null && !layout.Lines.Any(line => line.ZoneId is null) &&
            !devices.Any(d => d.DeploymentRole == "SENSOR" && d.DriverCode is not null && d.PositionConfirmed && layout.Survey is not null))
            return Complete(layout, devices, actual) ? (null, null) : ("Thiết bị chưa đủ hoặc chưa đạt kiểm tra tại chỗ.", "devices");
        var sampleUav = attempt?.State == InstallationTestState.Simulated && AllowsSample(attempt.InstallationJobId)
            ? Read<InstallationTestSnapshot>(attempt.SnapshotJson).SampleUavSerialId : null;
        if (layout.Lines.Length == 0 || layout.Survey is not null && actual?.CompleteFor(layout.Zones.Select(zone => zone.Id)) != true ||
            layout.Lines.Any(line => devices.Count(device => device.LineId == line.Id && device.TypeId == line.TypeId &&
                device.ZoneId == line.ZoneId && (device.PositionConfirmed ||
                    line.ZoneId is null && line.DeploymentRole == "UAV" && device.SerialId == sampleUav)) != line.Quantity))
            return ("Xác nhận đủ thiết bị và ranh giới thực tế trong tab Thiết bị.", "devices");
        if (layout.Checks?.Any(check => check.Required && verification?.Results.Any(result => result.Id == check.Id) != true) == true)
            return ("Hoàn tất các mục xác minh bắt buộc trong tab Thiết bị.", "devices");
        if (!await TestPermitsCompletionAsync(attempt, now, ct, requireOpenInstallation: !review) || attempt is null)
            return ("Cần lần kiểm thử toàn Farm mới nhất đạt đầy đủ trên cấu hình hiện tại. Kiểm tra vị trí, đấu nối và ACK, rồi mở tab Kiểm thử.", "tests");
        return (null, null);
    }

    private async Task<FieldDevice[]> EvaluateFieldResultsAsync(FieldDevice[] devices, InstallationTestAttempt? attempt, CancellationToken ct)
    {
        if (attempt is null) return devices;
        if (attempt.State == InstallationTestState.Simulated && AllowsSample(attempt.InstallationJobId))
            return ReportDevices(devices, TestView(attempt));
        if (attempt.State != InstallationTestState.Synchronized)
            return devices.Select(d => d with { Passed = false }).ToArray();
        var basis = TestView(attempt);
        if (basis.Snapshot.Configurations is not { Length: > 0 } configurations)
            return devices.Select(d => d with { Passed = false }).ToArray();
        var active = new HashSet<int>();
        var now = clock.GetUtcNow();
        foreach (var version in configurations)
            if (await AppliedForTestAsync(version, basis.Snapshot.GatewayId, now, ct))
                active.Add(version.Id);
        var available = configurations.Where(c => active.Contains(c.Id)).ToArray();
        var measured = ReportDevices(devices, basis);
        var rework = (basis.Remediations ?? []).Where(r => r.Action != "unresolved" || r.ConfirmedDamaged)
            .Select(r => r.SerialId).ToHashSet();
        return measured.Select(device =>
        {
            var pass = device.PositionConfirmed && !rework.Contains(device.SerialId) && (device.DeploymentRole switch
            {
                "SENSOR" => device.Passed && available.Any(c => c.Configuration.Sensors.Any(s => s.SetupId == device.SetupId)),
                "SENSOR_GATEWAY" => available.Any(c => c.Configuration.SensorGatewaySerialId == device.SerialId &&
                    device.ConfirmedAt <= c.SavedAt),
                "UAV_GATEWAY" => available.Any(c => c.Configuration.UavGatewaySerialId == device.SerialId && device.ConfirmedAt <= c.SavedAt),
                "UAV" => available.Length != 0 && device.ConfirmedAt <= attempt.PreparedAt,
                _ => device.Passed
            });
            return device with { Passed = pass };
        }).ToArray();
    }

    private static FieldDevice[] ReportDevices(FieldDevice[] devices, InstallationTestView? basis)
    {
        if (basis?.Results is not { } results) return devices;
        var sensors = basis.Snapshot.Configurations.SelectMany(version => version.Configuration.Sensors)
            .ToDictionary(sensor => sensor.SerialId);
        var bySetup = results.ToDictionary(result => result.Target.SetupId);
        var channels = basis.Snapshot.Channels.ToDictionary(channel => channel.Id);
        return devices.Select(device =>
        {
            var setupId = -device.SerialId;
            if (basis.State != InstallationTestState.Simulated || basis.Snapshot.SampleDevices is null)
            {
                if (!sensors.TryGetValue(device.SerialId, out var sensor) ||
                    device.SetupId is int currentSetup && currentSetup != sensor.SetupId ||
                    !device.PositionConfirmed) return device;
                setupId = sensor.SetupId;
            }
            if (!bySetup.TryGetValue(setupId, out var result)) return device;
            var valid = result.Observations.Where(row => row.IsValid).ToArray();
            IEnumerable<InstallationTestObservation> observations = valid;
            if (result.Status == InstallationTestSensorStatus.Passed)
                observations = valid.GroupBy(row => row.SampleKey, StringComparer.Ordinal)
                    .Where(sample => !string.IsNullOrWhiteSpace(sample.Key) &&
                        sample.Select(row => row.ChannelId).Distinct().Count() == result.Target.Measurements.Count)
                    .OrderByDescending(sample => sample.Max(row => row.MeasuredAt)).FirstOrDefault() ?? observations;
            var readings = result.Target.Measurements.Select(measurement =>
            {
                var channel = channels[measurement.ChannelId];
                var reading = observations.Where(row => row.ChannelId == channel.Id)
                    .OrderByDescending(row => row.MeasuredAt).FirstOrDefault();
                return new FieldReading(measurement.MeasurementCode, measurement.MeasurementCode, channel.Unit, channel.Code,
                    reading?.Value, reading?.MeasuredAt);
            }).ToArray();
            return device with { Passed = result.Status == InstallationTestSensorStatus.Passed, Readings = readings,
                Measurements = result.Target.Measurements.Select(item => item.MeasurementCode).ToArray() };
        }).ToArray();
    }

    public async Task SaveReportAsync(int jobId, int actor, FieldReportInput input, bool submit, DateTimeOffset now, CancellationToken ct)
    {
        if (input.Notes?.Length > 4000 || input.Reason?.Length > 4000)
            throw new ValidationException("Ghi chú và nguyên nhân tối đa 4.000 ký tự.");
        var images = Images(input.Images);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if ((input.Wiring is not null || input.RetryAutomaticSetup) && !submit)
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7040501)", ct);
        if (submit || input.Wiring is not null || input.RetryAutomaticSetup) await FlightReservation.LockAsync(db, ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        Require(scope, false, input.ExpectedRevision);
        var job = scope.Job;
        var trip = await LatestTripAsync(jobId, ct);
        if (input.RetryAutomaticSetup)
        {
            if (submit || !scope.Technician || job.Status != InstallationJobStatus.IN_PROGRESS ||
                Draft(trip.ReportDraftJson) is not { Report.Wiring.Length: > 0 } saved)
                throw new ConflictException("Chưa có đấu nối được lưu để chuẩn bị cấu hình.");
            input = saved.Report with { ExpectedRevision = job.Revision, RetryAutomaticSetup = false };
            images = Images(input.Images);
        }
        var revision = await db.InstallationReports.Where(x => x.JobId == jobId).MaxAsync(x => (int?)x.Revision, ct) ?? 0;
        if (trip.InstallationStartedAt is null || (trip.InstallationCompletedAt is not null && job.Status != InstallationJobStatus.REWORK))
            throw new ConflictException("Chưa đến bước lập báo cáo hoặc báo cáo đã gửi.");

        var normalized = input with { Notes = input.Notes?.Trim(), Reason = input.Reason?.Trim(), Images = images, Geometry = null, Verification = null };
        var layout = await LayoutAsync(scope, ct);
        var draft = Draft(trip.ReportDraftJson);
        var latest = await LatestSnapshotAsync(jobId, ct);
        var previous = draft?.Geometry ?? latest?.ActualGeometry;
        if (input.Geometry is not null && job.Status is not (InstallationJobStatus.IN_PROGRESS or InstallationJobStatus.REWORK))
            throw new ConflictException("Chỉ thiết lập ranh giới khi đã bắt đầu lắp đặt hoặc đang chỉnh sửa báo cáo.");
        if (input.Geometry is not null && layout.Survey is null)
            throw new ValidationException("Công tác sử dụng ranh giới đang vận hành.");
        if (submit && input.Geometry is not null)
            throw new ValidationException("Hãy lưu và kiểm tra lại ranh giới thực tế trước khi gửi báo cáo.");
        var actual = input.Geometry is { } geometry && layout.Survey is { } survey
            ? InstallationGeometryValidation.Prepare(geometry, survey, previous, actor, now)
            : previous is not null && layout.Survey is { } source
                ? BoundaryComparison.Refresh(previous, source, now)
                : previous;
        if (submit) actual?.ValidateBoundaryNotes();
        if (scope.Expansion is { } expansion && actual?.Zones.SingleOrDefault()?.Shape.Boundary is { } editedBoundary)
            await ZoneExpansionRepository.ValidateBoundaryAsync(db, expansion, editedBoundary, ct);
        var checks = layout.Checks ?? [];
        var results = SurveyVerification.Merge(checks, draft?.Verification ??
            latest?.Verification?.Results.Where(x => checks.Any(c => c.Id == x.Id && c.Kind != "boundary")).ToArray() ?? [],
            input.Verification, actor, now);
        var verification = checks.Length == 0 ? null : SurveyVerification.View(checks, results, actual, layout.Survey);
        if (layout.Survey is not null) layout = WithActualGeometry(layout, actual);
        ValidateCropActions(layout, normalized.CropActions);
        var wiring = input.Wiring ?? draft?.Report.Wiring ?? latest?.Wiring;
        if (submit && input.Wiring is not null && (input.Wiring.Any(w => w is null) || !input.Wiring.OrderBy(x => x.SensorSerialId)
            .SequenceEqual((draft?.Report.Wiring ?? latest?.Wiring ?? []).OrderBy(x => x.SensorSerialId))))
            throw new ConflictException("Lưu đấu nối và kiểm thử lại trước khi gửi báo cáo.");
        normalized = normalized with { Wiring = wiring };
        var validatedLocalEspBoards = scope.Expansion is null && scope.Crop is null && scope.Request.RentalSupplementId is null;
        if (wiring is not null && (input.Wiring is not null || submit))
        {
            if (wiring.Length > 500 || wiring.Any(row => row is null) ||
                wiring.Select(row => row.SensorSerialId).Distinct().Count() != wiring.Length)
                throw new ValidationException("Mỗi cảm biến chỉ được nối với một Sensor Gateway.");
            // Same position rule as DevicesAsync: an issued serial, a live setup and a matching layout line.
            // Wiring does not need readings, telemetry, registration history or SKU images.
            var serialIds = wiring.SelectMany(w => new[] { w.GatewaySerialId, w.SensorSerialId }).Distinct().ToArray();
            var bindings = await (from serial in IssuedFieldSerials(jobId).AsNoTracking()
                                  join setup in Setups on serial.Id equals setup.StockSerialId
                                  join product in HardwareProducts on serial.Device.ProductId equals product.Id
                                  where setup.ReleasedAt == null && serialIds.Contains(serial.Id)
                                  select new { Serial = serial, Product = product }).ToArrayAsync(ct);
            var placed = bindings.ToDictionary(x => x.Serial.Id, x => (
                Line: layout.Lines.SingleOrDefault(line => line.Id == x.Serial.LineKey), x.Product));
            foreach (var group in wiring.GroupBy(row => row.GatewaySerialId))
            {
                if (!placed.TryGetValue(group.Key, out var gateway) || gateway.Line?.DeploymentRole != "SENSOR_GATEWAY" || gateway.Line.ZoneId is null)
                    throw new ValidationException("Chọn Sensor Gateway đã xác nhận vị trí trong Zone.");
                var board = InstallationHardwareCatalog.Board(BoardCode(gateway.Product));
                validatedLocalEspBoards &= board?.BoardType == "ESP8266";
                var occupied = new HashSet<string>();
                foreach (var row in group)
                {
                    if (!placed.TryGetValue(row.SensorSerialId, out var sensor) || sensor.Line?.DeploymentRole != "SENSOR" ||
                        sensor.Line.ZoneId != gateway.Line.ZoneId || InstallationHardwareCatalog.Driver(sensor.Product.DriverCode) is not { } driver)
                        throw new ValidationException("Chọn cảm biến đã xác nhận vị trí, cùng Zone và có driver tương thích.");
                    InstallationHardwareCatalog.ValidateSignalPin(driver, board, row.Pin, occupied);
                }
            }
        }
        if (submit)
        {
            var devices = await DevicesAsync(scope, layout, ct);
            if (actual is not null && devices.Any(device => device.Latitude is decimal lat && device.Longitude is decimal lng &&
                (device.ZoneId is int zoneId ? layout.Zones.SingleOrDefault(x => x.Id == zoneId)?.Boundary : layout.Farm) is { } boundary &&
                !BoundaryGeometry.Covers(boundary, lat, lng)))
                throw new ValidationException("Có thiết bị nằm ngoài ranh giới thực tế. Hãy cập nhật vị trí trước khi gửi.");
            var attempt = await LatestTestAsync(jobId, ct);
            var block = await ReportBlockAsync(layout, devices, actual, verification, attempt, now, ct,
                review: job.Status == InstallationJobStatus.REWORK, cropActions: normalized.CropActions);
            var complete = block.Reason is null;
            var testState = attempt?.State;
            if (testState is InstallationTestState.Prepared or InstallationTestState.Flying or InstallationTestState.Syncing)
                throw new ConflictException("Lần kiểm thử đang thực hiện. Hãy kiểm tra trạng thái trong tab Kiểm thử.");
            if (normalized.Complete != complete)
                throw new ConflictException(complete ? "Tất cả thiết bị đã đạt. Hãy gửi báo cáo hoàn thành." :
                    block.Reason!);
            if (complete && !IsInventorySample(attempt) && checks.Any(x => x.Required && verification!.Results.All(r => r.Id != x.Id)))
                throw new ConflictException("Còn mục xác minh bắt buộc chưa xử lý. Hãy lưu kết quả trước khi gửi báo cáo hoàn chỉnh.");
            if (images.Length == 0 || (!complete && (string.IsNullOrWhiteSpace(normalized.Reason) || normalized.ProposedReturnVisitAt is null)))
                throw new ValidationException("Cần ảnh lắp đặt. Báo cáo chưa hoàn thành cần lý do và lịch quay lại dự kiến.");
            var faults = await FaultViewsAsync(jobId, ct, layout);
            var tests = attempt is null ? null : await TestsAsync(jobId, actor, now, ct);
            var evidenceRows = tests is null ? [] : await TestAttempts.AsNoTracking().Where(row => row.InstallationJobId == jobId).ToArrayAsync(ct);
            var evidence = tests?.Select(test => test with
            {
                Remediations = (test.Remediations ?? []).Select(summary => summary with
                {
                    Images = Evidence(evidenceRows.Single(row => row.Id == test.Id)).Remediations!
                        .Single(item => item.RequestId == summary.RequestId).Images
                }).ToArray()
            }).ToArray();
            var requirements = Requirements(layout);
            var useScope = scope.Crop is null && scope.Expansion is null && scope.Request.RentalSupplementId is null;
            var reportedDevices = useScope ? await EvaluateFieldResultsAsync(devices, attempt, ct) :
                ReportDevices(devices, tests?.FirstOrDefault());
            var shortages = useScope && !complete
                ? InstallationCompletionScope.CalculateShortages(requirements, reportedDevices, faults) : null;
            if (useScope && !complete && normalized.ProposedReturnVisitAt <= now)
                throw new ValidationException("Giờ đề xuất quay lại phải còn ở tương lai.");
            InstallationTripPlan? returnPlan = null;
            if (useScope && !complete)
            {
                // Older clients used the previous durations; they still enter the new
                // automatic flow and cannot bypass the calendar check.
                var previousPlan = Read<InstallationTripPlan>(trip.PlanJson);
                returnPlan = await PreviewReturnPlanCoreAsync(scope, trip, normalized.ProposedReturnVisitAt!.Value,
                    normalized.ReturnPreparationMinutes ?? previousPlan.PreparationMinutes,
                    normalized.ReturnInstallationMinutes ?? previousPlan.InstallationMinutes, now, ct, true);
            }
            trip.InstallationCompletedAt ??= now;
            if (scope.Crop is { } crop)
            {
                var conversion = await db.Set<CropConversion>().SingleAsync(x => x.Id == crop.Conversion.Id, ct);
                conversion.ExecutionDeadlineAt = CropConversionRepository.ResultDeadline(now, crop.Plan.ZoneEndsAt);
            }
            db.InstallationReports.Add(new InstallationReport
            {
                JobId = jobId, FieldTripId = trip.Id, TechnicianId = actor, Revision = revision + 1, CreatedAt = now,
                CompletedAt = trip.InstallationCompletedAt, Notes = normalized.Notes ?? "", Issues = normalized.Reason,
                FieldComplete = complete, ProposedReturnVisitAt = complete ? null : normalized.ProposedReturnVisitAt?.ToUniversalTime(),
                FieldSnapshotJson = Write(new ReportSnapshot(layout.Zones, requirements, reportedDevices, faults,
                    layout.Farm, actual, layout.Survey, GeometryVersion: 1, Verification: verification, Tests: evidence,
                    BasisTestId: attempt?.Id, FarmName: scope.Request.Farm.Name, Trip: TripView(trip),
                    CropActions: normalized.CropActions, Shortages: shortages, Wiring: wiring,
                    ReturnPlan: returnPlan, ReturnCondition: returnPlan is null ? null : "pendingReview")), Images = EvidenceImages.Decode(images)
            });
            trip.ReportDraftJson = null;
            job.Status = InstallationJobStatus.REPORT_SUBMITTED;
            await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Có báo cáo lắp đặt cần xử lý",
                attempt?.State == InstallationTestState.Simulated ? $"Nhiệm vụ #{jobId} sử dụng dữ liệu mẫu. Kiểm tra điều kiện nghiệm thu trên Development." :
                    $"Nhiệm vụ #{jobId} đã gửi báo cáo chuyến {trip.Number}.", now, ct);
        }
        else trip.ReportDraftJson = Write(new StoredFieldReportDraft(normalized, actual, results, draft?.SetupIssues));
        job.Revision++;
        await db.SaveChangesAsync(ct);
        if (!submit && input.Wiring is not null && scope.Crop is null && layout.Survey is not null &&
            scope.Technician && job.Status == InstallationJobStatus.IN_PROGRESS)
        {
            var issues = await PrepareWiringAsync(jobId, actor, job.Revision, input.Wiring, now, ct, validatedLocalEspBoards);
            var current = await Trips.SingleAsync(x => x.Id == trip.Id, ct);
            current.ReportDraftJson = Write(new StoredFieldReportDraft(normalized, actual, results, issues));
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
    }

    public async Task ReviewAsync(int jobId, int actor, FieldDecision input, DateTimeOffset now, CancellationToken ct)
    {
        var note = input.Reason?.Trim();
        if (note?.Length > 2000 || !input.Accept && string.IsNullOrEmpty(note))
            throw new ValidationException("Nhập lý do yêu cầu chỉnh sửa, tối đa 2.000 ký tự.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        Require(scope, true, input.ExpectedRevision);
        var row = await db.InstallationReports.Where(x => x.JobId == jobId && x.FieldTripId != null)
            .OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);
        if (scope.Job.Status != InstallationJobStatus.REPORT_SUBMITTED || row is null || row.Id != input.ReportId || row.Approved != null)
            throw new ConflictException("Báo cáo này không còn chờ xử lý.");
        var snapshot = Snapshot(row.FieldSnapshotJson);
        var geometry = snapshot?.ActualGeometry;
        if (input.Accept && row.FieldComplete == true && scope.Crop is { })
        {
            var layout = await LayoutAsync(scope, ct);
            ValidateCropActions(layout, snapshot?.CropActions);
            var devices = await DevicesAsync(scope, layout, ct);
            var block = await ReportBlockAsync(layout, devices, null, null, await LatestTestAsync(jobId, ct), now, ct,
                review: true, cropActions: snapshot?.CropActions);
            if (block.Reason is { } reason) throw new ConflictException(reason);
        }
        var inventorySample = false;
        if (input.Accept && row.FieldComplete == true && scope.Crop is null && snapshot?.BasisTestId is int basisId)
        {
            var attempt = await LatestTestAsync(jobId, ct);
            var layout = await LayoutAsync(scope, ct);
            if (layout.Survey is not null) layout = WithActualGeometry(layout, geometry);
            var devices = await DevicesAsync(scope, layout, ct);
            if (attempt?.Id != basisId || (await ReportBlockAsync(layout, devices, geometry, snapshot.Verification,
                    attempt, now, ct, review: true)).Reason is { })
                throw new ConflictException("Kết quả kiểm thử của báo cáo đã mất hiệu lực. Hãy yêu cầu KTV kiểm thử lại.");
            inventorySample = IsInventorySample(attempt);
        }
        if (input.Accept && snapshot?.Verification?.Results.Any(x =>
                x.Outcome == "DIFFERENT" && x.Impact is "SCOPE" or "INSTALLATION" or "OPERATION" ||
                x.Outcome == "UNAVAILABLE" && x.Impact is "INSTALLATION" or "OPERATION") == true)
            throw new ConflictException("Kết quả xác minh ảnh hưởng phạm vi thuê, lắp đặt hoặc vận hành. Hãy trả báo cáo để xử lý.");
        if (input.Accept && geometry?.ChangesAgreedScope == true)
            throw new ConflictException("Còn sai lệch phạm vi thuê. Hãy yêu cầu chỉnh sửa sau khi xử lý sai lệch.");
        if (!inventorySample && input.Accept && row.FieldComplete == true && scope.Request.RentalSupplementId is null && scope.Crop is null)
        {
            var layout = await LayoutAsync(scope, ct);
            if (scope.Expansion is { } expansion)
            {
                ZoneExpansionRepository.RequireContract(expansion, now);
                await ZoneExpansionRepository.ValidateBoundaryAsync(db, expansion, geometry?.Zones.SingleOrDefault()?.Shape.Boundary, ct);
            }
            if (geometry?.ReadyFor(layout.Zones.Select(x => x.Id)) != true)
                throw new ConflictException("Báo cáo chưa đủ ranh giới thực tế hoặc còn sai lệch phạm vi thuê. Hãy yêu cầu chỉnh sửa.");
        }
        if (!inventorySample && input.Accept && row.FieldComplete == true && scope.Request.RentalSupplementId is null && scope.Crop is null && geometry is not null)
            await SynchronizeApprovedGeometryAsync(scope, row, snapshot!, geometry, now, ct);
        row.ReviewedByUserId = actor;
        row.ReviewedAt = now;
        row.ReviewNote = note;
        row.Approved = input.Accept;
        if (input.Accept && snapshot?.ReturnPlan is not null)
            row.FieldSnapshotJson = Write(snapshot with { ReturnCondition = "waitingReturn" });
        scope.Job.Status = !input.Accept ? InstallationJobStatus.REWORK : row.FieldComplete == true
            ? InstallationJobStatus.AWAITING_CUSTOMER_ACCEPTANCE : InstallationJobStatus.WAITING_SUPPLEMENT;
        if (input.Accept && row.FieldComplete == false && snapshot?.Shortages is null) await RequestSupplementsAsync(jobId, now, ct);
        if (input.Accept && row.FieldComplete == true) await OpenAcceptanceAsync(scope, row,
            snapshot?.Tests?.Any(t => t.Id == snapshot.BasisTestId && t.State == InstallationTestState.Simulated) == true, now, ct);
        scope.Job.Revision++;
        await WorkflowNotifications.AddForUserAsync(db, scope.Job.TechnicianId, "Báo cáo lắp đặt đã được xử lý",
            $"Nhiệm vụ #{jobId}: {(input.Accept ? "Admin đã xác nhận báo cáo." : $"Cần chỉnh sửa. {note}")}", now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        if (input.Accept && snapshot?.ReturnPlan is not null)
            await TryProcessCommittedSupplementAsync(jobId, now, ct);
    }

    private async Task SynchronizeApprovedGeometryAsync(Scope scope, InstallationReport report, ReportSnapshot snapshot,
        InstallationGeometry geometry, DateTimeOffset now, CancellationToken ct)
    {
        var layout = await LayoutAsync(scope, ct);
        if (geometry.FarmId != scope.Request.FarmId || geometry.Zones.Any(zone => layout.Zones.All(item => item.Id != zone.ZoneId)))
            throw new ConflictException("Hình học trong báo cáo không thuộc phạm vi nông trại đang duyệt.");

        var actualFarm = geometry.Farm?.Boundary is { } farmBoundary
            ? BoundaryGeometry.Normalize(farmBoundary)
            : null;
        var actualZones = geometry.Zones.Where(zone => zone.Shape.ConfirmedOnSite && zone.Shape.Boundary is not null).ToArray();
        InstallationGeometryValidation.ValidateTopology(actualFarm, actualZones);

        var farm = await db.Farms.SingleAsync(item => item.Id == scope.Request.FarmId, ct);
        var surveyReadOnly = snapshot.SurveyGeometry?.FarmReadOnly == true;
        var farmUpdatedFromReport = false;
        if (!surveyReadOnly && geometry.Farm is { ConfirmedOnSite: true, Boundary: not null } &&
            (farm.UpdatedAt is null || farm.UpdatedAt <= report.CreatedAt))
        {
            farm.BoundaryGeoJson = BoundaryGeometry.Serialize(actualFarm);
            (farm.Latitude, farm.Longitude) = BoundaryGeometry.Center(actualFarm!);
            farm.UpdatedAt = now;
            farmUpdatedFromReport = true;
        }

        var zoneIds = actualZones.Select(zone => zone.ZoneId).ToArray();
        var zones = await db.Zones.Where(item => item.FarmId == scope.Request.FarmId && zoneIds.Contains(item.Id)).ToDictionaryAsync(item => item.Id, ct);
        var updatedZoneIds = new HashSet<int>();
        foreach (var row in actualZones)
        {
            if (!zones.TryGetValue(row.ZoneId, out var zone))
                throw new ConflictException("Zone trong báo cáo không còn thuộc nông trại đang duyệt.");
            var boundary = BoundaryGeometry.Normalize(row.Shape.Boundary);
            BoundaryGeometry.EnsureInside(boundary, actualFarm ?? BoundaryGeometry.Deserialize(farm.BoundaryGeoJson));
            if (zone.UpdatedAt is not null && zone.UpdatedAt > report.CreatedAt) continue;
            zone.BoundaryGeoJson = BoundaryGeometry.Serialize(boundary);
            (zone.CenterLatitude, zone.CenterLongitude) = BoundaryGeometry.Center(boundary!);
            zone.UpdatedAt = now;
            updatedZoneIds.Add(zone.Id);
        }

        var nodePositions = snapshot.Devices.Where(device => device.Passed && device.PositionConfirmed && device.SensorNodeId is not null &&
                device.ZoneId is not null && device.Latitude is >= -90 and <= 90 && device.Longitude is >= -180 and <= 180)
            .GroupBy(device => device.SensorNodeId!.Value).Select(group => group.Last()).ToArray();
        var nodeIds = nodePositions.Select(device => device.SensorNodeId!.Value).ToArray();
        var nodes = await db.SensorNodes.Include(node => node.Zone)
            .Where(node => nodeIds.Contains(node.Id) && node.Zone.FarmId == scope.Request.FarmId).ToDictionaryAsync(node => node.Id, ct);
        foreach (var device in nodePositions)
        {
            if (!nodes.TryGetValue(device.SensorNodeId!.Value, out var node)) continue;
            if (node.ZoneId != device.ZoneId || node.UpdatedAt is not null && node.UpdatedAt > report.CreatedAt) continue;
            if (!updatedZoneIds.Contains(node.ZoneId) && zones.TryGetValue(node.ZoneId, out var zone) &&
                zone.UpdatedAt is not null && zone.UpdatedAt > report.CreatedAt) continue;
            var zoneUpdatedFromReport = updatedZoneIds.Contains(node.ZoneId);
            var zoneBoundary = zoneUpdatedFromReport
                ? actualZones.Single(item => item.ZoneId == node.ZoneId).Shape.Boundary
                : BoundaryGeometry.Deserialize(node.Zone.BoundaryGeoJson);
            var effectiveFarm = farmUpdatedFromReport ? actualFarm : BoundaryGeometry.Deserialize(farm.BoundaryGeoJson);
            if (zoneBoundary is not null && !BoundaryGeometry.Covers(zoneBoundary, device.Latitude!.Value, device.Longitude!.Value)) continue;
            if (effectiveFarm is not null && !BoundaryGeometry.Covers(effectiveFarm, device.Latitude!.Value, device.Longitude!.Value)) continue;
            node.Latitude = device.Latitude;
            node.Longitude = device.Longitude;
            node.UpdatedAt = now;
        }
    }
}
