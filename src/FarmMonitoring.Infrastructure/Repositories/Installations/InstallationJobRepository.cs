using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationJobRepository(AppDbContext db, TimeProvider clock, ISiteVisitRepository sites,
    ISiteVisitRoutingClient routing) : IInstallationJobRepository
{
    private sealed record VerificationSnapshot(SurveyVerificationView? Verification);
    private static readonly JsonSerializerOptions TripJson = new(JsonSerializerDefaults.Web);
    private async Task<string[]> RolesAsync(int actorId, CancellationToken ct) => await db.UserRoles
        .Where(x => x.UserId == actorId && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
    private IQueryable<InstallationJob> Scoped(int actorId, string[] roles)
    {
        var admin = roles.Contains(RoleNames.FarmAdministrator);
        var tech = roles.Contains(RoleNames.Technician);
        var farms = FarmAccessQuery.AssignedFarmIds(db, actorId);
        return db.InstallationJobs.AsNoTracking().Where(x => admin || tech && x.TechnicianId == actorId &&
            x.Status != InstallationJobStatus.DECLINED && x.Status != InstallationJobStatus.ACCEPTANCE_EXPIRED ||
            x.InstallationRequest.OwnerId == actorId && farms.Contains(x.InstallationRequest.FarmId));
    }
    private async Task<IQueryable<InstallationJob>> EngineerJobsAsync(int actor, CancellationToken ct)
    {
        if (!(await RolesAsync(actor, ct)).Contains(RoleNames.FarmEngineer)) throw AccessDeniedException.OutsideScope();
        return db.InstallationJobs.AsNoTracking().Where(j =>
            j.InstallationRequest.Proposal.Consultation.EngineerId == actor);
    }

    public async Task<PagedResult<SurveyVerificationRow>> VerificationsAsync(int actor, PageQuery query, CancellationToken ct)
    {
        var jobs = await EngineerJobsAsync(actor, ct);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLower();
            jobs = jobs.Where(j => j.InstallationRequest.Farm.Name.ToLower().Contains(term) ||
                j.InstallationRequest.Proposal.Consultation.CustomerName.ToLower().Contains(term));
        }
        var count = await jobs.CountAsync(ct);
        var items = await jobs.OrderByDescending(j => j.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(j => new SurveyVerificationRow(j.Id, j.InstallationRequest.Proposal.ConsultationId,
                j.InstallationRequest.Proposal.Consultation.CustomerName, j.InstallationRequest.Farm.Name,
                db.InstallationReports.Where(r => r.JobId == j.Id && r.FieldTripId != null && r.FieldSnapshotJson != null)
                    .OrderByDescending(r => r.Revision).Select(r => (DateTimeOffset?)r.CreatedAt).FirstOrDefault()))
            .ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }

    public async Task<SurveyComparison> VerificationAsync(int actor, int id, CancellationToken ct)
    {
        var jobs = await EngineerJobsAsync(actor, ct);
        var row = await jobs.Where(j => j.Id == id).Select(j => new
        {
            j.InstallationRequest.Farm.Name,
            Report = db.InstallationReports.Where(r => r.JobId == j.Id && r.FieldTripId != null && r.FieldSnapshotJson != null)
                .OrderByDescending(r => r.Revision).Select(r => new { r.Id, r.FieldSnapshotJson }).FirstOrDefault()
        }).SingleOrDefaultAsync(ct) ?? throw AccessDeniedException.OutsideScope();
        var verification = row.Report?.FieldSnapshotJson is { } json
            ? JsonSerializer.Deserialize<VerificationSnapshot>(json, TripJson)?.Verification : null;
        return new(row.Name, verification is null ? null : verification with { ReportId = row.Report!.Id });
    }

    public async Task<PagedResult<JobSummary>> ListAsync(int actorId, InstallationJobListQuery query, CancellationToken ct)
    {
        var rows = Scoped(actorId, await RolesAsync(actorId, ct));
        if (InstallationListGroups.JobStatuses(query.StatusGroup) is { } states)
        {
            if (!(await RolesAsync(actorId, ct)).Contains(RoleNames.FarmAdministrator)) throw AccessDeniedException.OutsideScope();
            rows = rows.Where(x => states.Contains(x.Status));
        }
        if (Enum.TryParse<InstallationJobStatus>(query.Status, out var status))
        {
            status = status.CurrentStatus();
            rows = rows.Where(x => x.Status == status ||
                (status == InstallationJobStatus.READY_TO_TRAVEL && x.Status == InstallationJobStatus.AWAITING_DEVICE_RECEIPT));
        }
        if (query.Search?.Trim() is { Length: > 0 } search)
        {
            _ = int.TryParse(search.TrimStart('#'), out var key);
            var term = search.ToLowerInvariant();
            rows = rows.Where(x => x.Id == key || x.InstallationRequest.Farm.Name.ToLower().Contains(term) ||
                (x.InstallationRequest.ProposalId != null ? x.InstallationRequest.Proposal.Consultation.CustomerName : x.InstallationRequest.Owner.FullName).ToLower().Contains(term));
        }
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderBy(x => x.ScheduledAt).ThenBy(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new JobSummary(x.Id, x.InstallationRequestId, x.InstallationRequest.FarmId, x.TechnicianId, x.ScheduledAt,
                x.Status.CurrentStatus().ToString(), x.Revision, x.AcceptanceDeadlineAt, x.InstallationRequest.ProposalId != null ? x.InstallationRequest.Proposal.Consultation.CustomerName : x.InstallationRequest.Owner.FullName,
                x.InstallationRequest.Farm.Name, db.Set<RentalZoneExpansion>()
                    .Where(e => e.ProposalId == x.InstallationRequest.ProposalId && x.InstallationRequest.ProposalId != null)
                    .Select(e => (int?)e.Id).FirstOrDefault())).ToArrayAsync(ct);
        var pending = await SupplementStatesAsync(db, items.Where(x => x.Status is "WAITING_SUPPLEMENT" or "REPORT_SUBMITTED")
            .Select(x => x.Id).ToArray(), ct);
        return new(items.Select(x => x with { SupplementStatus = pending.GetValueOrDefault(x.Id) }).ToArray(), count, query.Page, query.PageSize);
    }
    public async Task<PagedResult<TechnicianOption>> TechniciansAsync(int actorId, PageQuery query, CancellationToken ct)
    {
        if (!(await RolesAsync(actorId, ct)).Contains(RoleNames.FarmAdministrator)) throw new AccessDeniedException("Cần quyền quản trị viên.");
        var rows = db.Users.AsNoTracking().Where(x => x.IsActive && x.UserRoles.Any(r => r.Role.Name == RoleNames.Technician));
        var count = await rows.CountAsync(ct);
        return new(await rows.OrderBy(x => x.FullName).ThenBy(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new TechnicianOption(x.Id, x.FullName)).ToArrayAsync(ct), count, query.Page, query.PageSize);
    }
    public async Task<JobDetail> GetAsync(int id, int actorId, CancellationToken ct)
    {
        var roles = await RolesAsync(actorId, ct);
        var rows = Scoped(actorId, roles);
        var row = await rows.Include(x => x.History).Include(x => x.InstallationRequest).ThenInclude(x => x.Farm).Include(x => x.InstallationRequest).ThenInclude(x => x.Proposal).ThenInclude(x => x.Lines)
            .Include(x => x.InstallationRequest).ThenInclude(x => x.Proposal).ThenInclude(x => x.Survey)
            .Include(x => x.InstallationRequest).ThenInclude(x => x.Proposal).ThenInclude(x => x.Consultation)
            .AsSplitQuery().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null)
        {
            if (await db.InstallationJobs.AnyAsync(x => x.Id == id, ct)) throw AccessDeniedException.OutsideScope();
            throw new NotFoundException("Không tìm thấy công việc lắp đặt.");
        }
        var proposal = row.InstallationRequest.Proposal;
        var technicianName = await db.Users.Where(x => x.Id == row.TechnicianId).Select(x => x.FullName).SingleAsync(ct);
        var managesJob = roles.Contains(RoleNames.FarmAdministrator) ||
            roles.Contains(RoleNames.Technician) && row.TechnicianId == actorId;
        var survey = row.InstallationRequest.SurveyZoneLinksJson is not null
            ? await ReadSurveyAsync(proposal, managesJob, ct) : null;
        var customerAcceptance = (survey is not null || row.InstallationRequest.RentalSupplementId != null ||
            row.InstallationRequest.CropConversionEstimateId != null) && await db.Set<InstallationAcceptance>().AnyAsync(x => x.JobId == id, ct);
        var fieldTrips = await db.Set<InstallationTrip>().AsNoTracking().Where(t => t.JobId == id)
            .OrderBy(t => t.Number).ToArrayAsync(ct);
        var visits = fieldTrips.Select(t => new CustomerInstallationVisit(t.Number,
            JsonSerializer.Deserialize<InstallationTripPlan>(t.PlanJson, TripJson)!.AppointmentAt,
            t.InstallationCompletedAt != null)).ToArray();
        var supplementPending = row.Status == InstallationJobStatus.WAITING_SUPPLEMENT ||
            row.Status == InstallationJobStatus.REPORT_SUBMITTED && await db.InstallationReports.AnyAsync(r =>
                r.JobId == id && r.Approved == null && r.FieldComplete == false, ct);
        var supplementStatus = supplementPending ? (await SupplementStatesAsync(db, [id], ct)).GetValueOrDefault(id) : null;
        var supplementEventId = managesJob && supplementPending
            ? await Mf01Journal.Events(db, "installation", id).Where(e => e.Source == null)
                .MaxAsync(e => (long?)e.Id, ct) ?? 0 : 0;
        return new(row.Id, row.InstallationRequestId, row.InstallationRequest.FarmId, row.TechnicianId, row.ScheduledAt, row.Status.CurrentStatus().ToString(), row.Revision,
            proposal?.Survey.FarmName ?? row.InstallationRequest.Farm.Name, proposal?.Survey.FarmLocation ?? row.InstallationRequest.Farm.Description ?? "",
            proposal?.Lines.OrderBy(x => x.Id).Select(x => new JobDeviceLine(x.Id, x.SurveyZoneId, x.DeviceType, x.Quantity,
                x.InstallationLocation, x.ProductName, x.EquipmentScope)).ToArray() ?? [],
            row.History.OrderBy(x => x.Id).Select(x => new JobHistoryResponse(x.Id, x.Action.ToString(), x.UserId, x.TechnicianId, x.ScheduledAt, x.Note, x.CreatedAt)).ToArray(),
            row.ScheduledEndAt > row.ScheduledAt ? row.ScheduledEndAt : row.ScheduledAt.AddHours(2),
            row.AcceptanceDeadlineAt, proposal?.RequestedInstallationAt, survey,
            row.TripPlanJson is { } plan ? JsonSerializer.Deserialize<InstallationTripPlan>(plan, TripJson) : null, technicianName, customerAcceptance,
            row.AcceptanceDeadlineAt is not null && managesJob ? await ProgressAsync(row, supplementStatus, ct) : null,
            visits, supplementPending, supplementEventId) { SupplementStatus = supplementStatus };
    }

    internal static async Task<Dictionary<int, string>> SupplementStatesAsync(AppDbContext db, int[] jobIds, CancellationToken ct)
    {
        if (jobIds.Length == 0) return new();
        var reports = await db.InstallationReports.AsNoTracking().Where(r => jobIds.Contains(r.JobId) &&
            r.FieldComplete == false && r.Approved != false && r.FieldSnapshotJson != null &&
            !db.InstallationReports.Any(later => later.JobId == r.JobId && later.Revision > r.Revision))
            .Select(r => new { r.JobId, r.FieldSnapshotJson }).ToArrayAsync(ct);
        var result = new Dictionary<int, string>();
        foreach (var report in reports)
        {
            var snapshot = JsonSerializer.Deserialize<InstallationFieldRepository.ReportSnapshot>(report.FieldSnapshotJson!, TripJson);
            if (snapshot?.ReturnPlan != null) result[report.JobId] = snapshot.ReturnCondition ?? "pendingReview";
        }
        return result;
    }

    public async Task<InstallationTripPlan> PreviewTripAsync(int requestId, int actorId, InstallationTripRequest request, CancellationToken ct)
    {
        if (!(await RolesAsync(actorId, ct)).Contains(RoleNames.FarmAdministrator))
            throw new AccessDeniedException("Chỉ Admin được lập lịch công tác lắp đặt.");
        return await PreviewTripCoreAsync(requestId, request, clock.GetUtcNow(), ct);
    }

    public Task<InstallationTripPlan> PreviewTripForFieldWorkAsync(int requestId, InstallationTripRequest request,
        DateTimeOffset now, CancellationToken ct) => PreviewTripCoreAsync(requestId, request, now, ct);

    private async Task<InstallationTripPlan> PreviewTripCoreAsync(int requestId, InstallationTripRequest request,
        DateTimeOffset now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.OfficeCode) || request.PreparationMinutes is not >= 0 ||
            request.InstallationMinutes is not > 0 || request.AppointmentAt <= now)
            throw new BusinessRuleException("Chọn trụ sở, giờ hẹn tương lai và thời lượng chuẩn bị, lắp đặt hợp lệ.");
        var (destination, price, crop, expires) = await ResolveTripDestinationAsync(requestId, request.OfficeCode, request.AppointmentAt, now, ct);
        var plan = await PlanFieldTripAsync(sites, routing, request, destination, now, ct, price?.ChargedMeters);
        if (crop is not null && (plan.ExpectedCompletionAt >= crop.Conversion.ExecutionDeadlineAt || plan.ExpectedReturnAt >= crop.Plan.ZoneEndsAt))
            throw new ConflictException("Lịch công tác vượt hạn thực hiện chuyển đổi hoặc hạn thuê Zone.");
        if (plan.ExpectedCompletionAt >= expires)
            throw new ConflictException("Cần hoàn tất lắp đặt trước khi Zone hết hạn.");
        return plan;
    }

    public async Task<InstallationRoutePreview> PreviewRouteAsync(int requestId, int actorId, string? officeCode, CancellationToken ct)
    {
        if (!(await RolesAsync(actorId, ct)).Contains(RoleNames.FarmAdministrator))
            throw new AccessDeniedException("Chỉ Admin được xem trước tuyến lắp đặt.");
        var (destination, _, _, _) = await ResolveTripDestinationAsync(requestId, officeCode, null, clock.GetUtcNow(), ct);
        if (officeCode is null) return new(destination);
        var office = (await sites.ListOfficesAsync(ct)).SingleOrDefault(x => x.Code == officeCode);
        if (office?.Coordinates is not { IsValid: true } origin)
            throw new BusinessRuleException("Trụ sở đã chọn chưa có tọa độ hợp lệ.");
        return new(destination, await routing.FindAsync(origin, destination, ct));
    }

    private async Task<(SiteVisitCoordinates Destination, RentalSupplementRepository.QuoteSnapshot? Price,
        CropConversionInstallation.Work? Crop, DateTimeOffset? Expires)> ResolveTripDestinationAsync(int requestId, string? officeCode,
        DateTimeOffset? appointmentAt, DateTimeOffset now, CancellationToken ct)
    {
        var source = await db.InstallationRequests.AsNoTracking().Include(x => x.Farm).Include(x => x.Proposal)
            .SingleOrDefaultAsync(x => x.Id == requestId && x.Status == InstallationRequestStatus.APPROVED, ct)
            ?? throw new ConflictException("Yêu cầu lắp đặt chưa sẵn sàng lập lịch công tác.");
        SiteVisitCoordinates? destination;
        DateTimeOffset? expires = null;
        RentalSupplementRepository.QuoteSnapshot? price = null;
        CropConversionInstallation.Work? crop = null;
        if (source.CropConversionEstimateId is not null)
        {
            crop = await CropConversionInstallation.LoadAsync(db, source, ct);
            CropConversionInstallation.RequireReady(crop, now);
            await CropConversionInstallation.RequireZoneEquipmentAsync(db, crop.Conversion.ZoneId,
                CropConversionInstallation.AffectedSetups(crop.Plan.Items), now, ct);
            if (crop.Plan.Road is not { } road || (officeCode is not null && officeCode != road.OfficeCode))
                throw new ConflictException("Chọn đúng cơ sở ghi trên báo giá chuyển đổi.");
            destination = road.Destination;
        }
        else if (await ZoneExpansionRepository.ForProposalAsync(db, source.ProposalId, ct) is { } expansion)
        {
            await ZoneExpansionRepository.RequireInstallationAsync(db, expansion, now, ct);
            var contract = ZoneExpansionRepository.RequireContract(expansion, now);
            expires = contract.EndAt;
            if (appointmentAt >= contract.EndAt) throw new ConflictException("Lịch lắp đặt vượt thời hạn hợp đồng chính.");
            destination = source.Farm.Latitude is decimal lat && source.Farm.Longitude is decimal lon ? new(lat, lon) : null;
            if (destination is not { IsValid: true } && BoundaryGeometry.Deserialize(source.Farm.BoundaryGeoJson) is { } farmPolygon)
            {
                var center = BoundaryGeometry.Center(farmPolygon);
                destination = new(center.Latitude, center.Longitude);
            }
        }
        else if (source.RentalSupplementId is int supplement)
        {
            var (row, quote) = await RentalSupplementInstallation.ReadyAsync(db, supplement, now, ct);
            var end = row.RentalZone.Rental.RentalContract!.EndAt;
            expires = row.RentalZone.EndsAt < end ? row.RentalZone.EndsAt : end;
            price = RentalSupplementRepository.ReadQuote(quote);
            if ((officeCode is not null && officeCode != price.OfficeCode) || appointmentAt >= row.RentalZone.EndsAt)
                throw new ConflictException("Chọn đúng cơ sở đã xác nhận và lịch trong hạn thuê Zone.");
            destination = source.Farm.Latitude is decimal lat && source.Farm.Longitude is decimal lon ? new(lat, lon) : null;
            if (destination is not { IsValid: true } && BoundaryGeometry.Deserialize(source.Farm.BoundaryGeoJson) is { } polygon)
            {
                var center = BoundaryGeometry.Center(polygon);
                destination = new(center.Latitude, center.Longitude);
            }
        }
        else
        {
            var report = await db.Set<OnlineConsultationReport>().AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == source.Proposal.SourceReportId && x.Revision == source.Proposal.SourceReportRevision && x.Status == OnlineReportStatus.Approved, ct)
                ?? throw new ConflictException("Không tìm thấy báo cáo khảo sát đã duyệt.");
            var survey = ConsultationRepository.ReadContent(report);
            destination = survey.Latitude is >= -90 and <= 90 && survey.Longitude is >= -180 and <= 180
                ? new SiteVisitCoordinates((decimal)survey.Latitude.Value, (decimal)survey.Longitude.Value) : null;
            if (destination is not { IsValid: true } && survey.Boundary is { } boundary)
            {
                var center = BoundaryGeometry.Center(boundary);
                destination = new(center.Latitude, center.Longitude);
            }
        }
        if (destination is not { IsValid: true })
            throw new ConflictException("Báo cáo khảo sát thiếu vị trí Farm hợp lệ để định tuyến.");
        return (destination, price, crop, expires);
    }

    internal static async Task<InstallationTripPlan> PlanFieldTripAsync(ISiteVisitRepository sites, ISiteVisitRoutingClient routing,
        InstallationTripRequest request, SiteVisitCoordinates destination, DateTimeOffset now, CancellationToken ct, decimal? chargedMeters = null)
    {
        if (string.IsNullOrWhiteSpace(request.OfficeCode) || request.PreparationMinutes is not >= 0 ||
            request.InstallationMinutes is not > 0 || request.AppointmentAt <= now)
            throw new BusinessRuleException("Chọn trụ sở, giờ hẹn tương lai và thời lượng chuẩn bị, làm việc hợp lệ.");
        var office = (await sites.ListOfficesAsync(ct)).SingleOrDefault(x => x.Code == request.OfficeCode);
        if (office?.Coordinates is not { IsValid: true } origin)
            throw new BusinessRuleException("Trụ sở đã chọn chưa có tọa độ hợp lệ.");

        var outboundTask = routing.FindAsync(origin, destination, ct);
        var inboundTask = routing.FindAsync(destination, origin, ct);
        await Task.WhenAll(outboundTask, inboundTask);
        var outbound = await outboundTask;
        var inbound = await inboundTask;
        if (outbound.DurationSeconds is < 0 or > int.MaxValue || inbound.DurationSeconds is < 0 or > int.MaxValue)
            throw new BusinessRuleException("OSRM trả thời gian di chuyển không hợp lệ.");
        var outboundSeconds = (int)decimal.Ceiling(outbound.DurationSeconds);
        var returnSeconds = (int)decimal.Ceiling(inbound.DurationSeconds);
        var appointment = request.AppointmentAt.ToUniversalTime();
        try
        {
            var latest = appointment.AddSeconds(-outboundSeconds);
            var earliest = latest.AddMinutes(-request.PreparationMinutes.GetValueOrDefault());
            var completion = appointment.AddMinutes(request.InstallationMinutes.GetValueOrDefault());
            var expectedReturn = completion.AddSeconds(returnSeconds);
            if (earliest <= now)
                throw new ConflictException("Giờ bắt đầu công tác dự kiến đã qua. Hãy chọn giờ hẹn mới.");
            return new(office.Code, office.Label, request.PreparationMinutes.GetValueOrDefault(), request.InstallationMinutes.GetValueOrDefault(),
                outboundSeconds, returnSeconds, earliest, latest, appointment, completion, expectedReturn,
                chargedMeters ?? outbound.DistanceMeters, inbound.DistanceMeters, outbound.Geometry, inbound.Geometry);
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new BusinessRuleException("Thời gian công tác nằm ngoài khoảng ngày giờ hợp lệ.");
        }
    }

    private async Task<JobSurvey> ReadSurveyAsync(DeviceProposal proposal, bool includeEmail, CancellationToken ct)
    {
        var report = await db.Set<OnlineConsultationReport>().AsNoTracking().SingleAsync(x => x.Id == proposal.SourceReportId, ct);
        var content = ConsultationRepository.ReadContent(report);
        var zones = JsonSerializer.Deserialize<ApprovedRentalZone[]>(proposal.ApprovedRentalZonesJson!,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        return new(proposal.Consultation.CustomerName, proposal.Consultation.Phone, content.FarmName, content.Address,
            content.Boundary, content.Description, content.MonitoringNeeds, content.Notes, zones.Select(zone =>
            {
                var source = content.Zones.Single(x => x.Key == zone.SourceZoneKey);
                return new JobSurveyZone(zone.SurveyZoneId, source.Name, source.Crop, source.DeclaredAreaHa, source.Boundary,
                    source.Terrain, source.Description, source.Power, source.PowerNotes, source.Monitoring, source.OtherMonitoring,
                    source.Problem, source.Notes, zone.Devices.Select(x => new JobSurveyDevice(x.Snapshot.ProductName, x.Snapshot.Sku,
                        x.Snapshot.Quantity, x.Snapshot.InstallationLocation, x.Snapshot.TechnicalSpecifications)).ToArray());
            }).ToArray(), content.Images, includeEmail ? proposal.Consultation.Email : null);
    }
    public async Task<int> AssignAsync(int id, bool create, int actorId, JobAssignmentRequest request, DateTimeOffset now, CancellationToken ct)
    {
        InstallationTripPlan? trip = null;
        if (request.Trip is { } tripRequest)
        {
            if (tripRequest.AppointmentAt != request.ScheduledAt || request.ScheduledEndAt is not null)
                throw new BusinessRuleException("Giờ hẹn phải khớp kế hoạch. Giờ kết thúc được tính từ thời lượng lắp đặt.");
            var requestId = create ? id : await db.InstallationJobs.Where(x => x.Id == id)
                .Select(x => (int?)x.InstallationRequestId).SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("Không tìm thấy công việc lắp đặt.");
            // An affected replacement keeps the saved route. PrepareTransferAsync
            // checks the same office/durations and the candidate's own preparation.
            if (request.ReplacementPreparationMinutes == null)
                trip = await PreviewTripAsync(requestId, actorId, tripRequest, ct);
        }
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Stable user ordering serializes eligibility changes without opposing user locks.
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id IN ({actorId}, {request.TechnicianId}) ORDER BY id FOR NO KEY UPDATE").ToArrayAsync(ct);
        if (!(await RolesAsync(actorId, ct)).Contains(RoleNames.FarmAdministrator)) throw new AccessDeniedException("Cần quyền quản trị viên.");
        if (!(await RolesAsync(request.TechnicianId, ct)).Contains(RoleNames.Technician)) throw new BusinessRuleException("Chọn kỹ thuật viên đang hoạt động.");
        InstallationJob job;
        InstallationTripPlan? transfer = null;
        bool requiresAcceptance;
        bool cropConversion;
        if (create) await CropConversionInstallation.LockForRequestAsync(db, id, ct);
        else await CropConversionInstallation.LockForJobAsync(db, id, ct);
        if (create)
        {
            var installation = await db.InstallationRequests.FromSqlInterpolated($"SELECT * FROM installation_requests WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("Không tìm thấy yêu cầu lắp đặt.");
            if (installation.Status != InstallationRequestStatus.APPROVED) throw new ConflictException("Duyệt yêu cầu lắp đặt trước khi xếp lịch.");
            if (await db.InstallationJobs.AnyAsync(x => x.InstallationRequestId == id, ct)) throw new ConflictException("Yêu cầu này đã có công việc lắp đặt.");
            cropConversion = installation.CropConversionEstimateId.HasValue;
            requiresAcceptance = installation.SurveyZoneLinksJson is not null || installation.RentalSupplementId.HasValue || cropConversion;
            if (cropConversion)
                CropConversionInstallation.RequireReady(await CropConversionInstallation.LoadAsync(db, installation, ct), clock.GetUtcNow());
            else if (await ZoneExpansionRepository.ForProposalAsync(db, installation.ProposalId, ct) is { } expansion)
                await ZoneExpansionRepository.RequireInstallationAsync(db, await ZoneExpansionRepository.LockAsync(db, expansion.Id, ct), clock.GetUtcNow(), ct);
            else if (installation.RentalSupplementId is int supplement)
                await RentalSupplementInstallation.ReadyAsync(db, supplement, clock.GetUtcNow(), ct);
            else if (requiresAcceptance) await ElectronicRentalFlow.RequireSignedAsync(db, id, ct);
            job = new() { InstallationRequestId = id, CreatedAt = now };
            db.InstallationJobs.Add(job);
        }
        else
        {
            job = await LockAsync(id, ct);
            var installation = await db.InstallationRequests.AsNoTracking().SingleAsync(x => x.Id == job.InstallationRequestId, ct);
            cropConversion = installation.CropConversionEstimateId.HasValue;
            if (cropConversion)
                CropConversionInstallation.RequireReady(await CropConversionInstallation.LoadAsync(db, installation, ct), clock.GetUtcNow());
            if (job.Revision != request.ExpectedRevision) throw new ConflictException("Công việc đã thay đổi. Vui lòng tải lại trước khi phân công.");
            if (job.Status == InstallationJobStatus.PENDING_ACCEPTANCE && job.AcceptanceDeadlineAt <= clock.GetUtcNow())
                await ExpireAsync(job, clock.GetUtcNow(), ct);
            requiresAcceptance = job.AcceptanceDeadlineAt.HasValue;
            if (requiresAcceptance && !cropConversion && job.TripPlanJson != null)
                transfer = await PrepareTransferAsync(job, installation, request, actorId, ct);
            if (transfer != null) trip = transfer;
            if (transfer == null && await db.Set<InstallationTrip>().AnyAsync(x => x.JobId == job.Id, ct))
                throw new ConflictException("Nhiệm vụ đã có chuyến công tác. Dùng lịch lắp đặt bổ sung khi cần.");
            if (transfer == null && job.Status is not (InstallationJobStatus.ASSIGNED or InstallationJobStatus.IN_PROGRESS or InstallationJobStatus.REWORK or
                InstallationJobStatus.PENDING_ACCEPTANCE or InstallationJobStatus.ACCEPTED or InstallationJobStatus.DECLINED or InstallationJobStatus.ACCEPTANCE_EXPIRED))
                throw new ConflictException("Không thể phân công lại công việc ở trạng thái hiện tại.");
            job.Revision++;
        }
        now = clock.GetUtcNow();
        if (transfer == null && request.ReplacementPreparationMinutes != null)
            throw new ConflictException("Chỉ nhập kế hoạch riêng khi điều phối thay thế.");
        if (requiresAcceptance != (trip is not null))
            throw new BusinessRuleException("Cần lập kế hoạch di chuyển cho yêu cầu lắp đặt tại Farm mới.");
        var workStart = trip?.EarliestDepartureAt ?? request.ScheduledAt.ToUniversalTime();
        if (workStart <= now) throw new ConflictException("Giờ bắt đầu công tác đã qua. Hãy chọn lịch mới.");
        var end = trip?.ExpectedCompletionAt ?? (request.ScheduledEndAt ?? request.ScheduledAt.AddHours(2)).ToUniversalTime();
        await Mf01Calendar.EnsureFreeAsync(db, request.TechnicianId, workStart, trip?.ExpectedReturnAt ?? end,
            create ? null : job.Id, null, ct, now, trip is not null, request.ScheduledAt);
        if (!create && transfer == null)
            await InstallationStockRepository.DiscardBeforePickupAsync(db, job.Id, now, ct);
        if (workStart <= clock.GetUtcNow()) throw new ConflictException("Đã quá giờ chuẩn bị.");
        if (!cropConversion && trip != null && transfer == null)
        {
            var source = await db.InstallationRequests.SingleAsync(x => x.Id == job.InstallationRequestId, ct);
            if (source.RentalSupplementId != null || await ZoneExpansionRepository.ForProposalAsync(db, source.ProposalId, ct) != null)
                await ValidateTimeScopeAsync(db, source, trip, clock.GetUtcNow(), ct);
        }
        job.ScheduledEndAt = end;
        job.TripStartAt = trip?.EarliestDepartureAt;
        job.TripEndAt = trip?.ExpectedReturnAt;
        job.TripPlanJson = trip is null ? null : JsonSerializer.Serialize(trip, TripJson);
        var previousTechnician = job.TechnicianId;
        job.TechnicianId = request.TechnicianId;
        job.ScheduledAt = request.ScheduledAt.ToUniversalTime();
        job.Status = requiresAcceptance ? InstallationJobStatus.PENDING_ACCEPTANCE : InstallationJobStatus.ASSIGNED;
        job.AcceptanceDeadlineAt = requiresAcceptance ? (now.AddHours(5) < workStart ? now.AddHours(5) : workStart) : null;
        History(job, create ? InstallationJobAction.ASSIGNED : InstallationJobAction.REASSIGNED, actorId, request.Note.Trim(), now);
        await db.SaveChangesAsync(ct);
        await WorkflowNotifications.AddForUserAsync(db, job.TechnicianId, "Phân công lắp đặt", $"Bạn được giao nhiệm vụ lắp đặt #{job.Id}. Mở công việc để xem lịch và phản hồi.", now, ct);
        if (previousTechnician != 0 && previousTechnician != job.TechnicianId)
            await WorkflowNotifications.AddForUserAsync(db, previousTechnician, "Đã thay đổi phân công lắp đặt", $"Bạn không còn được giao công việc lắp đặt #{job.Id}.", now, ct);
        var ownerId = await db.InstallationRequests.Where(x => x.Id == job.InstallationRequestId).Select(x => x.OwnerId).SingleAsync(ct);
        await WorkflowNotifications.AddForUserAsync(db, ownerId, "Đã cập nhật lịch lắp đặt",
            $"Yêu cầu lắp đặt #{job.InstallationRequestId} đã được cập nhật lịch hẹn.", now, ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return job.Id;
    }

    public async Task RespondAsync(int id, int actorId, JobResponseRequest request, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actorId} FOR NO KEY UPDATE").ToArrayAsync(ct);
        if (!(await RolesAsync(actorId, ct)).Contains(RoleNames.Technician))
            throw new AccessDeniedException("Cần tài khoản kỹ thuật viên đang hoạt động.");
        await CropConversionInstallation.LockForJobAsync(db, id, ct);
        var job = await LockAsync(id, ct);
        now = clock.GetUtcNow();
        if (job.TechnicianId != actorId) throw new AccessDeniedException("Chỉ kỹ thuật viên được phân công mới có thể phản hồi.");
        var assignment = await db.InstallationRequests.AsNoTracking().SingleAsync(x => x.Id == job.InstallationRequestId, ct);
        if (assignment.CropConversionEstimateId.HasValue)
            CropConversionInstallation.RequireReady(await CropConversionInstallation.LoadAsync(db, assignment, ct), now);
        if (job.Revision != request.ExpectedRevision || job.Status != InstallationJobStatus.PENDING_ACCEPTANCE)
            throw new ConflictException("Nhiệm vụ đã thay đổi hoặc không còn chờ tiếp nhận.");
        if (job.AcceptanceDeadlineAt is not { } deadline || deadline <= now)
            throw new ConflictException("Nhiệm vụ đã quá hạn tiếp nhận.");
        if (request.Accept == true)
        {
            await Mf01Calendar.EnsureFreeAsync(db, actorId, job.TripStartAt ?? job.ScheduledAt,
                job.TripEndAt ?? job.ScheduledEndAt, job.Id, null, ct, now, job.TripStartAt.HasValue, job.ScheduledAt);
            job.Status = InstallationJobStatus.ACCEPTED;
            await RecordTransferResponseAsync(job, "ACCEPTED", now, null, ct);
            History(job, InstallationJobAction.ACCEPTED, actorId, "Đã tiếp nhận, chờ chuẩn bị thiết bị.", now);
        }
        else
        {
            await RecordTransferResponseAsync(job, "DECLINED_ASSIGNMENT", now, request.Reason, ct);
            job.Status = InstallationJobStatus.DECLINED;
            History(job, InstallationJobAction.DECLINED, actorId, request.Reason!.Trim(), now);
            await NotifyReassignAsync(job, "Kỹ thuật viên từ chối nhiệm vụ lắp đặt", now, ct);
        }
        job.Revision++;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task ExpireAssignmentsAsync(DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var jobs = await db.InstallationJobs.FromSqlInterpolated($"""
            SELECT * FROM installation_jobs WHERE status = 'PENDING_ACCEPTANCE' AND acceptance_deadline_at <= {now}
            ORDER BY id LIMIT 100 FOR UPDATE SKIP LOCKED
            """).ToListAsync(ct);
        foreach (var job in jobs)
        {
            await ExpireAsync(job, now, ct);
            await NotifyReassignAsync(job, "Nhiệm vụ lắp đặt quá hạn tiếp nhận", now, ct);
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task ExpireAsync(InstallationJob job, DateTimeOffset now, CancellationToken ct)
    {
        var actor = await db.Set<InstallationJobHistory>().Where(x => x.JobId == job.Id &&
            (x.Action == InstallationJobAction.ASSIGNED || x.Action == InstallationJobAction.REASSIGNED))
            .OrderByDescending(x => x.Id).Select(x => x.UserId).FirstAsync(ct);
        await RecordTransferResponseAsync(job, "EXPIRED", now, null, ct);
        job.Status = InstallationJobStatus.ACCEPTANCE_EXPIRED;
        job.Revision++;
        History(job, InstallationJobAction.ACCEPTANCE_EXPIRED, actor, "Hệ thống ghi nhận quá hạn tiếp nhận.", now);
    }

    private Task NotifyReassignAsync(InstallationJob job, string title, DateTimeOffset now, CancellationToken ct) =>
        WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, title,
            $"Yêu cầu lắp đặt #{job.InstallationRequestId}: Nhiệm vụ #{job.Id} đã giải phóng lịch. Hãy phân công lại.", now, ct);
    public async Task StartAsync(int id, int actorId, int expectedRevision, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actorId} FOR NO KEY UPDATE").ToArrayAsync(ct);
        if (!(await RolesAsync(actorId, ct)).Contains(RoleNames.Technician)) throw new AccessDeniedException("Cần quyền kỹ thuật viên.");
        var job = await LockAsync(id, ct);
        if (job.TechnicianId != actorId) throw new AccessDeniedException("Chỉ kỹ thuật viên được phân công mới được bắt đầu công việc này.");
        if (job.Revision != expectedRevision || job.Status != InstallationJobStatus.ASSIGNED) throw new ConflictException("Công việc đã thay đổi hoặc đã bắt đầu.");
        now = clock.GetUtcNow();
        Mf01Departure.RequireValid(now, job.ScheduledAt);
        var workEnd = TechnicianCalendar.ActualWorkEnd(now, job.ScheduledAt, job.ScheduledEndAt);
        await Mf01Calendar.EnsureFreeAsync(db, actorId, now, workEnd, job.Id, null, ct, now);
        job.Status = InstallationJobStatus.IN_PROGRESS; job.Revision++;
        History(job, InstallationJobAction.STARTED, actorId, "Đã bắt đầu công việc lắp đặt.", now);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
    }
    private async Task<InstallationJob> LockAsync(int id, CancellationToken ct) =>
        await db.InstallationJobs.FromSqlInterpolated($"SELECT * FROM installation_jobs WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct)
        ?? throw new NotFoundException("Không tìm thấy công việc lắp đặt.");
    private static void History(InstallationJob job, InstallationJobAction action, int actorId, string note, DateTimeOffset now) =>
        job.History.Add(new() { Action = action, UserId = actorId, TechnicianId = job.TechnicianId, ScheduledAt = job.ScheduledAt, ScheduledEndAt = job.ScheduledEndAt, Note = note, CreatedAt = now });
}
