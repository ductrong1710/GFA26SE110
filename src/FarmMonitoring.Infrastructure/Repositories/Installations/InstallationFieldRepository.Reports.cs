using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    private sealed record ReportSnapshot(FieldZone[] Zones, FieldRequirement[] Requirements, FieldDevice[] Devices, FieldFaultView[] Faults,
        BoundaryPolygon? FarmBoundary = null, InstallationGeometry? ActualGeometry = null, InstallationSurveyGeometry? SurveyGeometry = null,
        int GeometryVersion = 0, SurveyVerificationView? Verification = null);

    private static bool Complete(Layout layout, FieldDevice[] devices, InstallationGeometry? actual) => layout.Lines.Length != 0 &&
        (layout.Survey is null || actual?.CompleteFor(layout.Zones.Select(x => x.Id)) == true) &&
        layout.Lines.All(line => devices.Count(x => x.LineId == line.Id && x.ZoneId == line.ZoneId &&
            x.TypeId == line.TypeId && x.Passed) == line.Quantity &&
            devices.Count(x => x.LineId == line.Id) == line.Quantity);

    private static FieldReportView ReportView(InstallationReport report) => new(report.Id, report.FieldTripId!.Value, report.Revision,
        report.FieldComplete!.Value, report.Notes, report.Issues, report.ProposedReturnVisitAt,
        report.Approved switch { true => Approved, false => Returned, _ => Pending }, report.ReviewNote, report.CreatedAt);

    public async Task<FieldReportDetail> ReportAsync(int jobId, int reportId, int actor, CancellationToken ct)
    {
        await ScopeAsync(jobId, actor, false, ct);
        var row = await db.InstallationReports.AsNoTracking().Include(x => x.Images)
            .SingleOrDefaultAsync(x => x.Id == reportId && x.JobId == jobId && x.FieldTripId != null, ct)
            ?? throw new NotFoundException("Không tìm thấy báo cáo của nhiệm vụ.");
        var trip = await Trips.AsNoTracking().SingleAsync(x => x.Id == row.FieldTripId, ct);
        var snapshot = Read<ReportSnapshot>(row.FieldSnapshotJson!);
        return new(ReportView(row), TripView(trip), snapshot.Zones, snapshot.Requirements, snapshot.Devices, snapshot.Faults,
            EvidenceImages.Encode(row.Images).ToArray(),
            trip.ArrivalImagesJson is { } json ? Read<EvidenceImageData[]>(json) : [], snapshot.FarmBoundary,
            snapshot.ActualGeometry, snapshot.SurveyGeometry, snapshot.Verification);
    }

    public async Task SaveReportAsync(int jobId, int actor, FieldReportInput input, bool submit, DateTimeOffset now, CancellationToken ct)
    {
        if (input.Notes?.Length > 4000 || input.Reason?.Length > 4000)
            throw new ValidationException("Ghi chú và nguyên nhân tối đa 4.000 ký tự.");
        var images = Images(input.Images);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        Require(scope, false, input.ExpectedRevision);
        var job = scope.Job;
        var trip = await LatestTripAsync(jobId, ct);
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
            throw new ValidationException("Thuê bổ sung sử dụng ranh giới đang vận hành.");
        if (submit && input.Geometry is not null)
            throw new ValidationException("Hãy lưu và kiểm tra lại ranh giới thực tế trước khi gửi báo cáo.");
        var actual = input.Geometry is { } geometry && layout.Survey is { } survey
            ? InstallationGeometryValidation.Prepare(geometry, survey, previous, actor, now) : previous;
        if (scope.Expansion is { } expansion && actual?.Zones.SingleOrDefault()?.Shape.Boundary is { } editedBoundary)
            await ZoneExpansionRepository.ValidateBoundaryAsync(db, expansion, editedBoundary, ct);
        var checks = layout.Checks ?? [];
        var results = SurveyVerification.Merge(checks, draft?.Verification ??
            latest?.Verification?.Results.Where(x => checks.Any(c => c.Id == x.Id && c.Kind != "boundary")).ToArray() ?? [],
            input.Verification, actor, now);
        var verification = checks.Length == 0 ? null : SurveyVerification.View(checks, results, actual, layout.Survey);
        if (layout.Survey is not null) layout = WithActualGeometry(layout, actual);
        if (submit)
        {
            var devices = await DevicesAsync(scope, layout, ct);
            if (actual is not null && devices.Any(device => device.Latitude is decimal lat && device.Longitude is decimal lng &&
                (device.ZoneId is int zoneId ? layout.Zones.SingleOrDefault(x => x.Id == zoneId)?.Boundary : layout.Farm) is { } boundary &&
                !BoundaryGeometry.Covers(boundary, lat, lng)))
                throw new ValidationException("Có thiết bị nằm ngoài ranh giới thực tế. Hãy cập nhật vị trí trước khi gửi.");
            var complete = Complete(layout, devices, actual);
            var testState = await db.Set<InstallationTestAttempt>().Where(attempt => attempt.InstallationJobId == jobId)
                .OrderByDescending(attempt => attempt.Number).Select(attempt => (InstallationTestState?)attempt.State).FirstOrDefaultAsync(ct);
            if (testState is InstallationTestState.Prepared or InstallationTestState.Flying or InstallationTestState.Syncing ||
                testState.HasValue && normalized.Complete)
                throw new ConflictException("Lần kiểm thử chưa đóng hoặc chưa được tích hợp với báo cáo hoàn thành.");
            if (normalized.Complete != complete)
                throw new ConflictException(complete ? "Tất cả thiết bị đã đạt. Hãy gửi báo cáo hoàn thành." :
                    "Thiết bị chưa đủ hoặc chưa đạt. Chỉ có thể gửi báo cáo chưa hoàn thành.");
            if (complete && checks.Any(x => x.Required && verification!.Results.All(r => r.Id != x.Id)))
                throw new ConflictException("Còn mục xác minh bắt buộc chưa xử lý. Hãy lưu kết quả trước khi gửi báo cáo hoàn chỉnh.");
            if (images.Length == 0 || (!complete && (string.IsNullOrWhiteSpace(normalized.Reason) || normalized.ProposedReturnVisitAt is null)))
                throw new ValidationException("Cần ảnh lắp đặt. Báo cáo chưa hoàn thành cần lý do và lịch quay lại dự kiến.");
            var faults = await FaultViewsAsync(jobId, ct);
            trip.InstallationCompletedAt ??= now;
            db.InstallationReports.Add(new InstallationReport
            {
                JobId = jobId, FieldTripId = trip.Id, TechnicianId = actor, Revision = revision + 1, CreatedAt = now,
                CompletedAt = trip.InstallationCompletedAt, Notes = normalized.Notes ?? "", Issues = normalized.Reason,
                FieldComplete = complete, ProposedReturnVisitAt = complete ? null : normalized.ProposedReturnVisitAt?.ToUniversalTime(),
                FieldSnapshotJson = Write(new ReportSnapshot(layout.Zones, Requirements(layout), devices, faults,
                    layout.Farm, actual, layout.Survey, GeometryVersion: 1, Verification: verification)), Images = EvidenceImages.Decode(images)
            });
            trip.ReportDraftJson = null;
            job.Status = InstallationJobStatus.REPORT_SUBMITTED;
            await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Có báo cáo lắp đặt cần xử lý",
                $"Nhiệm vụ #{jobId} đã gửi báo cáo chuyến {trip.Number}.", now, ct);
        }
        else trip.ReportDraftJson = Write(new StoredFieldReportDraft(normalized, actual, results));
        job.Revision++;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task ReviewAsync(int jobId, int actor, FieldDecision input, DateTimeOffset now, CancellationToken ct)
    {
        var note = input.Reason?.Trim();
        if (note?.Length > 2000 || !input.Accept && string.IsNullOrEmpty(note))
            throw new ValidationException("Nhập lý do yêu cầu chỉnh sửa, tối đa 2.000 ký tự.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        Require(scope, true, input.ExpectedRevision);
        var row = await db.InstallationReports.Where(x => x.JobId == jobId && x.FieldTripId != null)
            .OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);
        if (scope.Job.Status != InstallationJobStatus.REPORT_SUBMITTED || row is null || row.Id != input.ReportId || row.Approved != null)
            throw new ConflictException("Báo cáo này không còn chờ xử lý.");
        var snapshot = Snapshot(row.FieldSnapshotJson);
        var geometry = snapshot?.ActualGeometry;
        if (input.Accept && snapshot?.Verification?.Results.Any(x =>
                x.Outcome == "DIFFERENT" && x.Impact is "SCOPE" or "INSTALLATION" or "OPERATION" ||
                x.Outcome == "UNAVAILABLE" && x.Impact is "INSTALLATION" or "OPERATION") == true)
            throw new ConflictException("Kết quả xác minh ảnh hưởng phạm vi thuê, lắp đặt hoặc vận hành. Hãy trả báo cáo để xử lý.");
        if (input.Accept && geometry?.ChangesAgreedScope == true)
            throw new ConflictException("Còn sai lệch phạm vi thuê. Hãy yêu cầu chỉnh sửa sau khi xử lý sai lệch.");
        if (input.Accept && row.FieldComplete == true && scope.Request.RentalSupplementId is null)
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
        row.ReviewedByUserId = actor;
        row.ReviewedAt = now;
        row.ReviewNote = note;
        row.Approved = input.Accept;
        scope.Job.Status = !input.Accept ? InstallationJobStatus.REWORK : row.FieldComplete == true
            ? InstallationJobStatus.AWAITING_CUSTOMER_ACCEPTANCE : InstallationJobStatus.WAITING_SUPPLEMENT;
        if (input.Accept && row.FieldComplete == false) await RequestSupplementsAsync(jobId, now, ct);
        if (input.Accept && row.FieldComplete == true) await OpenAcceptanceAsync(scope, row, now, ct);
        scope.Job.Revision++;
        await WorkflowNotifications.AddForUserAsync(db, scope.Job.TechnicianId, "Báo cáo lắp đặt đã được xử lý",
            $"Nhiệm vụ #{jobId}: {(input.Accept ? "Admin đã xác nhận báo cáo." : $"Cần chỉnh sửa. {note}")}", now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
