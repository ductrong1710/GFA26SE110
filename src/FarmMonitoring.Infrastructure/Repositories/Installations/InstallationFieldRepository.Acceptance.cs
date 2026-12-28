using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    private const string Invitation = "Mời nghiệm thu lắp đặt";
    private const string Complaint = "Khách hàng phản ánh nghiệm thu";
    private const string SampleAcceptanceStatement = "Tôi đồng ý nghiệm thu báo cáo dùng dữ liệu mẫu trên Development. Tôi hiểu PayOS có thể thu tiền thật và kết quả mẫu không cấp quyền vận hành.";
    private const string AcceptanceStatement = "Tôi xác nhận đã kiểm tra kết quả lắp đặt thiết bị tại trang trại và đồng ý nghiệm thu kết quả lắp đặt.";
    private DbSet<InstallationAcceptance> Acceptances => db.Set<InstallationAcceptance>();
    private sealed record AcceptanceAccess(InstallationJob Job, InstallationRequest Request, bool Owner, bool Admin);

    private async Task<AcceptanceAccess> AcceptanceAccessAsync(int jobId, int actor, bool write, CancellationToken ct)
    {
        if (write)
        {
            await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actor} FOR UPDATE").LoadAsync(ct);
            await CropConversionInstallation.LockForJobAsync(db, jobId, ct);
        }
        var job = await (write ? db.InstallationJobs.FromSqlInterpolated($"SELECT * FROM installation_jobs WHERE id = {jobId} FOR UPDATE")
                : db.InstallationJobs.AsNoTracking()).SingleOrDefaultAsync(x => x.Id == jobId, ct)
            ?? throw new NotFoundException("Không tìm thấy nhiệm vụ lắp đặt.");
        var request = await db.InstallationRequests.AsNoTracking().Include(x => x.CropConversionEstimate)
            .Include(x => x.Farm).Include(x => x.Owner).Include(x => x.Proposal)
            .ThenInclude(x => x.Consultation).Include(x => x.Proposal).ThenInclude(x => x.Lines)
            .SingleAsync(x => x.Id == job.InstallationRequestId, ct);
        var roles = await db.UserRoles.Where(x => x.UserId == actor && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
        var owner = request.OwnerId == actor && roles.Contains(RoleNames.FarmOwner) &&
            await FarmAccessQuery.AssignedFarmIds(db, actor).ContainsAsync(request.FarmId, ct);
        var admin = roles.Contains(RoleNames.FarmAdministrator);
        var technician = roles.Contains(RoleNames.Technician) && job.TechnicianId == actor;
        if (!owner && !admin && !technician) throw AccessDeniedException.OutsideScope();
        if (request.SurveyZoneLinksJson is null && request.RentalSupplementId is null && request.CropConversionEstimateId is null)
            throw new NotFoundException("Hồ sơ này dùng quy trình nghiệm thu lịch sử.");
        if (write && request.CropConversionEstimateId.HasValue)
            CropConversionInstallation.RequireReady(await CropConversionInstallation.LoadAsync(db, request, ct), clock.GetUtcNow());
        return new(job, request, owner, admin);
    }

    public async Task<IReadOnlyList<AcceptanceSummary>> ListAcceptancesAsync(int actor, int? farmId, CancellationToken ct)
    {
        var farms = FarmAccessQuery.AssignedFarmIds(db, actor);
        return await Acceptances.AsNoTracking().Where(x => x.Outcome == InstallationAcceptanceOutcome.Open &&
                x.Job.Status == InstallationJobStatus.AWAITING_CUSTOMER_ACCEPTANCE && x.Job.InstallationRequest.OwnerId == actor &&
                farms.Contains(x.Job.InstallationRequest.FarmId) && (!farmId.HasValue || x.Job.InstallationRequest.FarmId == farmId))
            .OrderByDescending(x => x.OpenedAt).ThenByDescending(x => x.Id)
            .Select(x => new AcceptanceSummary(x.JobId, x.Job.InstallationRequestId, x.Job.InstallationRequest.FarmId,
                x.Job.InstallationRequest.Farm.Name)).ToArrayAsync(ct);
    }

    private async Task OpenAcceptanceAsync(Scope scope, InstallationReport report, bool sample, DateTimeOffset now, CancellationToken ct)
    {
        if (await Acceptances.AnyAsync(x => x.ReportId == report.Id, ct)) return;
        if (await Acceptances.AnyAsync(x => x.JobId == scope.Job.Id && (x.Outcome == InstallationAcceptanceOutcome.Open ||
                x.Outcome == InstallationAcceptanceOutcome.Disputed && x.Resolution == null), ct))
            throw new ConflictException("Cần xử lý lượt nghiệm thu hiện tại trước khi mở lượt mới.");
        Acceptances.Add(new InstallationAcceptance { JobId = scope.Job.Id, ReportId = report.Id, ReportRevision = report.Revision,
            OpenedAt = now, Outcome = InstallationAcceptanceOutcome.Open });
        if (await FarmAccessQuery.AssignedFarmIds(db, scope.Request.OwnerId).ContainsAsync(scope.Request.FarmId, ct))
            NotifyAcceptance([scope.Request.OwnerId], scope.Job.Id, sample ? "Báo cáo lắp đặt mô phỏng" : Invitation,
                sample ? "Báo cáo dùng dữ liệu mẫu. Kiểm tra điều kiện nghiệm thu và thanh toán trong hồ sơ." : "Mời bạn kiểm tra kết quả lắp đặt và nghiệm thu.", now);
    }

    private void NotifyAcceptance(IEnumerable<int> users, int jobId, string subject, string message, DateTimeOffset now)
    {
        foreach (var id in users)
            db.Notifications.Add(new Notification { UserId = id, Channel = NotificationChannel.WEB, Status = NotificationStatus.UNREAD,
                Subject = subject, Message = $"Nhiệm vụ lắp đặt #{jobId}: {message}", CreatedAt = now });
    }

    private static AcceptanceRound RoundView(InstallationAcceptance row, bool internalView) =>
        new(row.Id, row.ReportId, row.ReportRevision, row.Outcome.ToString(), row.OpenedAt, row.DecidedById,
            row.DecidedAt, row.ConfirmationText, row.CustomerNote, row.AffectedSerialIds, row.OtherIssue,
            row.Resolution?.ToString(), internalView ? row.ResolvedById : null, row.ResolvedAt, internalView ? row.ResolutionNote : null);

    private static bool IsMain(FieldDevice device) => device.LineId.HasValue && device.ZoneId.HasValue;

    public async Task<AcceptanceView> GetAcceptanceAsync(int jobId, int actor, int? roundId, CancellationToken ct)
    {
        var access = await AcceptanceAccessAsync(jobId, actor, false, ct);
        var rounds = await Acceptances.AsNoTracking().Where(x => x.JobId == jobId).OrderByDescending(x => x.ReportRevision).ToArrayAsync(ct);
        var latest = rounds.FirstOrDefault();
        var row = (roundId.HasValue ? rounds.SingleOrDefault(x => x.Id == roundId) : latest)
            ?? throw new NotFoundException("Chưa có lượt nghiệm thu cho hồ sơ này.");
        var report = await db.InstallationReports.AsNoTracking().Include(x => x.Images).SingleAsync(x => x.Id == row.ReportId, ct);
        if (report.FieldComplete != true || report.Approved != true || report.Revision != row.ReportRevision)
            throw new NotFoundException("Chưa có báo cáo đã duyệt để nghiệm thu.");
        var snapshot = Read<ReportSnapshot>(report.FieldSnapshotJson!);
        var test = snapshot.Tests?.SingleOrDefault(test => test.Id == snapshot.BasisTestId);
        var main = snapshot.Devices.Where(device => IsMain(device) || test is not null && device.LineId.HasValue).ToArray();
        var newest = row.Id == latest?.Id;
        var canDecide = access.Owner && newest && row.Outcome == InstallationAcceptanceOutcome.Open &&
            access.Job.Status == InstallationJobStatus.AWAITING_CUSTOMER_ACCEPTANCE;
        var canResolve = access.Admin && newest && row.Outcome == InstallationAcceptanceOutcome.Disputed && row.Resolution is null &&
            access.Job.Status == InstallationJobStatus.AWAITING_ACCEPTANCE_RESOLUTION;
        var req = access.Request;
        var devices = test is null ? await AcceptanceDevicesAsync(req.FarmId, report.JobId, main, report.CreatedAt, ct)
            : main.Select(device => new AcceptanceDevice(device.SerialId, device.LineId!.Value, device.ZoneId, device.Name,
                device.Serial, device.Measurements, device.Latitude, device.Longitude,
                device.Measurements.Length == 0 ? device.PositionConfirmed : device.Passed,
                device.Readings.Select(reading => reading with { ChannelCode = "" }).ToArray(), [], device.Sku)).ToArray();
        var zones = snapshot.Zones;
        if (snapshot.GeometryVersion == 0 && zones.Any(x => x.DeclaredAreaHa is null))
        {
            var layout = await LayoutAsync(new(access.Job, req, false, false), ct);
            zones = zones.Select(x => x with { DeclaredAreaHa = x.DeclaredAreaHa ??
                layout.Zones.FirstOrDefault(z => z.Id == x.Id)?.DeclaredAreaHa }).ToArray();
        }
        return new(jobId, req.Id, access.Job.Revision, access.Job.Status.ToString(), snapshot.SurveyGeometry?.FarmName ?? req.Farm.Name,
            snapshot.SurveyGeometry?.Address ?? req.Farm.Description ?? "", req.Proposal?.Consultation.CustomerName ?? req.Owner.FullName,
            snapshot.GeometryVersion > 0 ? snapshot.FarmBoundary : BoundaryGeometry.Deserialize(req.Farm.BoundaryGeoJson), report.CompletedAt, report.ReviewedAt,
            canDecide, canResolve, RoundView(row, !access.Owner), rounds.Select(x => RoundView(x, !access.Owner)).ToArray(), zones,
            snapshot.Requirements, devices, EvidenceImages.Encode(report.Images).ToArray(),
            row.ImagesJson is null ? [] : Read<EvidenceImageData[]>(row.ImagesJson), req.RentalSupplementId,
            snapshot.ActualGeometry?.Farm?.AreaM2, snapshot.ActualGeometry is not null,
            (await ZoneExpansionRepository.ForProposalAsync(db, req.ProposalId, ct))?.Id,
            test?.Results?.Count(result => result.Status == InstallationTestSensorStatus.Passed), test?.Results?.Length,
            req.CropConversionEstimate?.ConversionId, snapshot.CropActions, test?.State == InstallationTestState.Simulated,
            canDecide && test?.State == InstallationTestState.Simulated && AllowsSamplePayment(jobId, test.Snapshot.SampleDevices != null));
    }

    private async Task<AcceptanceDevice[]> AcceptanceDevicesAsync(int farmId, int jobId, FieldDevice[] main,
        DateTimeOffset capturedAt, CancellationToken ct)
    {
        var ids = main.Select(x => x.SerialId).ToArray();
        var channelRows = await (from setup in Setups.AsNoTracking()
            join binding in db.Set<InstallationChannelBinding>() on setup.Id equals binding.SetupId
            join channel in db.Set<SensorChannel>() on binding.SensorChannelId equals channel.Id
            where ids.Contains(setup.StockSerialId) && setup.ReleasedAt == null && binding.ReleasedAt == null &&
                setup.ConfiguredAt <= capturedAt && setup.SensorNodeId == channel.SensorNodeId &&
                channel.SensorNode.ZoneId == setup.ZoneId && channel.SensorNode.Zone.FarmId == farmId
            select new
            {
                setup.StockSerialId, setup.ZoneId, setup.ConfiguredAt, channel.Id, channel.ChannelCode, channel.SensorType.Name, channel.SensorType.Unit,
                Hardware = channel.SensorNode.DeviceCode,
                Reading = db.Set<SensorReading>().Where(x => x.SensorChannelId == channel.Id && x.IsValid && x.GatewayId != null &&
                    (x.Purpose == SensorReadingPurpose.Operational ||
                        x.Purpose == SensorReadingPurpose.InstallationTest && x.InstallationJobId == jobId) &&
                    x.MeasuredAt >= setup.ConfiguredAt && x.ReceivedAt >= setup.ConfiguredAt &&
                    x.MeasuredAt <= capturedAt && x.ReceivedAt <= capturedAt)
                    .OrderByDescending(x => x.MeasuredAt).ThenByDescending(x => x.Id)
                    .Select(x => new { x.Value, x.MeasuredAt }).FirstOrDefault()
            }).ToArrayAsync(ct);
        var channels = channelRows.ToLookup(x => x.StockSerialId);
        return main.Select(d => new AcceptanceDevice(d.SerialId, d.LineId!.Value, d.ZoneId!.Value, d.Name, d.Serial,
            d.Measurements, d.Latitude, d.Longitude, d.Passed, d.Readings,
            channels[d.SerialId].Where(x => x.ZoneId == d.ZoneId && x.Hardware == d.HardwareCode && d.Readings.Any(r => r.ChannelCode == x.ChannelCode))
                .Select(x => new AcceptanceChannel(x.Id, x.ChannelCode, x.Name, x.Unit, x.ConfiguredAt, x.Reading?.Value, x.Reading?.MeasuredAt)).ToArray())).ToArray();
    }

    public async Task DecideAcceptanceAsync(int jobId, int actor, AcceptanceDecision input, DateTimeOffset now, CancellationToken ct)
    {
        var serials = input.SerialIds ?? [];
        var note = input.Note?.Trim();
        if (note?.Length > 2000 || serials.Length > 1000 || serials.Distinct().Count() != serials.Length ||
            (input.Agree && (serials.Length != 0 || input.OtherIssue || input.Images?.Length > 0)) ||
            (!input.Agree && (string.IsNullOrEmpty(note) || serials.Length == 0 && !input.OtherIssue)))
            throw new ValidationException("Phản ánh cần lý do và ít nhất một thiết bị hoặc lựa chọn vấn đề khác.");
        var photos = Images(input.Images);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var access = await AcceptanceAccessAsync(jobId, actor, true, ct);
        if (!access.Owner) throw AccessDeniedException.OutsideScope();
        var row = await Acceptances.Where(x => x.JobId == jobId).OrderByDescending(x => x.ReportRevision).FirstOrDefaultAsync(ct);
        var report = await db.InstallationReports.AsNoTracking().Where(x => x.JobId == jobId)
            .OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);
        if (access.Job.Status != InstallationJobStatus.AWAITING_CUSTOMER_ACCEPTANCE || row is null ||
            row.Id != input.RoundId || row.ReportRevision != input.ReportRevision || row.Outcome != InstallationAcceptanceOutcome.Open ||
            report is null || report.Id != row.ReportId || report.Revision != row.ReportRevision ||
            report.FieldTripId is null || report.FieldComplete != true || report.Approved != true ||
            await Acceptances.AnyAsync(x => x.JobId == jobId && x.Outcome == InstallationAcceptanceOutcome.Disputed && x.Resolution == null, ct))
            throw new ConflictException("Lượt nghiệm thu đã xử lý hoặc báo cáo đã thay đổi. Hãy tải lại.");
        var snapshot = Read<ReportSnapshot>(report.FieldSnapshotJson!);
        var sample = snapshot.Tests?.Any(t => t.Id == snapshot.BasisTestId && t.State == InstallationTestState.Simulated) == true;
        if (input.Agree && sample)
        {
            if (!AllowsSamplePayment(jobId, HasInventorySampleBasis(report.FieldSnapshotJson)))
                throw new ConflictException("Chưa bật nghiệm thu và thanh toán cho báo cáo mẫu của công việc này.");
            if (!input.AcknowledgeSamplePayment)
                throw new ValidationException("Cần xác nhận báo cáo dùng dữ liệu mẫu và PayOS có thể thu tiền thật.");
        }
        var main = snapshot.Devices.Where(device => IsMain(device) || snapshot.BasisTestId.HasValue && device.LineId.HasValue)
            .Select(device => device.SerialId).ToHashSet();
        if (serials.Any(id => !main.Contains(id)))
            throw new ValidationException("Thiết bị phản ánh phải thuộc phiên bản báo cáo đang nghiệm thu.");

        ElectronicRental? rental = null;
        var expansion = await ZoneExpansionRepository.ForProposalAsync(db, access.Request.ProposalId, ct);
        var isCrop = access.Request.CropConversionEstimateId is not null;
        if (input.Agree && isCrop)
        {
            var conversion = await db.Set<CropConversionEstimate>().Where(x => x.Id == access.Request.CropConversionEstimateId)
                .Select(x => x.Conversion).SingleAsync(ct);
            conversion.Status = CropConversionStatus.AwaitingSettlement;
        }
        else if (input.Agree && expansion is not null)
        {
            expansion = await ZoneExpansionRepository.LockAsync(db, expansion.Id, ct);
            await ZoneExpansionRepository.RequireInstallationAsync(db, expansion, now, ct);
            expansion.AcceptanceId = row.Id;
            expansion.Status = ZoneExpansionStatus.FinalQuote;
            NotifyAcceptance([actor], jobId, "Có thể lập báo giá chính thức cho Zone mới", $"Yêu cầu B13 #{expansion.Id}.", now);
        }
        else if (input.Agree && access.Request.RentalSupplementId is int supplement)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""SELECT "Id" FROM rental_supplements WHERE "Id" = {supplement} FOR UPDATE""", ct);
            var source = await db.Set<RentalSupplement>().SingleAsync(x => x.Id == supplement && x.OwnerId == actor, ct);
            if (source.Status != RentalSupplementStatus.ReadyForInstallation) throw new ConflictException("Yêu cầu không còn chờ nghiệm thu.");
            source.AcceptanceId = row.Id;
            source.Status = RentalSupplementStatus.WaitingRentalConfirmation;
            source.Revision++;
        }
        else if (input.Agree)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM electronic_rentals WHERE \"RequestId\" = {access.Request.Id} FOR UPDATE", ct);
            rental = await ElectronicRentalFlow.ByRequestAsync(db, access.Request.Id, ct);
            if (rental is not null)
            {
                if (ElectronicRentalFlow.IsSigned(rental)) rental.AcceptanceId = row.Id;
            }
        }
        row.Outcome = input.Agree ? InstallationAcceptanceOutcome.Accepted : InstallationAcceptanceOutcome.Disputed;
        row.DecidedAt = now;
        row.DecidedById = actor;
        row.ConfirmationText = !input.Agree ? null : sample ? SampleAcceptanceStatement : AcceptanceStatement;
        row.CustomerNote = note;
        row.OtherIssue = input.OtherIssue;
        row.AffectedSerialIds = serials;
        row.ImagesJson = Write(photos);
        access.Job.Status = !input.Agree ? InstallationJobStatus.AWAITING_ACCEPTANCE_RESOLUTION
            : isCrop || expansion is not null || rental?.AcceptanceId == row.Id || access.Request.RentalSupplementId.HasValue
                ? InstallationJobStatus.AWAITING_RENTAL_BALANCE : InstallationJobStatus.AWAITING_CONTRACT_CONFIRMATION;
        access.Job.Revision++;
        var admins = await WorkflowNotifications.RecipientsForRoleAsync(db, RoleNames.FarmAdministrator, ct);
        NotifyAcceptance(admins, jobId, input.Agree ? "Khách hàng đã nghiệm thu lắp đặt" : Complaint,
            input.Agree ? isCrop ? "Khách hàng đã nghiệm thu công tác chuyển cây. Chờ chốt chi phí."
                : expansion is not null ? "Khách hàng đã nghiệm thu Zone mới. Chờ báo giá chính thức."
                : rental?.AcceptanceId == row.Id
                ? sample ? "Đã nghiệm thu báo cáo mẫu. Theo dõi thanh toán thật trên hợp đồng. Chưa cấp quyền vận hành."
                    : "Khách hàng đã nghiệm thu. Mở hợp đồng để theo dõi thanh toán và kích hoạt dịch vụ."
                : "Khách hàng đã nghiệm thu. Hồ sơ chờ xác nhận hợp đồng."
                : "Vui lòng xem và xử lý phản ánh của khách hàng.", now);
        if (input.Agree && rental is { BalanceVnd: > 0 } && rental.AcceptanceId == row.Id)
            NotifyAcceptance([actor], jobId, "Có thể thanh toán tiền thuê còn lại",
                sample ? $"HĐ-{rental.Id} dùng báo cáo mẫu. Thanh toán qua PayOS sẽ thu tiền thật và không kích hoạt dịch vụ." :
                    $"Hợp đồng HĐ-{rental.Id} đã đủ điều kiện thanh toán số tiền thuê còn lại.", now);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        if (rental is not null && rental.AcceptanceId == row.Id)
        {
            await transaction.DisposeAsync();
            if (rental.BalanceVnd == 0)
                await ElectronicRentalRepository.TryActivateAsync(db, rental.Id, now, ct);
            else
                await rentals.TryCheckoutAfterAcceptanceAsync(actor, rental.Id, payOs, ct);
        }
    }

    public async Task ResolveAcceptanceAsync(int jobId, int actor, AcceptanceResolution input, DateTimeOffset now, CancellationToken ct)
    {
        var note = input.Note?.Trim();
        if (note is not { Length: > 0 and <= 2000 } || input.Mode is not ("Remote" or "OnSite"))
            throw new ValidationException("Chọn cách xử lý và nhập nội dung cần kiểm tra, tối đa 2.000 ký tự.");
        var remote = input.Mode == "Remote";
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var access = await AcceptanceAccessAsync(jobId, actor, true, ct);
        if (!access.Admin) throw AccessDeniedException.OutsideScope();
        var row = await Acceptances.Where(x => x.JobId == jobId).OrderByDescending(x => x.ReportRevision).FirstOrDefaultAsync(ct);
        if (access.Job.Status != InstallationJobStatus.AWAITING_ACCEPTANCE_RESOLUTION || access.Job.Revision != input.ExpectedRevision ||
            row is null || row.Id != input.RoundId || row.Outcome != InstallationAcceptanceOutcome.Disputed || row.Resolution is not null)
            throw new ConflictException("Phản ánh đã xử lý hoặc nhiệm vụ đã thay đổi.");
        row.Resolution = remote ? InstallationAcceptanceResolution.Remote : InstallationAcceptanceResolution.OnSite;
        row.ResolvedAt = now;
        row.ResolvedById = actor;
        row.ResolutionNote = note;
        access.Job.Status = remote ? InstallationJobStatus.REWORK : InstallationJobStatus.WAITING_SUPPLEMENT;
        access.Job.Revision++;
        NotifyAcceptance([access.Job.TechnicianId], jobId, "Cần xử lý phản ánh nghiệm thu",
            remote ? "Kiểm tra từ xa theo nội dung Admin yêu cầu." : "Admin yêu cầu xử lý tại trang trại. Theo dõi lịch chuyến bổ sung.", now);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<bool> CanConfigureRemotelyAsync(InstallationJob job, int serialId, CancellationToken ct)
    {
        var row = await RemoteResolutionAsync(job, ct);
        return row is not null && (row.OtherIssue || row.AffectedSerialIds.Contains(serialId));
    }

    private async Task<InstallationAcceptance?> RemoteResolutionAsync(InstallationJob job, CancellationToken ct)
    {
        if (job.Status != InstallationJobStatus.REWORK) return null;
        var row = await Acceptances.AsNoTracking().Where(x => x.JobId == job.Id).OrderByDescending(x => x.ReportRevision).FirstOrDefaultAsync(ct);
        return row is { Outcome: InstallationAcceptanceOutcome.Disputed, Resolution: InstallationAcceptanceResolution.Remote } ? row : null;
    }
}
