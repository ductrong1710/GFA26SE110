using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Features.TechnicalFees;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class CropConversionRepository(AppDbContext db, TimeProvider clock, ISiteVisitRepository offices,
    ISiteVisitRoutingClient routing, ITravelFeePolicies travel, ITechnicalFeePolicies technical, IPayOsClient provider) : ICropConversionRepository
{
    internal static IQueryable<CropConversion> OpenForZone(AppDbContext db, int zoneId) =>
        db.Set<CropConversion>().Where(x => x.ZoneId == zoneId &&
            x.Status != CropConversionStatus.Completed && x.Status != CropConversionStatus.Cancelled);

    private IQueryable<RentalSupplement> OpenSupplements(int zoneId) =>
        db.Set<RentalSupplement>().Where(x => x.RentalZone.ZoneId == zoneId &&
            x.Status != RentalSupplementStatus.Activated && x.Status != RentalSupplementStatus.Rejected &&
            x.Status != RentalSupplementStatus.Cancelled);

    private IQueryable<ElectronicRentalZone> EligibleZones(int actor, int zoneId, DateTimeOffset now) =>
        db.Set<ElectronicRentalZone>().Where(x => x.ZoneId == zoneId && x.StartsAt <= now && x.EndsAt > now &&
            x.Rental.ActivatedAt != null && x.Rental.RentalContract!.OwnerId == actor &&
            x.Rental.RentalContract.Status == RentalStatus.ACTIVE && x.Rental.RentalContract.EndAt > now &&
            x.Rental.Request!.Farm.IsActive && FarmAccessQuery.AssignedFarmIds(db, actor).Contains(x.Rental.RentalContract.FarmId));

    private Task<bool> HasRoleAsync(int actor, string role, CancellationToken ct) =>
        db.UserRoles.AnyAsync(x => x.UserId == actor && x.User.IsActive && x.Role.Name == role, ct);

    private async Task<ZoneCropFlexSnapshot?> EnrollmentAsync(ElectronicRentalZone zone, CancellationToken ct)
    {
        if (zone.CropFlexLimitVnd == 0) return null;

        var expansion = await db.Set<RentalZoneExpansionQuote>().AsNoTracking()
            .Where(x => x.Expansion.ZoneId == zone.ZoneId && x.Expansion.ElectronicRentalId == zone.ElectronicRentalId &&
                x.Kind == ZoneExpansionQuoteKind.Final && x.PublishedAt != null && x.Expansion.ActivatedAt != null)
            .OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
        ZoneCropFlexSnapshot? enrollment;
        if (expansion is not null)
        {
            enrollment = ZoneExpansionRepository.ReadQuote(expansion).CropFlex;
        }
        else
        {
            using var snapshot = JsonDocument.Parse(zone.Rental.SnapshotJson);
            enrollment = snapshot.RootElement.GetProperty("zones")
                .Deserialize<ApprovedRentalZone[]>(ElectronicRentalFlow.Json)?
                .SingleOrDefault(x => x.SurveyZoneId == zone.SurveyZoneId)?.CropFlex;
        }
        if (enrollment is null || enrollment.SupportLimitVnd != zone.CropFlexLimitVnd || enrollment.SupportRateBps is <= 0 or > 10000)
            throw new ConflictException("Không đối chiếu được quyền lợi CropFlex đã mua của khu vực.");
        return enrollment;
    }

    private async Task<CropFlexBalance> BalanceAsync(ElectronicRentalZone zone, CancellationToken ct, int? excludingHeldFor = null)
    {
        var enrollment = await EnrollmentAsync(zone, ct);
        var totals = await db.Set<CropFlexAllocation>().AsNoTracking().Where(x => x.Conversion.RentalZoneId == zone.Id &&
                (excludingHeldFor == null || x.ConversionId != excludingHeldFor || x.Status != CropFlexAllocationStatus.Held))
            .GroupBy(x => x.Status).Select(x => new { Status = x.Key, Amount = x.Sum(y => y.AmountVnd) }).ToDictionaryAsync(x => x.Status, x => x.Amount, ct);
        var used = totals.GetValueOrDefault(CropFlexAllocationStatus.Consumed);
        var held = totals.GetValueOrDefault(CropFlexAllocationStatus.Held);
        var limit = zone.CropFlexLimitVnd;
        return new(enrollment?.PackageCode, limit, used, held, limit - used - held, zone.EndsAt);
    }

    private Task<CropFlexHistory[]> HistoryAsync(int rentalZoneId, CancellationToken ct) =>
        db.Set<CropFlexAllocation>().AsNoTracking().Where(x => x.Conversion.RentalZoneId == rentalZoneId)
            .OrderByDescending(x => x.Id).Select(x => new CropFlexHistory(x.ConversionId, x.QuoteVersion,
                x.Status.ToString(), x.AmountVnd, x.CreatedAt, x.SettledAt, x.ReleasedAmountVnd)).ToArrayAsync(ct);

    private Task<CropConversionDevice[]> DevicesAsync(ElectronicRentalZone term, CancellationToken ct) =>
        RentalDevicesAsync(db, term, ct);

    internal static async Task<CropConversionDevice[]> RentalDevicesAsync(AppDbContext db, ElectronicRentalZone term, CancellationToken ct)
    {
        var expansionId = await db.Set<RentalZoneExpansion>().AsNoTracking().Where(x => x.ZoneId == term.ZoneId &&
            x.ElectronicRentalId == term.ElectronicRentalId && x.ActivatedAt != null).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);
        var serials = await (
            from link in db.Set<RentalInstalledSerial>().AsNoTracking()
            join type in db.Set<InventoryDeviceType>() on link.Setup.StockSerial.Device.ProductId equals type.Id
            where link.RentalZoneId == term.Id
            orderby link.SetupId
            select new
            {
                link.SetupId, link.RentalSupplementId, link.EffectiveAt,
                Current = link.Setup.ReleasedAt == null && link.Setup.StockSerial.ReleasedAt == null,
                PreviousSetupId = link.Setup.ServicePlan!.Job.Incident!.InstallationSetupId,
                Serial = link.Setup.StockSerial.Device.DeviceCode, type.Sku, type.Title, link.Setup.StockSerial.ProposalLineId,
                link.Setup.StockSerial.RentalSupplementLineId, link.Setup.StockSerial.CropConversionLineNo,
                link.Setup.StockSerial.Report.Job.InstallationRequest.CropConversionEstimateId,
                link.Setup.SensorNodeId, link.Setup.Latitude, link.Setup.Longitude,
                Channels = link.Setup.Channels.Where(x => x.ReleasedAt == null).OrderBy(x => x.SensorChannelId).Select(x => x.SensorChannelId).ToArray()
            }).ToArrayAsync(ct);
        var lineIds = serials.Where(x => x.ProposalLineId.HasValue).Select(x => x.ProposalLineId!.Value).Distinct().ToArray();
        var lines = await db.Set<ProposalLine>().AsNoTracking().Where(x => lineIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, ct);
        var supplementIds = serials.Where(x => x.RentalSupplementId.HasValue).Select(x => x.RentalSupplementId!.Value).Distinct().ToArray();
        var supplementalLineIds = serials.Where(x => x.RentalSupplementLineId.HasValue)
            .Select(x => x.RentalSupplementLineId!.Value).Distinct().ToArray();
        var supplementalLines = await db.Set<RentalSupplementLine>().AsNoTracking().Where(x => supplementalLineIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, ct);
        var quotes = await db.Set<RentalSupplementFinalQuote>().AsNoTracking().Where(x =>
            supplementIds.Contains(x.RequestId) && x.ConfirmationPdf != null)
            .Select(x => new RentalSupplementFinalQuote { RequestId = x.RequestId, SnapshotJson = x.SnapshotJson })
            .ToDictionaryAsync(x => x.RequestId, RentalSupplementRepository.ReadFinal, ct);
        var estimateIds = serials.Select(x => x.CropConversionEstimateId).OfType<int>().Distinct().ToArray();
        var conversions = await db.Set<CropConversionEstimate>().AsNoTracking().Where(x => estimateIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, ReadEstimate, ct);

        var bySetup = serials.ToDictionary(x => x.SetupId);
        return serials.Where(x => x.Current).Select(x =>
        {
            // A service replacement changes hardware, while the signed rental price and start date follow the original line.
            var source = x;
            while (source.PreviousSetupId is int previousId)
            {
                if (previousId >= source.SetupId || !bySetup.TryGetValue(previousId, out var previous))
                    throw new ConflictException("Chưa xác định được dòng thuê gốc của thiết bị thay thế.");
                source = previous;
            }
            var initialLine = source.ProposalLineId is int lineId ? lines.GetValueOrDefault(lineId) : null;
            var supplemental = source.RentalSupplementId is int supplementId ? quotes.GetValueOrDefault(supplementId) : null;
            var line = source.RentalSupplementLineId is int supplementalLineId ? supplementalLines.GetValueOrDefault(supplementalLineId) : null;
            var signedLine = line is not null && line.RequestId == source.RentalSupplementId
                ? supplemental?.Lines.SingleOrDefault(item => item.ProductId == line.ProductId) : null;
            var converted = source.CropConversionEstimateId is int estimateId && source.CropConversionLineNo is int lineNo
                ? conversions[estimateId].Plan.Items.ElementAtOrDefault(lineNo - 1)?.NewDevice : null;
            var monthly = initialLine?.MonthlyRentVnd ?? signedLine?.MonthlyRentVnd ?? converted?.MonthlyRentVnd;
            return new CropConversionDevice(x.SetupId, x.Serial, signedLine?.Sku ?? converted?.Sku ?? x.Sku,
                initialLine?.ProductName ?? signedLine?.Title ?? converted?.Name ?? x.Title,
                monthly, source.EffectiveAt ?? (supplemental?.StartDate is DateOnly start
                    ? new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7)).ToUniversalTime()
                    : term.StartsAt), term.EndsAt, term.ElectronicRentalId, source.RentalSupplementId,
                x.SensorNodeId, x.Channels, x.Latitude!.Value, x.Longitude!.Value, signedLine is null ? expansionId : null);
        }).ToArray();
    }

    internal static async Task<string?> CurrentCropAsync(AppDbContext db, ElectronicRentalZone zone, CancellationToken ct)
    {
        var current = await db.Set<CropConversion>().AsNoTracking().Where(x => x.RentalZoneId == zone.Id &&
            x.Status == CropConversionStatus.Completed).OrderByDescending(x => x.Id)
            .Select(x => x.RequestedCrop).FirstOrDefaultAsync(ct);
        return current ?? await db.Set<SurveyZone>().Where(x => x.Id == zone.SurveyZoneId)
            .Select(x => x.Crop).SingleAsync(ct);
    }

    public async Task<CropConversionEligibility?> EligibilityAsync(int actor, int zoneId, CancellationToken ct)
    {
        if (!await HasRoleAsync(actor, RoleNames.FarmOwner, ct)) throw AccessDeniedException.OutsideScope();
        var term = await EligibleZones(actor, zoneId, clock.GetUtcNow()).AsNoTracking().Include(x => x.Rental)
            .SingleOrDefaultAsync(ct);
        if (term is null) return null;
        var zone = await db.Zones.Where(x => x.Id == zoneId).Select(x => new { x.Name, Farm = x.Farm.Name }).SingleAsync(ct);
        return new(zoneId, zone.Name, zone.Farm, term.ElectronicRentalId, await CurrentCropAsync(db, term, ct), term.EndsAt,
            await OpenForZone(db, zoneId).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct),
            await OpenSupplements(zoneId).AnyAsync(ct) || await HasReplacementConflictAsync(zoneId, ct), await BalanceAsync(term, ct),
            await DevicesAsync(term, ct), await HistoryAsync(term.Id, ct));
    }

    public async Task<int> CreateAsync(int actor, int zoneId, CropConversionInput input, CancellationToken ct)
    {
        if (!await HasRoleAsync(actor, RoleNames.FarmOwner, ct)) throw AccessDeniedException.OutsideScope();
        var crop = input.Crop?.Trim().Normalize();
        if (crop is not { Length: > 0 and <= 150 } || !crop.Any(char.IsLetter) || input.Notes?.Length > 2000)
            throw new BusinessRuleException("Nhập tên cây trồng và ghi chú hợp lệ.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM zones WHERE id = {zoneId} FOR UPDATE", ct);
        var now = clock.GetUtcNow();
        var term = await EligibleZones(actor, zoneId, now).Include(x => x.Rental).ThenInclude(x => x.RentalContract)
            .SingleOrDefaultAsync(ct) ?? throw new ConflictException("Khu vực không thuộc hợp đồng đang hiệu lực của bạn.");
        if (await RentalRenewalRepository.HasOpenForZoneAsync(db, zoneId, ct))
            throw new ConflictException("Zone còn yêu cầu gia hạn đang xử lý.");
        if (await OpenForZone(db, zoneId).AnyAsync(ct) || await OpenSupplements(zoneId).AnyAsync(ct) ||
            await HasReplacementConflictAsync(zoneId, ct))
            throw new ConflictException("Khu vực đang có yêu cầu thay đổi thiết bị chưa kết thúc.");
        var previous = await CurrentCropAsync(db, term, ct);
        if (string.IsNullOrWhiteSpace(previous))
            throw new ConflictException("Chưa có dữ liệu xác định cây trồng hiện tại của khu vực.");
        if (string.Equals(previous.Trim().Normalize(), crop, StringComparison.OrdinalIgnoreCase))
            throw new BusinessRuleException("Chọn cây trồng khác với cây trồng hiện tại.");
        var earliest = SupplementRent.VietnamDate(now);
        var latest = SupplementRent.VietnamDate(term.EndsAt);
        if (input.RequestedDate is { } date && (date < earliest || date > latest))
            throw new BusinessRuleException("Chọn ngày chuyển đổi trong kỳ thuê còn lại.");

        var farmId = term.Rental.RentalContract!.FarmId;
        var owner = await db.Users.AsNoTracking().SingleAsync(x => x.Id == actor, ct);
        var proposalId = term.Rental.ProposalId;
        var source = await db.DeviceProposals.AsNoTracking().Where(x => x.Id == proposalId && x.Consultation.OwnerId == actor)
            .Select(x => new { x.Consultation.Phone, x.Consultation.FarmLocation, x.Consultation.FarmArea }).SingleOrDefaultAsync(ct);
        var farm = await db.Farms.AsNoTracking().SingleAsync(x => x.Id == farmId, ct);
        var lead = new Consultation
        {
            OwnerId = actor, FarmId = farmId, CustomerName = owner.FullName, Email = owner.Email, Phone = source?.Phone ?? "",
            FarmLocation = string.IsNullOrWhiteSpace(source?.FarmLocation) ? farm.Name : source.FarmLocation,
            FarmArea = source?.FarmArea, CropType = crop,
            ServiceNeed = "Tư vấn chuyển đổi cây trồng", Content = input.Notes?.Trim() ?? "", CreatedAt = now,
            Status = ConsultationStatus.NEW,
            History = [new ConsultationHistory { Action = ConsultationAction.SUBMITTED, Status = ConsultationStatus.NEW, UserId = actor, CreatedAt = now }]
        };
        var conversion = new CropConversion
        {
            Consultation = lead, RentalZoneId = term.Id, ZoneId = zoneId, OwnerId = actor,
            PreviousCrop = previous, RequestedCrop = crop, RequestedDate = input.RequestedDate, Notes = input.Notes?.Trim(),
            Status = CropConversionStatus.Consulting, CreatedAt = now
        };
        db.Add(conversion);
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Có yêu cầu chuyển đổi cây trồng",
            farm.Name, now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return conversion.Id;
    }

    private async Task<IQueryable<CropConversion>> ScopeAsync(int actor, CancellationToken ct)
    {
        var admin = await HasRoleAsync(actor, RoleNames.FarmAdministrator, ct);
        var engineer = await HasRoleAsync(actor, RoleNames.FarmEngineer, ct);
        var owner = await HasRoleAsync(actor, RoleNames.FarmOwner, ct);
        var farms = FarmAccessQuery.AssignedFarmIds(db, actor);
        return db.Set<CropConversion>().AsNoTracking().Where(x => admin ||
            engineer && x.Consultation.EngineerId == actor ||
            owner && x.OwnerId == actor && farms.Contains(x.Consultation.FarmId!.Value));
    }

    private IQueryable<CropConversionView> Project(IQueryable<CropConversion> source) =>
        from x in source
        join zone in db.Zones on x.ZoneId equals zone.Id
        orderby x.Id descending
        select new CropConversionView(x.Id, x.ConsultationId, x.ZoneId, zone.Name, zone.Farm.Name,
            x.PreviousCrop, x.RequestedCrop, x.RequestedDate, x.Notes, x.Status.ToString(), x.CreatedAt, x.CancellationReason,
            x.RentalZone.ElectronicRentalId);

    public async Task<CropConversionView[]> ListAsync(int actor, int? consultationId, CancellationToken ct, int? electronicRentalId = null) =>
        await Project((await ScopeAsync(actor, ct)).Where(x => (consultationId == null || consultationId == x.ConsultationId) &&
                (electronicRentalId == null || x.RentalZone.ElectronicRentalId == electronicRentalId)))
            .ToArrayAsync(ct);

    public async Task<CropConversionDetail> GetAsync(int actor, int id, CancellationToken ct)
    {
        var scoped = (await ScopeAsync(actor, ct)).Where(x => x.Id == id);
        var view = await Project(scoped).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy yêu cầu chuyển đổi cây trồng.");
        var conversion = await scoped.Include(x => x.RentalZone).ThenInclude(x => x.Rental).ThenInclude(x => x.RentalContract).Include(x => x.Consultation)
            .ThenInclude(x => x.Engineer).SingleAsync(ct);
        var term = conversion.RentalZone;
        var boundaries = await db.Zones.Where(x => x.Id == view.ZoneId).Select(x => new
        {
            Farm = x.Farm.BoundaryGeoJson,
            Zone = x.BoundaryGeoJson
        }).SingleAsync(ct);
        var isAdmin = await HasRoleAsync(actor, RoleNames.FarmAdministrator, ct);
        var isEngineer = await IsAssignedEngineerAsync(actor, id, ct);
        var hasOwnerAccess = await OwnerCanAccessAsync(actor, id, ct);
        var staff = isAdmin || isEngineer;
        var plans = staff ? await db.Set<CropConversionPlan>().AsNoTracking().Where(x => x.ConversionId == id &&
            (x.Status != CropConversionPlanStatus.Draft || isEngineer && x.AuthorId == actor))
            .OrderByDescending(x => x.Version).ToArrayAsync(ct) : [];
        var estimates = await db.Set<CropConversionEstimate>().AsNoTracking().Where(x => x.ConversionId == id)
            .OrderByDescending(x => x.Version).ToArrayAsync(ct);
        var plan = plans.FirstOrDefault();
        var estimate = estimates.FirstOrDefault();
        var execution = estimate is null ? null : await db.InstallationRequests.Where(x => x.CropConversionEstimateId == estimate.Id)
            .Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);
        var jobId = execution is null ? null : await db.InstallationJobs.Where(x => x.InstallationRequestId == execution)
            .Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);
        var settlements = isAdmin || hasOwnerAccess ? await db.Set<CropConversionSettlement>().AsNoTracking()
            .Where(x => x.ConversionId == id).OrderByDescending(x => x.Version)
            .Select(x => new { x.Version, x.Sha256, x.SnapshotJson, x.PublishedAt, x.AcceptedAt, x.PdfSha256 }).ToArrayAsync(ct) : [];
        var result = ResultView(conversion);
        var history = settlements.Select(x => new CropConversionResultView(x.Version, x.Sha256,
            JsonSerializer.Deserialize<CropConversionResultSnapshot>(x.SnapshotJson, Json)!,
            x.PublishedAt, x.Version == result?.Version ? conversion.CompletedAt : null, x.AcceptedAt, x.PdfSha256)).ToArray();
        if (history.Length > 0 && history[0].Version == result?.Version) result = history[0];
        var surveyId = staff ? await db.Set<OnlineConsultationReport>().Where(x => x.ConsultationId == conversion.ConsultationId &&
            x.Status == OnlineReportStatus.Approved).OrderByDescending(x => x.Revision).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct) : null;
        var canResolve = isAdmin && conversion.Status == CropConversionStatus.EstimateDeclined;
        var deadline = conversion.ExecutionDeadlineAt;
        if (deadline is null && estimate is { Status: CropConversionEstimateStatus.Accepted } &&
            conversion.Status is CropConversionStatus.ReadyForFieldWork or CropConversionStatus.ReadyWithoutFieldWork)
            deadline = ExecutionDeadline(ReadEstimate(estimate).Plan);
        var now = clock.GetUtcNow();
        var settlementOpen = conversion.Status is CropConversionStatus.AwaitingOwnerResult or CropConversionStatus.AwaitingPayment;
        var hasPayment = (settlementOpen || conversion.Status == CropConversionStatus.Exception) && await OpenPayments(db, id).AnyAsync(ct);
        var canCancelExecution = (hasOwnerAccess || isAdmin) && estimate is not null &&
            (conversion.Status is CropConversionStatus.ReadyForFieldWork or CropConversionStatus.ReadyWithoutFieldWork ||
             settlementOpen || isAdmin && conversion.Status == CropConversionStatus.Exception) &&
            !hasPayment && !await HasPhysicalWorkAsync(estimate.Id, ct);
        return new(view, BoundaryGeometry.Deserialize(boundaries.Farm), BoundaryGeometry.Deserialize(boundaries.Zone),
            await DevicesAsync(term, ct), await BalanceAsync(term, ct), await HistoryAsync(term.Id, ct),
            plan is null ? null : PlanView(plan), estimate is null ? null : EstimateView(estimate, execution, staff),
            isEngineer && CanWorkPlan(conversion) && (plan is null || plan.Version == await db.Set<CropConversionPlan>()
                .Where(x => x.ConversionId == id).MaxAsync(x => (int?)x.Version, ct)),
            canResolve || isAdmin && conversion.Status is CropConversionStatus.PlanReview or CropConversionStatus.EstimateExpired,
            hasOwnerAccess && estimate is { Status: CropConversionEstimateStatus.Offered } && estimate.ExpiresAt > now,
            canResolve || isAdmin && conversion.Status == CropConversionStatus.Reconsulting ||
            (hasOwnerAccess || isAdmin) && conversion.Status is CropConversionStatus.Planning or CropConversionStatus.PlanReview
                or CropConversionStatus.EstimateOffered or CropConversionStatus.EstimateExpired || canCancelExecution,
            estimates.Select(x => EstimateView(x, x.Id == estimate?.Id ? execution : null, staff)).ToArray(),
            plans.Select(PlanView).ToArray(), canResolve, staff ? conversion.Consultation.Engineer?.FullName : null, surveyId,
            staff ? estimates.FirstOrDefault(x => x.ResponseAction == CropConversionResponseAction.Reconsult)?.ResponseNote : null,
            result,
            isAdmin && deadline > now && (conversion.Status == CropConversionStatus.ReadyWithoutFieldWork ||
                conversion.Status == CropConversionStatus.AwaitingSettlement && await db.Set<InstallationTrip>()
                    .AnyAsync(x => x.JobId == jobId && x.ReturnedAt != null &&
                        !db.Set<InstallationTrip>().Any(next => next.JobId == x.JobId && next.Number > x.Number), ct)),
            hasOwnerAccess && conversion.Status == CropConversionStatus.AwaitingOwnerResult && deadline > now,
            deadline, conversion.ExecutionIssue, jobId,
            isAdmin && conversion.Status == CropConversionStatus.ReadyForFieldWork && execution.HasValue && jobId is null && deadline > now,
            hasOwnerAccess && conversion.Status == CropConversionStatus.AwaitingPayment && deadline > now, history,
            jobId.HasValue && await db.Set<InstallationAcceptance>().AnyAsync(x => x.JobId == jobId, ct),
            isAdmin && settlementOpen && !hasPayment && deadline > now && result is not null,
            isAdmin && conversion.Status == CropConversionStatus.Exception && !hasPayment &&
                estimate is { Status: CropConversionEstimateStatus.Accepted } && EndOfTerm(term) > now &&
                term.Rental.RentalContract!.Status == RentalStatus.ACTIVE);
    }

    public async Task<CropConversionPrice> PreviewAsync(int actor, int id, CropConversionPreviewInput input, CancellationToken ct)
    {
        if (!await HasRoleAsync(actor, RoleNames.FarmAdministrator, ct) && !await IsAssignedEngineerAsync(actor, id, ct))
            throw AccessDeniedException.OutsideScope();
        var request = await db.Set<CropConversion>().AsNoTracking().Include(x => x.Consultation).SingleAsync(x => x.Id == id, ct);
        await RequireApprovedSurveyAsync(request, ct);
        if (!CanWorkPlan(request))
            throw new ConflictException("Yêu cầu chưa ở bước lập phương án.");
        return (await BuildPlanAsync(request, input, null, ct)).Price;
    }

    private async Task<CropConversionPlanSnapshot> BuildPlanAsync(CropConversion request, CropConversionPreviewInput input,
        CropConversionRoadBasis? approvedRoute, CancellationToken ct)
    {
        if (input is null || input.Notes?.Length > 2000 || input.OfficeCode?.Length > 100 || input.Lines is not { Length: <= 10000 } ||
            input.Lines.Any(x => x is null || !Enum.IsDefined(x.Action) || x.Reason?.Length > 2000 ||
                (x.Action switch
                {
                    CropConversionAction.Replace => x.ProductId is not > 0 || x.Quantity != 1,
                    CropConversionAction.Add => x.ProductId is not > 0 || x.Quantity is < 1 or > 10000,
                    _ => x.ProductId is not null || x.Quantity != 0
                })))
            throw new BusinessRuleException("Phương án có thao tác hoặc danh sách thiết bị không hợp lệ.");
        var now = clock.GetUtcNow();
        var term = await RequireTermAsync(request, now, ct);
        var endsAt = EndOfTerm(term);
        var end = SupplementRent.VietnamDate(endsAt);
        if (input.CompletionDate < SupplementRent.VietnamDate(now) || input.CompletionDate > end)
            throw new ConflictException("Ngày hoàn thành dự kiến phải nằm trong kỳ thuê.");

        var devices = (await DevicesAsync(term, ct)).ToDictionary(x => x.SetupId);
        var seen = input.Lines.Where(x => x.SetupId.HasValue).Select(x => x.SetupId!.Value).ToArray();
        if (seen.Length != devices.Count || seen.Distinct().Count() != seen.Length || seen.Any(x => !devices.ContainsKey(x)) ||
            input.Lines.Any(x => (x.Action == CropConversionAction.Add) == x.SetupId.HasValue))
            throw new ConflictException("Chọn đúng một thao tác cho từng serial đang thuê.");
        if (devices.Values.Any(x => x.MonthlyRentVnd is null || string.IsNullOrWhiteSpace(x.Sku)))
            throw new ConflictException("Thiếu SKU hoặc đơn giá thuê đã thỏa thuận của thiết bị đang sử dụng.");
        var quantities = input.Lines.Where(x => x.ProductId.HasValue).GroupBy(x => x.ProductId!.Value)
            .Select(group => new RentalSupplementRepository.LineInput(group.Key, group.Sum(x => x.Quantity))).ToArray();
        var products = quantities.Length == 0 ? [] : await RentalSupplementRepository.CatalogAsync(db, quantities, true, ct, requireStock: false);
        if (products.Any(x => string.IsNullOrWhiteSpace(x.Sku)))
            throw new ConflictException("Thiết bị mới chưa có SKU hợp lệ.");
        var catalog = products.ToDictionary(x => x.ProductId);
        var items = input.Lines.Select(x =>
        {
            var before = x.SetupId is int setupId ? devices[setupId] : null;
            var product = x.ProductId is int productId ? catalog[productId] : null;
            return new CropConversionPlanItem(x.Action, before, product is null ? null : new(product.ProductId,
                product.TypeId, product.Sku!, product.Title, product.PriceRevision, product.MonthlyRentVnd), x.Quantity, x.Reason?.Trim());
        }).ToArray();
        await CropConversionInstallation.RequireZoneEquipmentAsync(db, request.ZoneId, CropConversionInstallation.AffectedSetups(items), now, ct);
        var lines = items.Select(x => new CropConversionPriceLine(x.Before?.SetupId, x.Before?.MonthlyRentVnd,
            x.Action, x.NewDevice?.MonthlyRentVnd, x.Quantity)).ToArray();
        var rates = await technical.CurrentAsync(ct);
        var hasWork = input.ConfigureZone || lines.Any(x => x.Action != CropConversionAction.Keep);
        var road = hasWork ? await RoadBasisAsync(request.Consultation.FarmId!.Value, input.OfficeCode, approvedRoute, ct) : null;
        var roadFee = road is null ? 0 : SiteVisitPricing.CalculateRoadFee(road.DistanceMeters, road.Tariff);
        var enrollment = await EnrollmentAsync(term, ct);
        var balance = await BalanceAsync(term, ct, request.Id);
        var price = CropConversionPricing.Calculate(input.CompletionDate, end, lines, rates.Rates,
            roadFee, input.ConfigureZone, enrollment, balance.AvailableVnd);
        var after = items.Count(x => x.Action is CropConversionAction.Keep or CropConversionAction.Relocate) + items.Sum(x => x.Quantity);
        return new(request.PreviousCrop, request.RequestedCrop, input with { Notes = input.Notes?.Trim() }, items, road,
            rates, enrollment, price, balance.AvailableVnd, endsAt, hasWork, devices.Count, after);
    }

    private async Task<CropConversionRoadBasis> RoadBasisAsync(int farmId, string? officeCode, CropConversionRoadBasis? stored, CancellationToken ct)
    {
        var office = (await offices.ListOfficesAsync(ct)).SingleOrDefault(x => x.Code == officeCode);
        if (office?.Coordinates is not { IsValid: true } origin)
            throw new BusinessRuleException("Chọn trụ sở có tọa độ hợp lệ.");
        var farm = await db.Farms.AsNoTracking().SingleAsync(x => x.Id == farmId, ct);
        var destination = farm.Latitude is decimal latitude && farm.Longitude is decimal longitude
            ? new SiteVisitCoordinates(latitude, longitude) : null;
        if (destination is not { IsValid: true } && BoundaryGeometry.Deserialize(farm.BoundaryGeoJson) is { } polygon)
        {
            var center = BoundaryGeometry.Center(polygon);
            destination = new(center.Latitude, center.Longitude);
        }
        if (destination is not { IsValid: true }) throw new ConflictException("Trang trại thiếu tọa độ định tuyến.");
        var tariff = await travel.CurrentAsync(ct);
        if (stored is not null)
        {
            if (stored.Origin != origin || stored.Destination != destination || stored.OfficeCode != office.Code)
                throw new ConflictException("Tọa độ định tuyến đã thay đổi. Cần cập nhật phương án.");
            return stored with { Office = office.Label, Tariff = tariff };
        }
        var route = await routing.FindAsync(origin, destination, ct);
        return new(office.Code, office.Label, origin, destination, route.DistanceMeters, route.DurationSeconds, tariff);
    }
}
