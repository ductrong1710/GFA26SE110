using System.Text.Json;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.CropFlex;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ConsultationRepository : IOnlineReportRepository
{
    private static readonly JsonSerializerOptions ReportJson = new(JsonSerializerDefaults.Web);

    public Task<bool> IsZoneExpansionAsync(int consultationId, CancellationToken ct) =>
        db.Set<RentalZoneExpansion>().AnyAsync(x => x.ConsultationId == consultationId, ct);

    public Task<bool> IsCropConversionAsync(int consultationId, CancellationToken ct) =>
        db.Set<CropConversion>().AnyAsync(x => x.ConsultationId == consultationId, ct);

    public Task<int?> GetCropConversionIdAsync(int id, CancellationToken ct) =>
        db.Set<CropConversion>().Where(x => x.ConsultationId == id).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);

    public async Task<ReportCropFlexPolicy> CropFlexPolicyAsync(int consultationId, int actor, CancellationToken ct)
    {
        var lead = await db.Consultations.AsNoTracking()
            .Include(x => x.History.Where(entry => entry.Action == ConsultationAction.PROCESSING_CHANNEL_SELECTED).OrderBy(entry => entry.Id))
            .SingleOrDefaultAsync(x => x.Id == consultationId, ct)
            ?? throw new NotFoundException("Consultation not found.");
        await AuthorizeReportAsync(actor, lead, true, false, ct);
        var adjustment = await OpenAdjustmentAsync(consultationId, ct);
        if (adjustment?.Status != RentalAdjustmentStatus.ADJUSTING)
            await EnsureReportReadyAsync(lead, submitting: false, ct);
        else if (lead.Status != ConsultationStatus.IN_PROGRESS)
            throw new ConflictException("Hồ sơ điều chỉnh không còn đang xử lý.");
        var status = await db.Set<OnlineConsultationReport>().Where(x => x.ConsultationId == consultationId)
            .OrderByDescending(x => x.Revision).Select(x => (OnlineReportStatus?)x.Status).FirstOrDefaultAsync(ct);
        if (status is OnlineReportStatus.Pending or OnlineReportStatus.Approved)
            throw new ConflictException("Phiên bản đã gửi đang bị khóa.");
        var policy = await cropFlexPolicies.CurrentAsync(ct);
        return new(policy.Id, policy.VersionCode, policy.EffectiveAt, policy.Packages.Basic, policy.Packages.Standard, policy.Packages.Premium);
    }

    private async Task EnsureReportReadyAsync(Consultation lead, bool submitting, CancellationToken ct)
    {
        var visits = await db.Set<SiteVisitProposal>().AsNoTracking().Include(x => x.Payment).Include(x => x.PayOsTransactions)
            .Where(x => x.ConsultationId == lead.Id).OrderBy(x => x.Revision).ToListAsync(ct);
        var visit = visits.LastOrDefault();
        var online = lead.ProcessingChannel == "ONLINE" && visit?.ReviewStatus is not ("PENDING" or "RETURNED");
        var onSite = visit is not null && SiteVisitService.CanRecordOnSiteSurvey(lead, visit, visits) &&
            (!submitting || visit.WorkIssue is null) && visit.WorkStatus is ("SURVEYING" or "COMPLETED" or "WAITING_RETURN" or "RETURNING");
        if (lead.Status != ConsultationStatus.IN_PROGRESS || !(online || onSite))
            throw new ConflictException("Bạn chưa hoàn thành quy trình khảo sát tại vườn hoặc hồ sơ chưa sẵn sàng lập báo cáo.");
    }

    public async Task<OnlineReportResponse[]> ListAsync(int consultationId, int actor, CancellationToken ct, int? focusReportId = null)
    {
        var lead = await db.Consultations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == consultationId, ct)
            ?? throw new NotFoundException("Consultation not found.");
        var admin = await AuthorizeReportAsync(actor, lead, false, false, ct);
        var reports = db.Set<OnlineConsultationReport>().AsNoTracking().Where(x => x.ConsultationId == consultationId
            && (!admin || x.Status != OnlineReportStatus.Draft));
        OnlineReportHistoryItem[]? history = null;
        if (focusReportId is int focus)
        {
            history = await reports.OrderByDescending(x => x.Revision)
                .Select(x => new OnlineReportHistoryItem(x.Id, x.Revision, x.Status.ToString(), x.SubmittedAt, x.ReviewedAt, x.ReviewNote))
                .ToArrayAsync(ct);
            var latestId = history.FirstOrDefault()?.Id;
            reports = reports.Where(x => x.Id == focus || x.Id == latestId);
        }
        var rows = await reports.OrderByDescending(x => x.Revision).ToArrayAsync(ct);
        var names = await GetParticipantNamesAsync(rows.Select(x => x.EngineerId).Distinct().ToArray(), ct);
        var ids = rows.Where(x => x.Status == OnlineReportStatus.Approved).Select(x => x.Id).ToArray();
        var approved = ids.Length == 0 ? [] : await db.InstallationReports.AsNoTracking()
            .Where(x => x.Approved == true && x.FieldSnapshotJson != null && x.Job.InstallationRequest.ProposalId != null &&
                x.Job.InstallationRequest.Proposal.SourceReportId.HasValue && ids.Contains(x.Job.InstallationRequest.Proposal.SourceReportId.Value))
            .OrderByDescending(x => x.ReviewedAt).ThenByDescending(x => x.Id)
            .Select(x => new { SourceId = x.Job.InstallationRequest.Proposal.SourceReportId!.Value, x.Id, x.FieldSnapshotJson }).ToArrayAsync(ct);
        var bySource = new Dictionary<int, SurveyVerificationView>();
        foreach (var item in approved)
        {
            if (bySource.ContainsKey(item.SourceId)) continue;
            using var snapshot = JsonDocument.Parse(item.FieldSnapshotJson!);
            if (snapshot.RootElement.TryGetProperty("verification", out var value) && value.ValueKind == JsonValueKind.Object &&
                value.Deserialize<SurveyVerificationView>(ReportJson) is { } results)
                bySource[item.SourceId] = results with { ReportId = item.Id };
        }
        return rows.Select(x => ReportResponse(x, names.GetValueOrDefault(x.EngineerId, "")) with
        { ApprovedVerification = bySource.GetValueOrDefault(x.Id), History = x.Id == focusReportId ? history : null }).ToArray();
    }

    public async Task<OnlineReportResponse> ChangeAsync(int consultationId, int actor, int expectedVersion, int? expectedProcessingVersion,
        OnlineReportContent? content, ReviewOnlineReport? review, Func<OnlineReportContent, OnlineReportContent>? submit, CancellationToken ct, bool confirmCurrentPrices = false)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actor} FOR SHARE").SingleOrDefaultAsync(ct);
        var lead = await LockAsync(consultationId, ct);
        await AuthorizeReportAsync(actor, lead, true, review is not null, ct);
        var expansionId = await db.Set<RentalZoneExpansion>().Where(x => x.ConsultationId == consultationId).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);
        var expansion = expansionId is int key ? await ZoneExpansionRepository.LockAsync(db, key, ct) : null;
        if (expansion is not null) ZoneExpansionRepository.RequireContract(expansion, clock.GetUtcNow());
        var conversion = await db.Set<CropConversion>().SingleOrDefaultAsync(x => x.ConsultationId == consultationId, ct);
        if (conversion is not null && conversion.Status != CropConversionStatus.Consulting)
            throw new ConflictException("Yêu cầu chuyển đổi không còn ở bước khảo sát.");
        var adjustment = await OpenAdjustmentAsync(consultationId, ct);
        string? channel = null;
        if (review is null || adjustment != null)
        {
            await LoadProcessingHistoryAsync(lead, ct);
            if ((expectedProcessingVersion ?? 0) != lead.ProcessingVersion)
                throw new ConflictException("Hồ sơ đã được cập nhật ở một phiên làm việc khác. Vui lòng tải lại dữ liệu.");
            channel = lead.ProcessingChannel;
            if (adjustment is null) await EnsureReportReadyAsync(lead, submit is not null, ct);
        }

        var row = await db.Set<OnlineConsultationReport>().Where(x => x.ConsultationId == consultationId)
            .OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);
        if (expectedVersion != (row?.Version ?? 0)) throw new ConflictException("Báo cáo đã thay đổi. Hãy tải lại.");
        var now = clock.GetUtcNow();
        if (adjustment != null)
        {
            if (lead.Status != ConsultationStatus.IN_PROGRESS || row is null || row.Id != adjustment.DraftReportId ||
                (review is null ? row.EngineerId != actor || adjustment.Status != RentalAdjustmentStatus.ADJUSTING
                    : adjustment.Status != RentalAdjustmentStatus.WAITING_REVIEW))
                throw new ConflictException("Báo cáo điều chỉnh đã thay đổi hoặc không thuộc bước xử lý hiện tại.");
            if (submit is not null || review?.Approve == true)
                await EnsureAdjustmentAssignmentAsync(lead, adjustment, adjustment.Status, ct);
        }
        if (content is not null)
        {
            if (row is { Status: OnlineReportStatus.Pending or OnlineReportStatus.Approved })
                throw new ConflictException("Phiên bản đã gửi đang bị khóa.");
            var previous = row is null || string.IsNullOrEmpty(row.ContentJson) ? null : ReadContent(row);
            if (row is null || row.Status == OnlineReportStatus.Returned)
            {
                row = new OnlineConsultationReport { ConsultationId = consultationId, EngineerId = actor,
                    Revision = (row?.Revision ?? 0) + 1, Version = expectedVersion, CreatedAt = now };
                db.Add(row);
            }
            row.EngineerId = actor;
            if (expansion is not null) content = ExpansionSurvey(content, expansion);
            if (conversion is not null) content = await ConversionSurveyAsync(content, conversion, ct);
            var draft = content with
            {
                DraftStep = content.DraftStep is >= 0 and <= 2 ? content.DraftStep : 0,
                DraftSavedAt = now
            };
            if (draft.FarmDevices is { Devices.Length: > 0 })
                draft = await CaptureFarmDeviceProposalAsync(draft, ct, requireComplete: false);
            row.ContentJson = JsonSerializer.Serialize(adjustment is null
                ? TechnicalContent(StampFieldPoints(draft, previous, actor), channel!)
                : await SaveAdjustmentContentAsync(adjustment, previous!, draft, ct, confirmCurrentPrices), ReportJson);
            if (adjustment != null && adjustment.DraftReportId != row.Id)
            {
                await db.SaveChangesAsync(ct);
                adjustment.DraftReportId = row.Id;
                adjustment.UpdatedAt = now;
            }
        }
        else if (submit is not null)
        {
            if (row is not { Status: OnlineReportStatus.Draft })
                throw new ConflictException("Chỉ có thể gửi bản nháp hiện tại.");
            var savedDraft = ReadContent(row);
            if (expansion is not null)
            {
                savedDraft = ExpansionSurvey(savedDraft, expansion);
                if (savedDraft.Zones.Length == 1)
                    await ZoneExpansionRepository.ValidateBoundaryAsync(db, expansion, savedDraft.Zones[0].Boundary, ct);
            }
            if (adjustment != null && !savedDraft.RentalPricesConfirmed)
                throw new ConflictException("Cần xác nhận giá thuê và chính sách CropFlex hiện hành trước khi gửi.");
            var submittedContent = submit(savedDraft with { SurveyChannel = adjustment is null ? channel : savedDraft.SurveyChannel });
            submittedContent = await CaptureRecommendationProductsAsync(submittedContent, ct, expansion);
            if (submittedContent.RentalPlanVersion > 0 || submittedContent.Zones.Any(zone => zone.CropFlex is not null))
                submittedContent = await CaptureCropFlexAsync(submittedContent, ct);
            if (submittedContent.VerificationVersion > 0)
                ProposedDevicePlacement.Validate(submittedContent, requireCompletePlacement: false);
            SensorConnectionPlanning.Validate(submittedContent);
            if (submittedContent.FarmDevices is not null)
                submittedContent = await CaptureFarmDeviceProposalAsync(submittedContent, ct, requireComplete: true);
            row.ContentJson = JsonSerializer.Serialize(TechnicalContent(submittedContent, (adjustment is null ? channel : submittedContent.SurveyChannel)!), ReportJson);
            row.Status = OnlineReportStatus.Pending;
            row.SubmittedAt = now;
            if (adjustment != null)
            {
                adjustment.Status = RentalAdjustmentStatus.WAITING_REVIEW;
                adjustment.UpdatedAt = now;
            }
            var visit = await db.Set<SiteVisitProposal>().Where(x => x.ConsultationId == consultationId)
                .OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);
            if (adjustment is null && channel == "ON_SITE" && visit is { WorkStatus: "SURVEYING", ArrivedAt: not null })
            {
                visit.SurveyCompletedAt = now;
                if (visit.SurveyDurationMinutes is > 0 && visit.ReturnDurationSeconds is > 0 && visit.ExpectedReturnAt.HasValue)
                {
                    visit.WorkStatus = "WAITING_RETURN";
                }
                else
                {
                    if (!await LegacyTrips().AnyAsync(legacy => legacy.Id == visit.Id, ct))
                        throw new ConflictException("Chuyến công tác thiếu kế hoạch khảo sát hoặc quay về.");
                    visit.WorkStatus = "COMPLETED";
                    lead.History.Add(new() { Action = ConsultationAction.SITE_VISIT_COMPLETED, Status = lead.Status,
                        UserId = actor, CreatedAt = now, Notes = visit.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture) });
                }
            }
            lead.History.Add(new() { Action = ConsultationAction.SURVEY_REPORT_SUBMITTED, Status = lead.Status,
                UserId = actor, CreatedAt = now, Notes = $"{row.Revision}:{row.Version + 1}" });
            await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Báo cáo khảo sát chờ duyệt",
                $"Yêu cầu #{consultationId}, phiên bản {row.Revision}.", now, ct);
        }
        else
        {
            if (row is not { Status: OnlineReportStatus.Pending } || review is null)
                throw new ConflictException("Chỉ có thể xử lý báo cáo đang chờ duyệt.");
            if (row.EngineerId == actor) throw AccessDeniedException.OutsideScope();
            if (review.Approve && ReadContent(row) is { } approvedContent)
            {
                if (approvedContent.RentalPlanVersion > 0) await EnsureApprovedStockAsync(approvedContent, ct);
                else SensorConnectionPlanning.Validate(await CaptureLegacyHardwareAsync(approvedContent, ct));
            }
            row.Status = review.Approve ? OnlineReportStatus.Approved : OnlineReportStatus.Returned;
            row.ReviewerId = actor;
            row.ReviewedAt = now;
            row.ReviewNote = review.Note;
            lead.History.Add(new() { Action = review.Approve ? ConsultationAction.SURVEY_REPORT_APPROVED : ConsultationAction.SURVEY_REPORT_RETURNED,
                Status = lead.Status, UserId = actor, CreatedAt = now, Notes = $"{row.Revision}:{row.Version + 1} · {review.Note}" });
            if (review.Approve)
            {
                if (adjustment != null && review.ExpectedDepositPolicyVersionId is not > 0)
                    throw new ConflictException("Tải lại và xác nhận tỷ lệ đặt cọc hiện hành trước khi duyệt.");
                if (conversion is null)
                    await MaterializeApprovedSurveyAsync(lead, row, actor, now, ct, adjustment,
                        adjustment is null ? null : review.ExpectedDepositPolicyVersionId, expansion);
                else
                    conversion.Status = CropConversionStatus.Planning;
            }
            if (adjustment != null)
            {
                adjustment.Status = review.Approve ? RentalAdjustmentStatus.COMPLETED : RentalAdjustmentStatus.ADJUSTING;
                adjustment.UpdatedAt = now;
            }
            await WorkflowNotifications.AddForUserAsync(db, row.EngineerId,
                review.Approve ? "Báo cáo khảo sát đã được duyệt" : "Báo cáo khảo sát cần chỉnh sửa",
                $"Yêu cầu #{consultationId}, phiên bản {row.Revision}. {review.Note}", now, ct);
        }
        row.Version++;
        await db.SaveChangesAsync(ct);
        var name = await db.Users.Where(x => x.Id == row.EngineerId).Select(x => x.FullName).SingleAsync(ct);
        await transaction.CommitAsync(ct);
        return ReportResponse(row, name);
    }

    public async Task MaterializeExistingApprovedRentalAsync(int consultationId, int reportId, int actor, CancellationToken ct)
    {
        if (await IsZoneExpansionAsync(consultationId, ct) || await IsCropConversionAsync(consultationId, ct))
            throw new ConflictException("Hồ sơ này không sử dụng luồng đặt cọc.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actor} FOR SHARE").SingleOrDefaultAsync(ct);
        var lead = await LockAsync(consultationId, ct);
        await AuthorizeReportAsync(actor, lead, true, true, ct);
        var report = await db.Set<OnlineConsultationReport>().Where(row => row.ConsultationId == consultationId)
            .OrderByDescending(row => row.Revision).FirstOrDefaultAsync(ct);
        if (report is not { Status: OnlineReportStatus.Approved, ReviewedAt: not null, ReviewerId: not null } ||
            report.Id != reportId || ReadContent(report).RentalPlanVersion <= 0)
            throw new ConflictException("Chỉ có thể đồng bộ phương án từ báo cáo thuê đã duyệt mới nhất.");
        if (await db.DeviceProposals.AnyAsync(proposal => proposal.SourceReportId == report.Id && proposal.Status == ProposalStatus.SUPERSEDED, ct))
            throw new ConflictException("Phương án thuê đã được thay thế.");
        if (!await db.DeviceProposals.AnyAsync(proposal => proposal.SourceReportId == report.Id, ct))
        {
            await EnsureRentalMaterializationAllowedAsync(consultationId, ct);
            var candidates = await db.FarmSurveys.Include(survey => survey.Zones.OrderBy(zone => zone.Id))
                .Where(survey => survey.ConsultationId == consultationId && survey.EngineerId == report.EngineerId &&
                    survey.CreatedAt == report.ReviewedAt).Take(2).ToArrayAsync(ct);
            var content = ReadContent(report);
            if (candidates.Length != 1 || !candidates[0].Zones.Select(zone => zone.Name)
                .SequenceEqual(content.Zones.Select(zone => zone.Name), StringComparer.Ordinal))
                throw new ConflictException("Không xác định được duy nhất khảo sát nguồn của báo cáo đã duyệt.");
            await MaterializeApprovedRentalAsync(lead, report, content, candidates[0], actor, clock.GetUtcNow(), ct);
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
    }

    public async Task InitializeRentalHoldAsync(int consultationId, int proposalId, int actor, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actor} FOR SHARE").SingleOrDefaultAsync(ct);
        var lead = await LockAsync(consultationId, ct);
        await AuthorizeReportAsync(actor, lead, true, true, ct);
        var proposal = await db.DeviceProposals.SingleOrDefaultAsync(row => row.Id == proposalId &&
            row.ConsultationId == consultationId, ct) ?? throw new NotFoundException("Không tìm thấy phương án thuê.");
        if (await IsZoneExpansionAsync(consultationId, ct) || await IsCropConversionAsync(consultationId, ct) ||
            proposal.Status != ProposalStatus.WAITING_DEPOSIT || proposal.SourceReportId is not int reportId ||
            proposal.ApprovedRentalZonesJson is null ||
            !await db.Set<OnlineConsultationReport>().AnyAsync(report => report.Id == reportId &&
                report.ConsultationId == consultationId && report.Status == OnlineReportStatus.Approved, ct))
            throw new ConflictException("Chỉ khởi tạo giữ kho cho phương án từ báo cáo đã duyệt đang chờ đặt cọc.");
        var hold = await db.Set<RentalStockHold>().SingleOrDefaultAsync(row => row.DeviceProposalId == proposalId && row.Status != RentalStockHoldStatus.Released, ct);
        var farm = ReadApprovedFarmEquipment(proposal);
        if (hold is null)
        {
            var zones = JsonSerializer.Deserialize<ApprovedRentalZone[]>(proposal.ApprovedRentalZonesJson, ReportJson)!;
            await RentalStock.HoldAsync(db, proposal, zones, clock.GetUtcNow(), ct, farm);
            await db.SaveChangesAsync(ct);
            hold = await db.Set<RentalStockHold>().SingleAsync(row => row.DeviceProposalId == proposalId && row.Status != RentalStockHoldStatus.Released, ct);
        }
        if (!await db.Set<RentalDeposit>().AnyAsync(row => row.HoldId == hold.Id, ct))
        {
            var policy = await RentalDepositPolicyRepository.LockCurrentAsync(db, ct);
            var zones = JsonSerializer.Deserialize<ApprovedRentalZone[]>(proposal.ApprovedRentalZonesJson, ReportJson)!;
            var deposit = RentalDepositCalculator.Establish(policy, zones, clock.GetUtcNow(), farm);
            deposit.HoldId = hold.Id;
            db.Add(deposit);
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
    }

    private async Task EnsureRentalMaterializationAllowedAsync(int consultationId, CancellationToken ct, bool fromAdjustment = false)
    {
        if (await db.DeviceProposals.AnyAsync(proposal => proposal.ConsultationId == consultationId &&
                ((proposal.SourceReportId != null && (!fromAdjustment || proposal.Status != ProposalStatus.SUPERSEDED)) || proposal.Status == ProposalStatus.DEPOSIT_CONFIRMED ||
                 proposal.Status == ProposalStatus.WAITING_ADMIN), ct) ||
            await db.InstallationRequests.AnyAsync(request => request.Proposal.ConsultationId == consultationId &&
                request.Status != InstallationRequestStatus.RETURNED, ct))
            throw new ConflictException("Hồ sơ đã có phương án thuê hoặc đã chuyển sang xử lý cọc hay lắp đặt.");
    }

    private async Task<OnlineReportContent> ConversionSurveyAsync(OnlineReportContent content, CropConversion conversion,
        CancellationToken ct)
    {
        if (content.Zones.Length != 1)
            throw new BusinessRuleException("Báo cáo chuyển đổi chỉ gồm khu vực đang thuê.");
        var official = await db.Zones.Where(x => x.Id == conversion.ZoneId).Select(x => new
        {
            x.Name, x.BoundaryGeoJson, Farm = x.Farm.Name, FarmBoundary = x.Farm.BoundaryGeoJson
        }).SingleAsync(ct);
        var boundary = BoundaryGeometry.Deserialize(official.BoundaryGeoJson);
        var farmBoundary = BoundaryGeometry.Deserialize(official.FarmBoundary);
        return content with
        {
            FarmName = official.Farm, Address = conversion.Consultation.FarmLocation,
            Boundary = farmBoundary, PolygonAreaM2 = farmBoundary is null ? null : BoundaryGeometry.AreaSquareMeters(farmBoundary),
            FieldPoints = null, FieldClosure = null, BoundaryMethod = null, DraftEditor = null,
            Zones = [content.Zones[0] with
            {
                Name = official.Name, Crop = conversion.RequestedCrop, Boundary = boundary,
                PolygonAreaM2 = boundary is null ? null : BoundaryGeometry.AreaSquareMeters(boundary),
                FieldPoints = null, FieldClosure = null, BoundaryMethod = null, DeviceRecommendations = [],
                RentalMonths = null, MonthlyRentalTotalVnd = null, EstimatedRentalTotalVnd = null,
                CropFlex = null, CropFlexSnapshot = null
            }]
        };
    }

    private async Task MaterializeApprovedSurveyAsync(Consultation lead, OnlineConsultationReport report, int actor,
        DateTimeOffset now, CancellationToken ct, RentalAdjustment? adjustment = null, int? depositPolicyVersionId = null,
        RentalZoneExpansion? expansion = null)
    {
        // The report row is locked with its consultation, and review only accepts Pending rows,
        // so approval can be retried safely without creating duplicate surveys.
        var content = ReadContent(report);
        if (content.RentalPlanVersion > 0)
        {
            if (report.Status != OnlineReportStatus.Approved)
                throw new ConflictException("Báo cáo chưa được duyệt.");
            if (await db.DeviceProposals.AnyAsync(x => x.SourceReportId == report.Id, ct)) return;
            await EnsureRentalMaterializationAllowedAsync(lead.Id, ct, fromAdjustment: adjustment != null);
        }
        else if (await db.FarmSurveys.AnyAsync(x => x.ConsultationId == lead.Id && x.Revision == report.Revision, ct))
            return;
        var latestRevision = await db.FarmSurveys.Where(x => x.ConsultationId == lead.Id)
            .MaxAsync(x => (int?)x.Revision, ct) ?? 0;
        var survey = new FarmSurvey
        {
            ConsultationId = lead.Id,
            Revision = Math.Max(latestRevision + 1, report.Revision),
            EngineerId = report.EngineerId,
            FarmName = content.FarmName,
            FarmLocation = content.Address,
            FarmArea = content.DeclaredArea is decimal area
                ? content.AreaUnit == "m2" ? area / 10000m : area
                : content.PolygonAreaM2 is double polygonArea ? (decimal)(polygonArea / 10000d) : null,
            MonitoringNeeds = content.MonitoringNeeds?.Trim() is { Length: > 0 } needs
                ? needs
                : string.Join("; ", content.Zones.SelectMany(z => z.Monitoring ?? []).Distinct()),
            Notes = string.Join("\n", new[] { content.Description, content.Notes }.Where(x => !string.IsNullOrWhiteSpace(x))),
            CreatedAt = now,
            Zones = content.Zones.Select(zone => new SurveyZone
            {
                Name = zone.Name,
                Crop = zone.Crop,
                Symptoms = string.Join("\n", new[] { zone.CropCondition, zone.Problem, zone.Reason, zone.Notes }
                    .Where(x => !string.IsNullOrWhiteSpace(x))),
                InstallationLocation = string.Join(" · ", new[] { zone.Name, zone.Terrain, zone.PowerNotes }
                    .Where(x => !string.IsNullOrWhiteSpace(x)))
            }).ToList()
        };
        foreach (var image in EvidenceImages.Decode(content.Images))
            survey.Images.Add(new EvidenceImage { ContentType = image.ContentType, Content = image.Content });
        db.FarmSurveys.Add(survey);
        await db.SaveChangesAsync(ct);
        if (content.RentalPlanVersion > 0)
        {
            await MaterializeApprovedRentalAsync(lead, report, content, survey, actor, now, ct, holdStock: true, expectedDepositPolicyVersionId: depositPolicyVersionId, expansion: expansion);
            return;
        }
        var recommendations = content.Zones.SelectMany(zone => (zone.DeviceRecommendations ?? []).Where(item => item.PublicContentId.HasValue).Select(item => (Zone: zone, Item: item))).ToArray();
        if (recommendations.Length == 0 || await db.DeviceProposals.AnyAsync(x => x.ConsultationId == lead.Id, ct)) return;
        var products = await db.PublicContent.AsNoTracking().Where(x => recommendations.Select(r => r.Item.PublicContentId!.Value).Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, ct);
        var zoneIds = survey.Zones.ToDictionary(x => x.Name, x => x.Id, StringComparer.Ordinal);
        var proposal = new DeviceProposal
        {
            ConsultationId = lead.Id,
            SurveyId = survey.Id,
            Revision = (await db.DeviceProposals.Where(x => x.ConsultationId == lead.Id).MaxAsync(x => (int?)x.Revision, ct) ?? 0) + 1,
            CreatedByUserId = report.EngineerId,
            RentalMonths = content.RentalMonths!.Value,
            RequestedInstallationAt = content.RequestedInstallationAt!.Value,
            Notes = content.Notes,
            Status = ProposalStatus.DRAFT,
            CreatedAt = now
        };
        foreach (var (zone, item) in recommendations)
        {
            if (!products.TryGetValue(item.PublicContentId!.Value, out var product))
                throw new FluentValidation.ValidationException("Không tìm thấy thiết bị đề xuất đã gửi trong báo cáo.");
            proposal.Lines.Add(new ProposalLine
            {
                SurveyZoneId = zoneIds[zone.Name],
                PublicContentId = product.Id,
                PriceRevision = item.PriceRevision ?? product.Revision,
                MonthlyRentVnd = item.MonthlyRentVnd ?? product.EstimatedMonthlyRentVnd,
                ProductName = item.ProductName ?? product.Title,
                DeviceType = item.ProductName ?? product.Title,
                Quantity = item.Quantity,
                InstallationLocation = string.IsNullOrWhiteSpace(item.InstallationLocation) ? zone.Name : item.InstallationLocation.Trim()
            });
        }
        db.DeviceProposals.Add(proposal);
        lead.History.Add(new() { Action = ConsultationAction.PROPOSAL_CREATED, Status = lead.Status, UserId = actor,
            CreatedAt = now, Notes = $"Proposal revision {proposal.Revision} created from approved survey report." });
        await db.SaveChangesAsync(ct);
    }

    private static ApprovedRentalFarm? ReadApprovedFarmEquipment(DeviceProposal proposal) =>
        proposal.ApprovedRentalFarmJson is { } json
            ? JsonSerializer.Deserialize<ApprovedRentalFarm>(json, ReportJson)
                ?? throw new ConflictException("Snapshot thiết bị cấp Farm không hợp lệ.")
            : null;

    private async Task MaterializeApprovedRentalAsync(Consultation lead, OnlineConsultationReport report,
        OnlineReportContent content, FarmSurvey survey, int actor, DateTimeOffset now, CancellationToken ct, bool holdStock = false, int? expectedDepositPolicyVersionId = null,
        RentalZoneExpansion? expansion = null)
    {
        if (content.FarmDevices is { Devices.Length: > 0 } && (farmRentalTesting?.Enabled != true || expansion is not null))
            throw new ConflictException("Luồng duyệt phương án có thiết bị cấp Farm chỉ khả dụng trong kiểm thử cô lập.");

        var proposal = new DeviceProposal
        {
            ConsultationId = lead.Id,
            SurveyId = survey.Id,
            SourceReportId = report.Id,
            SourceReportRevision = report.Revision,
            Revision = (await db.DeviceProposals.Where(x => x.ConsultationId == lead.Id)
                .MaxAsync(x => (int?)x.Revision, ct) ?? 0) + 1,
            CreatedByUserId = report.EngineerId,
            CreatedAt = now,
            RequestedInstallationAt = content.RequestedInstallationAt,
            Status = expansion is null ? ProposalStatus.WAITING_DEPOSIT : ProposalStatus.DRAFT,
            PlanConfirmedAt = report.ReviewedAt,
            PlanConfirmedByUserId = report.ReviewerId
        };
        // Both sequences originate from the same report in this transaction.
        var surveyZonesByKey = content.Zones.Zip(survey.Zones).ToDictionary(pair => pair.First.Key, pair => pair.Second);
        var zones = new List<ApprovedRentalZone>();
        foreach (var zone in content.Zones)
        {
            var term = expansion is null ? null : ExpansionTerm(expansion, content, now, zone.MonthlyRentalTotalVnd ?? 0);
            var surveyZone = surveyZonesByKey[zone.Key];
            var devices = new List<ApprovedRentalDevice>();
            foreach (var item in zone.DeviceRecommendations ?? [])
            {
                if (item.PublicContentId is not > 0 || item.InventoryDeviceTypeId is not > 0 ||
                    item.MonthlyRentVnd is not > 0 || item.PriceRevision is null || item.Quantity <= 0 ||
                    string.IsNullOrWhiteSpace(item.ProductName) || expansion is null && zone.RentalMonths is not (>= 1 and <= 12))
                    throw new ConflictException("Snapshot thiết bị trong báo cáo đã duyệt không đầy đủ.");
                var monthlyLine = item.Quantity * item.MonthlyRentVnd.Value;
                devices.Add(new(item, term is null ? SafeRentalAmount(monthlyLine * zone.RentalMonths!.Value, zone.Name)
                    : SupplementRent.Calculate(term.Start, term.End, monthlyLine).AmountVnd));
                proposal.Lines.Add(new ProposalLine
                {
                    SurveyZoneId = surveyZone.Id,
                    PublicContentId = item.PublicContentId,
                    ProductName = item.ProductName,
                    DeviceType = item.ProductName.Length <= 150 ? item.ProductName : item.ProductName[..150],
                    PriceRevision = item.PriceRevision,
                    MonthlyRentVnd = item.MonthlyRentVnd,
                    Quantity = item.Quantity,
                    InstallationLocation = string.IsNullOrWhiteSpace(item.InstallationLocation) ? zone.Name : item.InstallationLocation.Trim()
                });
            }
            var monthly = SafeRentalAmount(devices.Sum(device => device.Snapshot.MonthlyRentVnd!.Value * device.Snapshot.Quantity), zone.Name);
            var rental = term?.Price.AmountVnd ?? SafeRentalAmount(devices.Sum(device => device.TermTotalVnd), zone.Name);
            var flex = term is null ? zone.CropFlexSnapshot : ZoneExpansionRepository.RepriceCropFlex(zone.CropFlexSnapshot, rental);
            if (zone.MonthlyRentalTotalVnd != monthly || term is null && (zone.EstimatedRentalTotalVnd != rental ||
                flex is { } cropFlex && (cropFlex.RentalBaseVnd != rental || cropFlex.ZoneTotalVnd != rental + cropFlex.EnrollmentFeeVnd)))
                throw new ConflictException("Tổng tiền trong snapshot báo cáo không nhất quán.");
            zones.Add(new(zone.Key, surveyZone.Id, zone.Name, zone.RentalMonths, monthly, rental, flex, devices));
        }
        ApprovedRentalFarm? shared = null;
        if (content.FarmDevices is { Devices.Length: > 0 } farm)
        {
            shared = RentalDepositCalculator.PriceFarmAssets(zones, farm.Devices);
            if (farm.LandingPoints.Length > 0 || farm.GatewayMounts.Length > 0)
                ProposedDevicePlacement.ValidateFarmAssets(shared, farm.LandingPoints, farm.GatewayMounts);
            foreach (var line in shared.Devices)
            {
                var item = line.Snapshot;
                var title = item.ProductName ?? throw new ConflictException("Snapshot thiết bị cấp Farm thiếu tên sản phẩm.");
                proposal.Lines.Add(new ProposalLine
                {
                    EquipmentScope = "FARM", PublicContentId = item.PublicContentId, ProductName = title,
                    DeviceType = title.Length <= 150 ? title : title[..150], PriceRevision = item.PriceRevision,
                    MonthlyRentVnd = item.MonthlyRentVnd, Quantity = item.Quantity, InstallationLocation = ""
                });
            }
            proposal.ApprovedRentalFarmJson = JsonSerializer.Serialize(shared, ReportJson);
        }
        SafeRentalAmount(zones.Sum(zone => zone.TotalVnd) + (shared?.RentalTotalVnd ?? 0), "toàn phương án");
        proposal.ApprovedRentalZonesJson = JsonSerializer.Serialize(zones, ReportJson);
        if (expansion is not null)
            await ZoneExpansionRepository.CreateEstimateAsync(db, expansion, proposal, zones.Single(), content.Zones.Single().Boundary, now, ct);
        else if (holdStock)
        {
            var policy = await RentalDepositPolicyRepository.LockCurrentAsync(db, ct);
            if (expectedDepositPolicyVersionId is int expected && policy.Id != expected)
                throw new ConflictException("Chính sách đặt cọc đã thay đổi. Tải lại số tiền dự kiến trước khi duyệt.");
            var hold = await RentalStock.HoldAsync(db, proposal, zones, now, ct, shared);
            var deposit = RentalDepositCalculator.Establish(policy, zones, now, shared);
            deposit.Hold = hold;
            db.Add(deposit);
        }
        else db.DeviceProposals.Add(proposal);
        lead.History.Add(new() { Action = ConsultationAction.PROPOSAL_CREATED, Status = lead.Status, UserId = actor,
            CreatedAt = now, Notes = $"Rental proposal created from approved report #{report.Id}, revision {report.Revision}." });
    }

    private async Task<OnlineReportContent> CaptureRecommendationProductsAsync(OnlineReportContent content, CancellationToken ct, RentalZoneExpansion? expansion = null)
    {
        if (content.RentalPlanVersion > 0) return await CaptureZoneRentalPlansAsync(content, ct, expansion);
        var ids = content.Zones.SelectMany(zone => zone.DeviceRecommendations ?? []).Where(x => x.PublicContentId.HasValue).Select(x => x.PublicContentId!.Value).Distinct().ToArray();
        if (ids.Length == 0) return await CaptureLegacyHardwareAsync(content, ct);
        var products = await db.PublicContent.AsNoTracking().Where(x => ids.Contains(x.Id) && x.Published && x.Available && x.AllowRental &&
            x.Kind == PublicContentKind.DEVICE && x.EstimatedMonthlyRentVnd > 0).ToDictionaryAsync(x => x.Id, ct);
        if (products.Count != ids.Length)
            throw new FluentValidation.ValidationException("Chỉ được đề xuất thiết bị đang công khai và có giá thuê theo tháng.");
        foreach (var item in content.Zones.SelectMany(zone => zone.DeviceRecommendations ?? []))
        {
            if (item.PublicContentId is not int id || !products.TryGetValue(id, out var product)) continue;
            if (item.PriceRevision is int revision && revision != product.Revision ||
                item.MonthlyRentVnd is decimal snapshot && snapshot != product.EstimatedMonthlyRentVnd)
                throw new ConflictException("Giá thuê đã thay đổi. Hãy kiểm tra và xác nhận giá mới trước khi lưu hoặc gửi báo cáo.");
        }
        return await CaptureLegacyHardwareAsync(content with { Zones = content.Zones.Select(zone => zone with
        {
            DeviceRecommendations = (zone.DeviceRecommendations ?? []).Select(item => item.PublicContentId is int id && products.TryGetValue(id, out var product)
                ? item with { ProductName = product.Title, PriceRevision = product.Revision, MonthlyRentVnd = product.EstimatedMonthlyRentVnd }
                : item).ToArray()
        }).ToArray() }, ct);
    }

    private async Task<OnlineReportContent> CaptureLegacyHardwareAsync(OnlineReportContent content, CancellationToken ct)
    {
        var ids = content.Zones.SelectMany(zone => zone.DeviceRecommendations ?? [])
            .Select(item => item.PublicContentId).OfType<int>().Distinct().ToArray();
        var profiles = await (from post in db.PublicContent.AsNoTracking()
            join type in db.Set<InventoryDeviceType>() on post.InventoryDeviceTypeId equals (int?)type.Id
            where ids.Contains(post.Id)
            select new { post.Id, type.DeploymentRole, type.DriverCode, type.SensorBoardCode })
            .ToDictionaryAsync(x => x.Id, ct);
        return content with { Zones = content.Zones.Select(zone => zone with
        {
            DeviceRecommendations = (zone.DeviceRecommendations ?? []).Select(item =>
            {
                var profile = item.PublicContentId is int id ? profiles.GetValueOrDefault(id) : null;
                return item with { DeploymentRole = profile?.DeploymentRole ?? item.DeploymentRole,
                    DriverCode = profile?.DriverCode, SensorBoardCode = profile?.SensorBoardCode };
            }).ToArray()
        }).ToArray() };
    }

    private async Task<OnlineReportContent> CaptureFarmDeviceProposalAsync(OnlineReportContent content, CancellationToken ct, bool requireComplete)
    {
        var farm = content.FarmDevices!;
        var ids = farm.Devices.Select(item => item.PublicContentId!.Value).Distinct().ToArray();
        var products = await (from post in db.PublicContent.AsNoTracking()
            join type in db.Set<InventoryDeviceType>() on post.InventoryDeviceTypeId equals (int?)type.Id
            where ids.Contains(post.Id) && post.Published && post.Available && post.AllowRental && post.EstimatedMonthlyRentVnd > 0 &&
                post.Kind == PublicContentKind.DEVICE && type.Active &&
                (type.DeploymentRole == "UAV" || type.DeploymentRole == "UAV_GATEWAY")
            select new { post.Id, post.Revision, post.EstimatedMonthlyRentVnd, type.Title, type.Sku, TypeId = type.Id, type.DeploymentRole })
            .ToDictionaryAsync(row => row.Id, ct);
        if (products.Count != ids.Length || ids.Length != farm.Devices.Length ||
            products.Values.Select(row => row.TypeId).Distinct().Count() != ids.Length)
            throw new ConflictException("Thiết bị cấp Farm phải là SKU UAV hoặc UAV Gateway đang cho thuê và không được trùng.");

        var devices = farm.Devices.Select(item =>
        {
            var product = products[item.PublicContentId!.Value];
            if (requireComplete && (item.PriceRevision != product.Revision || item.MonthlyRentVnd != product.EstimatedMonthlyRentVnd))
                throw new ConflictException($"Giá thuê {product.Title} đã thay đổi. Hãy tải lại giá và lưu bản nháp trước khi gửi.");
            return new OnlineReportDeviceRecommendation(product.Id, item.Quantity, null, product.Title, product.Revision,
                product.EstimatedMonthlyRentVnd, product.Sku, InventoryDeviceTypeId: product.TypeId, DeploymentRole: product.DeploymentRole);
        }).ToArray();
        ApprovedRentalFarm? pricing = null;
        if (requireComplete || (devices.Length > 0 && content.Zones.Length > 0 && content.Zones.All(zone => zone.RentalMonths is >= 1 and <= 12)))
        {
            pricing = RentalDepositCalculator.PriceFarmAssets(content.Zones.Select(zone =>
                new ApprovedRentalZone(zone.Key, 0, zone.Name, zone.RentalMonths, 0, 0, null, [])).ToArray(), devices);
            if (requireComplete && (farm.LandingPoints.Length > 0 || farm.GatewayMounts.Length > 0))
                ProposedDevicePlacement.ValidateFarmAssets(pricing, farm.LandingPoints, farm.GatewayMounts);
        }
        return content with { FarmDevices = farm with { Devices = devices, Pricing = pricing } };
    }

    private async Task<OnlineReportContent> CaptureZoneRentalPlansAsync(OnlineReportContent content, CancellationToken ct, RentalZoneExpansion? expansion = null)
    {
        var recommendations = content.Zones.SelectMany(zone => zone.DeviceRecommendations ?? [])
            .Concat(content.FarmDevices?.Devices ?? []).ToArray();
        if (recommendations.Any(x => x.PublicContentId is null))
            throw new FluentValidation.ValidationException("Chọn sản phẩm cho mọi thiết bị đề xuất.");
        var requested = recommendations.GroupBy(x => x.PublicContentId!.Value)
            .ToDictionary(group => group.Key, group => group.Sum(x => x.Quantity));
        var ids = requested.Keys.ToArray();
        var products = await (from post in db.PublicContent.AsNoTracking()
            join type in db.Set<InventoryDeviceType>() on post.InventoryDeviceTypeId equals (int?)type.Id
            where ids.Contains(post.Id) && post.Published && post.Available && post.AllowRental &&
                post.Kind == PublicContentKind.DEVICE && post.EstimatedMonthlyRentVnd > 0 && type.Active
            select new { post.Id, post.Revision, post.EstimatedMonthlyRentVnd, TypeId = type.Id,
                type.Title, type.Sku, type.MeasurementsJson, type.TechnicalSpecifications, type.DeploymentRole,
                type.DriverCode, type.SensorBoardCode })
            .ToDictionaryAsync(x => x.Id, ct);
        if (products.Count != ids.Length)
            throw new FluentValidation.ValidationException("Một hoặc nhiều sản phẩm đề xuất đã ngừng cung cấp.");
        var typeIds = products.Values.Select(product => product.TypeId).Distinct().ToArray();
        var stock = await RentalStock.Balances(db).Where(balance => typeIds.Contains(balance.TypeId))
            .ToDictionaryAsync(balance => balance.TypeId, ct);
        foreach (var group in requested.GroupBy(entry => products[entry.Key].TypeId))
        {
            var quantity = group.Sum(entry => entry.Value);
            var available = stock[group.Key].Available;
            var product = products[group.First().Key];
            if (quantity > available) throw RentalStock.Shortage(product.Title, product.Sku, quantity, available);
        }

        var zones = new List<OnlineReportZone>();
        foreach (var zone in content.Zones)
        {
            var items = zone.DeviceRecommendations ?? [];
            if (items.Select(x => x.PublicContentId).Distinct().Count() != items.Length)
                throw new FluentValidation.ValidationException([new($"zones.{zone.Key}.devices", "Kiểm tra các thiết bị đề xuất bị trùng.")]);
            if (expansion is null && items.Length > 0 && zone.RentalMonths is not (>= 1 and <= 12))
                throw new FluentValidation.ValidationException([new($"zones.{zone.Key}.rentalMonths", "Chọn thời hạn thuê là số nguyên từ 1 đến 12 tháng.")]);
            var captured = new List<OnlineReportDeviceRecommendation>();
            foreach (var item in items)
            {
                var product = products[item.PublicContentId!.Value];
                if (item.MonthlyRentVnd != product.EstimatedMonthlyRentVnd ||
                    item.PriceRevision is int priceRevision && priceRevision != product.Revision)
                    throw new ConflictException($"Giá thuê {product.Title} đã thay đổi. Hãy kiểm tra và xác nhận giá mới.");
                SafeRentalAmount(product.EstimatedMonthlyRentVnd!.Value, zone.Name);
                captured.Add(item with { ProductName = product.Title, Sku = product.Sku, MeasurementsJson = product.MeasurementsJson,
                    PriceRevision = product.Revision, MonthlyRentVnd = product.EstimatedMonthlyRentVnd,
                    TechnicalSpecifications = product.TechnicalSpecifications, InventoryDeviceTypeId = product.TypeId, DeploymentRole = product.DeploymentRole,
                    DriverCode = product.DriverCode, SensorBoardCode = product.SensorBoardCode });
            }
            var monthly = captured.Sum(x => x.Quantity * x.MonthlyRentVnd!.Value);
            zones.Add(zone with { DeviceRecommendations = captured.ToArray(), MonthlyRentalTotalVnd = SafeRentalAmount(monthly, zone.Name),
                EstimatedRentalTotalVnd = expansion is null ? SafeRentalAmount(monthly * (zone.RentalMonths ?? 0), zone.Name)
                    : ExpansionTerm(expansion, content, clock.GetUtcNow(), monthly).Price.AmountVnd });
        }
        return content with { Zones = zones.ToArray() };
    }

    private static OnlineReportContent ExpansionSurvey(OnlineReportContent content, RentalZoneExpansion expansion)
    {
        var farm = expansion.Consultation.Farm!;
        if (content.Zones.Length > 1 || content.FieldPoints is not null || content.FieldClosure is not null ||
            content.DraftEditor?.FieldBoundary?.Target == "farm" || content.DraftEditor?.BoundaryEdit?.Target == "farm")
            throw new ConflictException("Chỉ được thiết lập bản đồ cho một Zone mới.");
        var boundary = BoundaryGeometry.Deserialize(farm.BoundaryGeoJson)
            ?? throw new ConflictException("Trang trại chưa có ranh giới chính thức.");
        if (content.Boundary is not null && BoundaryGeometry.Serialize(content.Boundary) != BoundaryGeometry.Serialize(boundary))
            throw new ConflictException("Không thể chỉnh sửa ranh giới trang trại trong hồ sơ Zone mới.");
        return content with
        {
            FarmName = farm.Name, Address = farm.Description ?? expansion.Consultation.FarmLocation,
            Boundary = boundary, PolygonAreaM2 = BoundaryGeometry.AreaSquareMeters(boundary),
            Latitude = (double?)farm.Latitude, Longitude = (double?)farm.Longitude,
            IsZoneExpansion = true, Zones = content.Zones.Select(x => x with { RentalMonths = expansion.RequestedMonths }).ToArray()
        };
    }

    private static ZoneExpansionTerm.Term ExpansionTerm(RentalZoneExpansion expansion, OnlineReportContent content,
        DateTimeOffset now, decimal monthly)
    {
        var contract = ZoneExpansionRepository.RequireContract(expansion, now);
        var start = content.RequestedInstallationAt > now ? content.RequestedInstallationAt.Value : now;
        return ZoneExpansionTerm.Calculate(SupplementRent.VietnamDate(start), SupplementRent.VietnamDate(contract.EndAt),
            expansion.RequestedMonths, expansion.RequestedDays, monthly);
    }

    private static long SafeRentalAmount(decimal amount, string scope)
    {
        if (amount < 0 || amount > CropFlexCalculator.MaximumAmountVnd || amount != decimal.Truncate(amount))
            throw new FluentValidation.ValidationException([new("rentalTotal", $"Số tiền thuê hoặc tổng chi phí của {scope} phải là VNĐ nguyên và nằm trong giới hạn hệ thống.")]);
        return (long)amount;
    }

    private async Task<OnlineReportContent> CaptureCropFlexAsync(OnlineReportContent content, CancellationToken ct)
    {
        var paid = content.Zones.Where(zone => zone.CropFlex is { PackageCode: not "NONE" }).ToArray();
        foreach (var zone in paid)
            if (zone.CropFlex!.PolicyVersionId is not > 0 || zone.EstimatedRentalTotalVnd is not > 0 ||
                !content.IsZoneExpansion && zone.RentalMonths is not (>= 1 and <= 12))
                throw new FluentValidation.ValidationException([new($"zones.{zone.Key}.cropFlex", $"Cần thiết bị, thời hạn thuê và xác nhận chính sách CropFlex cho khu vực {zone.Name}.")]);

        // The consultation lock is already held. Admin policy updates only acquire the policy lock.
        var policy = paid.Length == 0 ? null : await cropFlexPolicies.CurrentForSubmissionAsync(ct);
        if (paid.Any(zone => zone.CropFlex!.PolicyVersionId != policy!.Id))
            throw new CropFlexVersionConflict();

        decimal reportTotal = 0;
        var zones = new List<OnlineReportZone>();
        foreach (var zone in content.Zones)
        {
            var rental = SafeRentalAmount(zone.EstimatedRentalTotalVnd ?? 0, zone.Name);
            var choice = zone.CropFlex;
            var terms = choice?.PackageCode switch
            {
                "BASIC" => policy!.Packages.Basic,
                "STANDARD" => policy!.Packages.Standard,
                "PREMIUM" => policy!.Packages.Premium,
                _ => null
            };
            CropFlexEnrollment enrollment;
            try { enrollment = terms is null ? new(0, 0, rental) : CropFlexCalculator.Enrollment(rental, terms); }
            catch (OverflowException)
            {
                throw new FluentValidation.ValidationException([new($"zones.{zone.Key}.cropFlex", $"Phí hoặc hạn mức CropFlex của khu vực {zone.Name} vượt giới hạn hệ thống.")]);
            }
            reportTotal += enrollment.ZoneTotal;
            zones.Add(zone with { CropFlex = null, CropFlexSnapshot = choice is null ? null : new(
                choice.PackageCode, terms is null ? null : policy!.Id, terms is null ? null : policy!.VersionCode,
                terms?.PackageRateBps ?? 0, terms?.SupportRateBps ?? 0, terms?.SupportMultiplier ?? 0,
                rental, enrollment.PackageFee, enrollment.SupportLimit, enrollment.ZoneTotal) });
        }
        SafeRentalAmount(reportTotal, "toàn báo cáo");
        return content with { Zones = zones.ToArray() };
    }

    private async Task EnsureApprovedStockAsync(OnlineReportContent content, CancellationToken ct)
    {
        var recommendations = content.Zones.SelectMany(zone => zone.DeviceRecommendations ?? []).ToArray();
        var ids = recommendations.Select(item => item.PublicContentId).Distinct().ToArray();
        var eligible = await db.PublicContent.AsNoTracking()
            .Where(x => ids.Contains(x.Id) && x.Kind == PublicContentKind.DEVICE && x.Published && x.Available &&
                x.AllowRental && x.EstimatedMonthlyRentVnd > 0 && x.InventoryDeviceTypeId != null)
            .ToDictionaryAsync(product => product.Id, product => product.InventoryDeviceTypeId, ct);
        foreach (var item in recommendations)
            if (item.PublicContentId is not int id || !eligible.TryGetValue(id, out var typeId) || typeId != item.InventoryDeviceTypeId)
                throw new ConflictException($"{item.ProductName} đã ngừng cung cấp hoặc đổi loại thiết bị. Hãy yêu cầu chỉnh sửa báo cáo.");
        var typeIds = recommendations.Concat(content.FarmDevices?.Devices ?? [])
            .Select(item => item.InventoryDeviceTypeId).OfType<int>().Distinct().ToArray();
        var hardware = (await RentalStock.LockTypesAsync(db, typeIds, ct)).ToDictionary(type => type.Id);
        foreach (var item in recommendations)
        {
            var type = hardware[item.InventoryDeviceTypeId!.Value];
            if (InstallationHardwareCatalog.CanonicalDriverCode(item.DriverCode) !=
                InstallationHardwareCatalog.CanonicalDriverCode(type.DriverCode) || item.SensorBoardCode != type.SensorBoardCode)
                throw new ConflictException($"Driver hoặc profile board của {item.ProductName} đã thay đổi. Hãy yêu cầu chỉnh sửa báo cáo.");
        }
        SensorConnectionPlanning.Validate(content);
    }

    private async Task<bool> AuthorizeReportAsync(int actor, Consultation lead, bool write, bool review, CancellationToken ct)
    {
        var roles = await db.UserRoles.Where(x => x.UserId == actor && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
        var admin = roles.Contains(RoleNames.FarmAdministrator);
        var assigned = roles.Contains(RoleNames.FarmEngineer) && lead.EngineerId == actor;
        if (!(review ? admin : write ? assigned : admin || assigned)) throw AccessDeniedException.OutsideScope();
        return admin && !assigned;
    }

    private OnlineReportContent TechnicalContent(OnlineReportContent content, string channel)
    {
        if (runtimeOptions is not { AllowSimulation: true } && HasSimulatedData(content))
            throw new FluentValidation.ValidationException("Nguồn tọa độ mô phỏng không được sử dụng trong môi trường production.");
        static bool HasFieldMetadata(FieldBoundaryPoint[]? points) =>
            points?.Any(point => point.Source is not ("DRAWN" or "UNVERIFIED") ||
                point.Accuracy is not null || point.GpsAccuracy is not null || point.CollectedAt is not null) == true;
        static bool HasFieldZone(OnlineReportZone? zone) => zone is not null &&
            (zone.Verification == "ON_SITE_OBSERVED" || HasFieldMetadata(zone.FieldPoints) || zone.FieldClosure is not null);
        var editor = content.DraftEditor;
        if (channel != "ON_SITE" && (content.Verification == "ON_SITE_OBSERVED" || HasFieldMetadata(content.FieldPoints) ||
            content.FieldClosure is not null || editor?.FieldBoundary is not null || HasFieldZone(editor?.Zone) ||
            HasFieldZone(editor?.DrawingZone) || HasFieldMetadata(editor?.BoundaryEdit?.Points) || content.Zones.Any(HasFieldZone)))
            throw new FluentValidation.ValidationException("Nguồn khảo sát thực tế chỉ được sử dụng sau khi hoàn thành khảo sát tại vườn.");
        if (content.VerifiedFarmChecks is { Length: > 0 } farmMarks && (channel != "ON_SITE" ||
                farmMarks.Distinct().Count() != farmMarks.Length ||
                farmMarks.Any(x => x is not ("boundary" or "address" or "crop" or "monitoring" or "conditions"))) ||
            content.Zones.Concat(new[] { editor?.Zone, editor?.DrawingZone }.OfType<OnlineReportZone>()).Any(zone =>
            zone.VerifiedChecks is { Length: > 0 } marks && (channel != "ON_SITE" || marks.Distinct().Count() != marks.Length ||
                marks.Any(x => x is not ("boundary" or "name" or "crop-type" or "growth" or "description" or "crop" or "power" or "terrain")))))
            throw new FluentValidation.ValidationException("Chỉ đánh dấu các mục được hỗ trợ khi khảo sát tại vườn.");
        return content with { SurveyChannel = channel };
    }

    private static bool HasSimulatedData(OnlineReportContent content)
    {
        static bool Points(FieldBoundaryPoint[]? points) =>
            points?.Any(point => point.Source == "SIMULATED") == true;
        static bool Simulated(FieldBoundaryPoint? point) => point?.Source == "SIMULATED";
        static bool Closure(FieldBoundaryClosure? closure) => Simulated(closure?.StartPoint) || Simulated(closure?.ClosingPoint);
        static bool Zone(OnlineReportZone? zone) => Points(zone?.FieldPoints) || Closure(zone?.FieldClosure);
        static bool Draft(FieldBoundaryDraft? draft) =>
            Points(draft?.Points) || Simulated(draft?.PendingPoint) || Closure(draft?.Closure);
        var editor = content.DraftEditor;
        return Points(content.FieldPoints) || Closure(content.FieldClosure) || content.Zones.Any(Zone) ||
            Zone(editor?.Zone) || Zone(editor?.DrawingZone) || Draft(editor?.FieldBoundary) || Draft(editor?.BoundaryEdit);
    }

    private static OnlineReportContent StampFieldPoints(OnlineReportContent content, OnlineReportContent? previous, int actor)
    {
        var known = (previous?.FieldPoints ?? []).Concat((previous?.Zones ?? []).SelectMany(zone => zone.FieldPoints ?? []))
            .Concat(previous?.DraftEditor?.Zone?.FieldPoints ?? [])
            .Concat(previous?.DraftEditor?.FieldBoundary?.Points ?? [])
            .ToLookup(point => point with { CollectorId = null });
        FieldBoundaryPoint[]? Stamp(FieldBoundaryPoint[]? points) => points?.Select(point =>
            point with { CollectorId = known[point with { CollectorId = null }].FirstOrDefault()?.CollectorId ?? actor }).ToArray();
        var editor = content.DraftEditor;
        return content with
        {
            FieldPoints = Stamp(content.FieldPoints),
            FieldClosure = content.FieldClosure is null ? null : content.FieldClosure with
            {
                StartPoint = Stamp([content.FieldClosure.StartPoint])![0],
                ClosingPoint = Stamp([content.FieldClosure.ClosingPoint])![0]
            },
            Zones = content.Zones.Select(zone => zone with
            {
                FieldPoints = Stamp(zone.FieldPoints),
                FieldClosure = zone.FieldClosure is null ? null : zone.FieldClosure with
                {
                    StartPoint = Stamp([zone.FieldClosure.StartPoint])![0],
                    ClosingPoint = Stamp([zone.FieldClosure.ClosingPoint])![0]
                }
            }).ToArray(),
            DraftEditor = editor is null ? null : editor with
            {
                Zone = editor.Zone is null ? null : editor.Zone with { FieldPoints = Stamp(editor.Zone.FieldPoints) },
                DrawingZone = editor.DrawingZone is null ? null : editor.DrawingZone with { FieldPoints = Stamp(editor.DrawingZone.FieldPoints) },
                FieldBoundary = editor.FieldBoundary is null ? null : editor.FieldBoundary with
                {
                    Points = Stamp(editor.FieldBoundary.Points)!,
                    PendingPoint = editor.FieldBoundary.PendingPoint is null
                        ? null
                        : Stamp([editor.FieldBoundary.PendingPoint])![0],
                    Closure = editor.FieldBoundary.Closure is null ? null : editor.FieldBoundary.Closure with
                    {
                        StartPoint = Stamp([editor.FieldBoundary.Closure.StartPoint])![0],
                        ClosingPoint = Stamp([editor.FieldBoundary.Closure.ClosingPoint])![0]
                    }
                }
            }
        };
    }

    internal static OnlineReportContent ReadContent(OnlineConsultationReport row)
    {
        var content = JsonSerializer.Deserialize<OnlineReportContent>(row.ContentJson, ReportJson)!;
        return content.SurveyChannel == null ? content with { SurveyChannel = "ONLINE" } : content;
    }

    private static OnlineReportResponse ReportResponse(OnlineConsultationReport row, string name)
    {
        var content = ReadContent(row);
        return new(row.Id, row.ConsultationId, row.Revision, row.Version, row.Status.ToString(), row.EngineerId, name,
            row.CreatedAt, row.SubmittedAt, row.ReviewerId, row.ReviewedAt, row.ReviewNote, content,
            SurveyVerification.Build(content, includeSurveyZoneNames: true));
    }
}
