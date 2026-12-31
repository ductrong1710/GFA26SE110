using FluentValidation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

// Registered explicitly by the isolated integration fixture, never bound from application configuration.
public sealed record FarmRentalTestingOptions(bool Enabled);

public sealed partial class ConsultationRepository(AppDbContext db, TimeProvider clock, IServiceScopeFactory scopes,
    FarmMonitoring.Application.Features.Alerts.EmailDeliverySettings? emailSettings = null,
    FarmMonitoring.Application.Features.Consultations.BoundaryRuntimeOptions? runtimeOptions = null,
    IPayOsClient? conversionPaymentProvider = null,
    ILogger<ConsultationRepository>? logger = null) : IConsultationRepository
{
    public async Task CreateAsync(Consultation consultation, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        db.Consultations.Add(consultation);
        await db.SaveChangesAsync(ct);
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Yêu cầu tư vấn mới",
            $"Yêu cầu tư vấn #{consultation.Id} đang chờ phân công nhân viên.",
            consultation.CreatedAt, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<PagedResult<ConsultationSummary>> ListAsync(int engineerId, bool administrator, ConsultationQuery query, CancellationToken ct)
    {
        var rows = db.Consultations.AsNoTracking().Where(x => administrator
            ? !query.Inbox || x.EngineerId == null && (x.Status == ConsultationStatus.NEW || x.Status == ConsultationStatus.NEEDS_REASSIGNMENT)
            : x.EngineerId == engineerId);
        if (query.PendingAcceptance) rows = rows.Where(x => x.Status == ConsultationStatus.PENDING_ACCEPTANCE);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            var id = int.TryParse(search.TrimStart('#'), out var parsed) ? parsed : 0;
            rows = rows.Where(x => x.Id == id || x.ServiceNeed.Contains(search) ||
                administrator && (x.CustomerName.Contains(search) || x.FarmLocation.Contains(search)));
        }
        var reports = db.Set<OnlineConsultationReport>().AsNoTracking();
        if (query.PendingOnlineReview)
            rows = rows.Where(x => administrator && reports.Any(r => r.ConsultationId == x.Id && r.Status == OnlineReportStatus.Pending));
        var skip = (query.Page - 1) * query.PageSize;
        if (!administrator)
        {
            var assigned = await rows.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).Skip(skip).Take(query.PageSize)
                .Select(x => new ConsultationSummary(x.Id, x.ServiceNeed, x.Status.ToString(), x.CreatedAt,
                    x.CustomerName, null, null, x.Channel ?? x.PreferredChannel,
                    reports.Where(r => r.ConsultationId == x.Id).OrderByDescending(r => r.Revision)
                        .Select(r => r.Status.ToString()).FirstOrDefault(), null, null, null, db.Set<RentalAdjustment>()
                        .Where(a => a.ConsultationId == x.Id && a.Status != RentalAdjustmentStatus.COMPLETED)
                        .Select(a => a.Status.ToString()).FirstOrDefault())).ToArrayAsync(ct);
            var ids = assigned.Where(x => x.Channel != "ONLINE").Select(x => x.Id).ToArray();
            var visits = await db.Set<SiteVisitProposal>().Where(p => ids.Contains(p.ConsultationId))
                .GroupBy(p => p.ConsultationId)
                .Select(g => g.OrderByDescending(p => p.Revision).Select(p => new
                {
                    p.ConsultationId, p.Channel, p.ReviewStatus, p.ScheduledAt, p.ProposedAt, p.WorkStatus
                }).First()).ToDictionaryAsync(p => p.ConsultationId, ct);
            for (var i = 0; i < assigned.Length; i++)
            {
                if (visits.GetValueOrDefault(assigned[i].Id) is { Channel: "ON_SITE", ReviewStatus: "APPROVED" } visit)
                    assigned[i] = assigned[i] with
                    {
                        SiteVisitAppointmentAt = visit.ScheduledAt != null ? visit.ProposedAt : null,
                        SiteVisitWorkStatus = visit.WorkStatus
                    };
            }
            return new(assigned, await rows.CountAsync(ct), query.Page, query.PageSize);
        }

        var now = DateTimeOffset.UtcNow;
        var transactions = db.Set<PayOsTransaction>();
        var payments = from lead in rows
                       let visit = db.Set<SiteVisitProposal>().Where(x => x.ConsultationId == lead.Id)
                           .OrderByDescending(x => x.Revision).FirstOrDefault()
                       let visitOrder = transactions.Where(x => x.ProposalId == visit!.Id && x.PaymentType == "SITE_VISIT")
                           .OrderByDescending(x => x.Id).FirstOrDefault()
                       let plan = db.DeviceProposals.Where(x => x.ConsultationId == lead.Id && x.SourceReportId != null)
                           .OrderByDescending(x => x.Revision).FirstOrDefault()
                       let hold = db.Set<RentalStockHold>().Where(x => x.DeviceProposalId == plan!.Id)
                           .OrderBy(x => x.Status == RentalStockHoldStatus.Released).ThenByDescending(x => x.Id).FirstOrDefault()
                       let depositOrder = transactions.Where(x => x.RentalStockHoldId == hold!.Id &&
                           x.RentalProposalId == plan!.Id && x.PaymentType == "RENTAL_DEPOSIT")
                           .OrderByDescending(x => x.Id).FirstOrDefault()
                       select new
                       {
                           Lead = lead,
                           Appointment = lead.Channel != "ONLINE" && visit != null && visit.Channel == "ON_SITE"
                               && visit.ScheduledAt != null && visit.ReviewStatus == "APPROVED" ? visit.ProposedAt : null,
                           WorkStatus = lead.Channel != "ONLINE" && visit != null && visit.Channel == "ON_SITE"
                               && visit.ReviewStatus == "APPROVED" ? visit.WorkStatus : null,
                           Adjustment = db.Set<RentalAdjustment>().Where(x => x.ConsultationId == lead.Id && x.Status != RentalAdjustmentStatus.COMPLETED)
                               .Select(x => x.Status.ToString()).FirstOrDefault(),
                           Visit = lead.Channel == "ONLINE" || visit == null || visit.Channel != "ON_SITE" ? null
                               : visit.AmountVnd == 0 ? "FREE" : visit.Payment != null ? "SUCCEEDED"
                               : visitOrder == null ? "UNPAID"
                               : visitOrder.Status == "PENDING" && visitOrder.ExpiresAt <= now ? "RECONCILIATION_REQUIRED"
                               : visitOrder.Status,
                           Rental = plan == null ? null : plan.Status == ProposalStatus.SUPERSEDED ? "SUPERSEDED" : plan.Status == ProposalStatus.CANCELLED ? "CANCELLED"
                               : plan.Status == ProposalStatus.DEPOSIT_CONFIRMED || plan.DepositConfirmedAt != null ? "SUCCEEDED"
                               : plan.Status == ProposalStatus.WAITING_CUSTOMER_RESPONSE ? "EXPIRED"
                               : depositOrder == null ? "UNPAID"
                               : depositOrder.Status == "PENDING" && depositOrder.ExpiresAt <= now ? "RECONCILIATION_REQUIRED"
                               : depositOrder.Status
                       };
        payments = query.Payment switch
        {
            "NONE" => payments.Where(x => x.Visit == null && x.Rental == null),
            "VISIT_WAITING" => payments.Where(x => x.Visit == "UNPAID" || x.Visit == "PENDING" || x.Visit == "CREATING" || x.Visit == "FAILED"),
            "VISIT_PAID" => payments.Where(x => x.Visit == "SUCCEEDED"),
            "DEPOSIT_WAITING" => payments.Where(x => x.Rental == "UNPAID" || x.Rental == "PENDING" || x.Rental == "CREATING" || x.Rental == "FAILED"),
            "DEPOSIT_PAID" => payments.Where(x => x.Rental == "SUCCEEDED"),
            "DEPOSIT_EXPIRED" => payments.Where(x => x.Rental == "EXPIRED"),
            "RECONCILIATION_REQUIRED" => payments.Where(x => x.Visit == "RECONCILIATION_REQUIRED" || x.Rental == "RECONCILIATION_REQUIRED"),
            _ => payments
        };
        var total = await payments.CountAsync(ct);
        var items = await payments.OrderBy(x => x.Lead.CreatedAt).ThenBy(x => x.Lead.Id).Skip(skip).Take(query.PageSize)
            .Select(x => new ConsultationSummary(x.Lead.Id, x.Lead.ServiceNeed, x.Lead.Status.ToString(), x.Lead.CreatedAt,
                x.Lead.CustomerName, x.Lead.FarmLocation, x.Lead.Engineer == null ? null : x.Lead.Engineer.FullName, x.Lead.Channel ?? x.Lead.PreferredChannel,
                reports.Where(r => r.ConsultationId == x.Lead.Id).OrderByDescending(r => r.Revision)
                    .Select(r => r.Status.ToString()).FirstOrDefault(),
                reports.Where(r => r.ConsultationId == x.Lead.Id).OrderByDescending(r => r.Revision)
                    .Select(r => r.SubmittedAt).FirstOrDefault(), x.Visit, x.Rental, x.Adjustment,
                reports.Where(r => r.ConsultationId == x.Lead.Id).OrderByDescending(r => r.Revision)
                    .Select(r => r.SubmittedAt == null ? null : db.Users
                        .Where(user => user.Id == (x.Lead.History
                            .Where(h => h.Action == ConsultationAction.SURVEY_REPORT_SUBMITTED &&
                                h.CreatedAt == r.SubmittedAt && h.UserId != null)
                            .OrderByDescending(h => h.Id).Select(h => h.UserId).FirstOrDefault() ?? r.EngineerId))
                        .Select(user => user.FullName).FirstOrDefault()).FirstOrDefault(), x.Lead.OwnerId)
            {
                SiteVisitAppointmentAt = x.Appointment,
                SiteVisitWorkStatus = x.WorkStatus
            }).ToArrayAsync(ct);
        return new(items, total, query.Page, query.PageSize);
    }

    public Task<int?> GetZoneExpansionIdAsync(int id, CancellationToken ct) => db.Set<RentalZoneExpansion>()
        .Where(x => x.ConsultationId == id).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);

    public Task<Consultation?> GetAsync(int id, CancellationToken ct) =>
        db.Consultations.AsNoTracking().Include(x => x.History).SingleOrDefaultAsync(x => x.Id == id, ct);

    public IAsyncEnumerable<string> OwnerContactPhones(int ownerId) =>
        db.Consultations.AsNoTracking().Where(x => x.OwnerId == ownerId && x.Phone != "")
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Select(x => x.Phone).AsAsyncEnumerable();

    private IQueryable<OwnerConsultation> ToOwnerConsultations(IQueryable<Consultation> rows)
    {
        var open = OpenConsultations();
        return rows
            .Select(x => new OwnerConsultation(x.Id, x.FarmLocation, x.FarmArea, x.CropType,
                x.ServiceNeed, x.Content, x.PreferredChannel,
                x.Status == ConsultationStatus.IN_PROGRESS && !open.Any(active => active.Id == x.Id)
                    ? nameof(ConsultationStatus.COMPLETED) : x.Status.ToString(), x.CreatedAt));
    }

    public async Task<PagedResult<OwnerConsultation>> OwnerConsultationsAsync(int ownerId, PageQuery query, CancellationToken ct)
    {
        var rows = db.Consultations.AsNoTracking().Where(x => x.OwnerId == ownerId);
        var total = await rows.CountAsync(ct);
        var items = await ToOwnerConsultations(rows.OrderByDescending(x => x.Id).Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)).ToArrayAsync(ct);
        return new(items, total, query.Page, query.PageSize);
    }

    public Task<OwnerConsultation?> OwnerConsultationAsync(int ownerId, int id, CancellationToken ct) =>
        ToOwnerConsultations(db.Consultations.AsNoTracking().Where(x => x.OwnerId == ownerId && x.Id == id))
            .SingleOrDefaultAsync(ct);

    public Task<Dictionary<int, string>> GetParticipantNamesAsync(int[] ids, CancellationToken ct) =>
        db.Users.AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);

    public async Task<PagedResult<ConsultationSummary>> FarmConsultationsAsync(int farmId, int userId, bool administrator, PageQuery query, CancellationToken ct)
    {
        var rows = db.Consultations.AsNoTracking().Where(x => x.FarmId == farmId && (administrator || x.OwnerId == userId));
        var total = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new ConsultationSummary(x.Id, x.ServiceNeed, x.Status.ToString(), x.CreatedAt)).ToArrayAsync(ct);
        return new(items, total, query.Page, query.PageSize);
    }

    public async Task AssignAsync(int id, int administratorId, AssignConsultationRequest request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var engineerId = request.EngineerId;
        var preferredCropEngineer = await PreferredCropEngineerAsync(id, ct);
        var ids = new[] { engineerId, administratorId, request.ExpectedEngineerId ?? 0, preferredCropEngineer ?? 0 };
        // Lock in user-ID order before the consultation. The workload is read after the locks are held.
        var locked = await db.Users.FromSqlInterpolated(
            $"SELECT * FROM users WHERE id = ANY ({ids}) ORDER BY id FOR NO KEY UPDATE").AsNoTracking().ToArrayAsync(ct);
        if (!locked.Any(x => x.Id == administratorId && x.IsActive) ||
            !await db.UserRoles.AnyAsync(x => x.UserId == administratorId && x.Role.Name == RoleNames.FarmAdministrator, ct))
            throw new AccessDeniedException("Cần quyền quản trị viên.");
        var row = await LockAsync(id, ct);
        var adjustment = await OpenAdjustmentAsync(id, ct);
        if (adjustment != null)
            await EnsureAdjustmentAssignmentAsync(row, adjustment, RentalAdjustmentStatus.WAITING_ASSIGNMENT, ct);
        else if (await OrdinaryAssignmentBlockAsync(row, ct) is { } blocked) throw new ConflictException(blocked);
        var previousEngineerId = row.EngineerId;
        var replacingPending = row.Status == ConsultationStatus.PENDING_ACCEPTANCE;
        if (previousEngineerId != request.ExpectedEngineerId ||
            replacingPending != request.ExpectedAssignmentId.HasValue ||
            row.Status is not (ConsultationStatus.NEW or ConsultationStatus.IN_PROGRESS or
                ConsultationStatus.NEEDS_REASSIGNMENT or ConsultationStatus.PENDING_ACCEPTANCE))
            throw new ConflictException("Phân công đã thay đổi hoặc hồ sơ đã đóng. Vui lòng tải lại hồ sơ.");
        if (replacingPending)
        {
            var start = await AssignmentStarts(id).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
            if (previousEngineerId is null || start is null || start.Id != request.ExpectedAssignmentId ||
                clock.GetUtcNow() >= start.CreatedAt + ConsultationAssignmentAttempt.ResponseWindow)
                throw new ConflictException("Lượt phân công không còn hiệu lực. Vui lòng tải lại hồ sơ.");
            if (string.IsNullOrWhiteSpace(request.ReplacementReason))
                throw new ValidationException("Nhập lý do thay thế kỹ sư đang chờ tiếp nhận.");
        }
        var requests = await AssignmentRequestHistory(id, ct);
        await EnsureNoUnresolvedPayment(id, ct);
        var cropReconsultation = await IsCropReconsultingAsync(id, ct);
        var currentPreferred = await PreferredCropEngineerAsync(id, ct);
        if (currentPreferred != preferredCropEngineer)
            throw new ConflictException("Lượt tư vấn lại đã thay đổi. Vui lòng tải lại.");
        if (currentPreferred is int preferred && preferred != engineerId &&
            (await AssignmentCandidates(row, requests, ct, preferred)).SingleOrDefault() is { CanAssign: true })
            throw new ConflictException("Ưu tiên kỹ sư đã phụ trách hồ sơ đang còn khả dụng.");

        var selected = (await AssignmentCandidates(row, requests, ct, engineerId, adjustment)).SingleOrDefault();
        if (selected is null || !locked.Any(x => x.Id == engineerId))
            throw new BusinessRuleException("Chọn nhân viên tư vấn đang hoạt động.");
        if (!selected.CanAssign) throw new ConflictException(selected.BlockedReason!);
        var visit = await db.Set<SiteVisitProposal>().Where(p => p.ConsultationId == id)
            .OrderByDescending(p => p.Revision).FirstOrDefaultAsync(ct);
        var handoff = false;
        if (!cropReconsultation && adjustment is null && visit is { ScheduledAt: not null, ProposedAt: { } appointment, ReviewStatus: "APPROVED" or "RESCHEDULE_REQUESTED" })
        {
            await LockEngineerCalendarAsync(engineerId, ct);
            if (visit.DepartedAt != null || !SiteVisitLeadTimePolicy.TryResolveWorkStartAt(visit, out var start) ||
                request.ExpectedScheduleRevision.HasValue && request.ExpectedScheduleRevision != visit.Revision)
                throw new ConflictException("Lịch đã thay đổi hoặc không còn đủ thời gian chuẩn bị.");
            handoff = await TransferForReschedulingAsync(visit, ct);
            if (handoff)
            {
                if (request.ExpectedScheduleRevision != visit.Revision || request.ReplacementPreparationMinutes != null ||
                    string.IsNullOrWhiteSpace(request.ReplacementReason))
                    throw new ConflictException("Hãy tải lại lịch và ghi lý do phân công người mới hẹn lại với khách.");
                visit.AffectedAt ??= clock.GetUtcNow();
                visit.ReviewStatus = "RESCHEDULE_REQUESTED";
            }
            else if (SiteVisitLeadTimePolicy.TryCalculateExpectedDepartureAt(visit, out var departure) &&
                visit.PreparationDurationSeconds is > 0)
                visit.WorkStartAt = await new Mf01ScheduleRepository(db, clock).ReplacementStartAsync("survey", id,
                    departure, departure.AddSeconds(-(double)visit.PreparationDurationSeconds.Value),
                    request.ReplacementPreparationMinutes, ct);
            else if (start <= clock.GetUtcNow() || request.ReplacementPreparationMinutes != null)
                throw new ConflictException("Không đủ dữ liệu kế hoạch thay thế.");
            var last = await Mf01Journal.Events(db, "survey", id).Where(x => x.Source == null).MaxAsync(x => (long?)x.Id, ct) ?? 0;
            if ((request.ExpectedEventId ?? 0) != last)
                throw new ConflictException("Hãy tải lại lịch trước khi thay đổi phân công.");
            db.Add(new Mf01ScheduleEvent { Kind = "survey", ResourceId = id, Revision = visit.Revision,
                Action = "REASSIGNED", ActorId = administratorId, PreviousEmployeeId = previousEngineerId,
                EmployeeId = engineerId, At = clock.GetUtcNow(), AppointmentAt = appointment, PreviousAt = appointment,
                Note = Mf01ScheduleRepository.ReplacementNote(request.ReplacementReason, request.ReplacementPreparationMinutes) });
            if (!handoff)
                await RequireAvailableEngineerAsync(id, engineerId, visit.WorkStartAt ?? appointment,
                    visit.ExpectedReturnAt ?? appointment, true, ct);
        }
        var formerEngineerId = previousEngineerId ?? currentPreferred;
        if (row.Status == ConsultationStatus.NEEDS_REASSIGNMENT)
            formerEngineerId = (await db.Set<ConsultationHistory>().Where(x => x.ConsultationId == id &&
                (x.Action == ConsultationAction.ASSIGNMENT_EXPIRED || x.Action == ConsultationAction.ASSIGNMENT_REJECTED))
                .OrderByDescending(x => x.Id).Select(x => x.UserId).FirstOrDefaultAsync(ct)) ?? formerEngineerId;
        var now = clock.GetUtcNow();
        if (replacingPending)
            AddAssignmentEvent(row, administratorId, ConsultationAction.ASSIGNMENT_REPLACED, request.ReplacementReason, now);
        if (adjustment != null)
        {
            adjustment.Status = RentalAdjustmentStatus.WAITING_ACCEPTANCE;
            adjustment.UpdatedAt = now;
        }
        row.EngineerId = engineerId;
        row.Status = ConsultationStatus.PENDING_ACCEPTANCE;
        row.UpdatedAt = now;
        row.History.Add(new() { UserId = administratorId, Action = formerEngineerId == null ? ConsultationAction.ASSIGNED : ConsultationAction.REASSIGNED, Status = row.Status,
            Notes = formerEngineerId == null ? $"Nhân viên tư vấn #{engineerId}" : $"Chuyển từ kỹ sư #{formerEngineerId} sang kỹ sư #{engineerId}", CreatedAt = now });
        var deadline = now + ConsultationAssignmentAttempt.ResponseWindow;
        var path = $"/app/consultations/{id}?step=assignment";
        var link = Uri.TryCreate(emailSettings?.ConsultationAppUrl, UriKind.Absolute, out var appUrl) &&
            appUrl.Scheme is "https" or "http" ? new Uri(appUrl, path).AbsoluteUri : path;
        if (cropReconsultation)
            await WorkflowNotifications.AddWebForUserAsync(db, engineerId, "Yêu cầu tư vấn lại được phân công",
                $"Bạn được phân công tư vấn lại hồ sơ tư vấn #{id}. Hạn phản hồi: {deadline:u}. Mở hồ sơ: {link}", now, ct);
        else
            await WorkflowNotifications.AddForUserAsync(db, engineerId, "Yêu cầu tư vấn được phân công",
                $"Bạn được phân công xử lý yêu cầu tư vấn #{id}{(adjustment is null ? "" : " (điều chỉnh phương án thuê)")}. {(handoff ? "Sau khi tiếp nhận, hãy liên hệ khách để hẹn lịch khảo sát mới. " : "")}Hạn phản hồi: {deadline:u}. Mở hồ sơ: {link}", now, ct, retryEmail: true);
        if (previousEngineerId is int previous && previous != engineerId)
            await WorkflowNotifications.AddForUserAsync(db, previous, "Lượt phân công tư vấn đã được hủy",
                replacingPending
                    ? $"Lượt phân công yêu cầu #{id} đã bị hủy lúc {now:u}. Lý do: {request.ReplacementReason}. Bạn không còn quyền phản hồi lượt này."
                    : $"Hồ sơ tư vấn #{id} đã được chuyển sang kỹ sư khác.", now, ct, retryEmail: true);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task FollowUpAsync(int id, int engineerId, FollowUpRequest request, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockEngineerAsync(engineerId, ct);
        var row = await LockAsync(id, ct);
        if (row.EngineerId != engineerId) throw new AccessDeniedException("Chỉ kỹ sư được phân công mới được cập nhật yêu cầu tư vấn này.");
        if (row.Status != ConsultationStatus.IN_PROGRESS) throw new ConflictException("Yêu cầu tư vấn không ở trạng thái đang xử lý.");
        if (await IsEngineerTaskCompletedAsync(id, ct)) throw new ConflictException("Nhiệm vụ tư vấn đã hoàn thành.");
        row.UpdatedAt = now;
        var result = request.ContactResult.Trim();
        if (result == "AFFECTED_RESCHEDULE_DECLINED" &&
            !await db.Set<SiteVisitProposal>().Where(p => p.ConsultationId == id).OrderByDescending(p => p.Revision)
                .Take(1).AnyAsync(p => p.AffectedAt != null && p.DepartedAt == null && p.ReviewStatus == "RESCHEDULE_REQUESTED", ct))
            throw new ConflictException("Chưa có yêu cầu liên hệ hẹn lại cho lịch bị ảnh hưởng.");
        row.History.Add(new() { UserId = engineerId, Action = ConsultationAction.FOLLOW_UP, Status = row.Status,
            Notes = request.Notes.Trim(), ContactResult = result, NextAction = request.NextAction.Trim(), CreatedAt = now });
        if (result is "AFFECTED_RESCHEDULE_DECLINED" or "SITE_VISIT_LATE")
            await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator,
                result == "SITE_VISIT_LATE" ? "Kỹ sư báo đến muộn" : "Khách hàng không đồng ý hẹn lại",
                $"Yêu cầu #{id}: {request.Notes.Trim()}", now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<Consultation> LockAsync(int id, CancellationToken ct) =>
        await db.Consultations.FromSqlInterpolated($"SELECT * FROM consultations WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy yêu cầu tư vấn.");

    public async Task AddSurveyAsync(FarmSurvey survey, int expectedRevision, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockEngineerAsync(survey.EngineerId, ct);
        var consultation = await LockAsync(survey.ConsultationId, ct);
        if (await IsCropReconsultingAsync(consultation.Id, ct))
            throw new ConflictException("Tư vấn lại sử dụng báo cáo khảo sát đã duyệt của hồ sơ.");
        if (consultation.EngineerId != survey.EngineerId)
            throw new AccessDeniedException("Chỉ kỹ sư được phân công mới được ghi nhận khảo sát.");
        await LoadProcessingHistoryAsync(consultation, ct);
        var visits = await db.Set<SiteVisitProposal>().Include(x => x.Payment).Include(x => x.PayOsTransactions)
            .Where(x => x.ConsultationId == consultation.Id).OrderBy(x => x.Revision).ToListAsync(ct);
        var visit = visits.LastOrDefault();
        if (!SiteVisitService.CanRecordOnSiteSurvey(consultation, visit, visits) || visit?.WorkStatus != "SURVEYING")
            throw new ConflictException("Cần chuyến tại vườn hợp lệ, đã đến nơi, có ảnh xác nhận và đã bắt đầu khảo sát.");
        if (await IsEngineerTaskCompletedAsync(consultation.Id, ct)) throw new ConflictException("Nhiệm vụ tư vấn đã hoàn thành.");
        if (await db.DeviceProposals.AnyAsync(x => x.ConsultationId == survey.ConsultationId && x.Status == ProposalStatus.WAITING_ADMIN, ct))
            throw new ConflictException("Chờ quản trị viên duyệt trước khi thay đổi thông tin nông trại đã gửi.");
        var latest = await db.FarmSurveys.Where(x => x.ConsultationId == survey.ConsultationId).MaxAsync(x => (int?)x.Revision, ct) ?? 0;
        if (latest != expectedRevision) throw new ConflictException("Khảo sát đã thay đổi. Vui lòng tải lại phiên bản mới nhất.");
        survey.Revision = latest + 1;
        db.FarmSurveys.Add(survey);
        consultation.UpdatedAt = survey.CreatedAt;
        consultation.History.Add(new() { UserId = survey.EngineerId, Action = ConsultationAction.SURVEY_RECORDED,
            Status = consultation.Status, CreatedAt = survey.CreatedAt, Notes = $"Đã ghi nhận khảo sát phiên bản {survey.Revision}." });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<PagedResult<SurveySummary>> ListSurveysAsync(int consultationId, PageQuery query, CancellationToken ct)
    {
        var rows = db.FarmSurveys.AsNoTracking().Where(x => x.ConsultationId == consultationId);
        if (!string.IsNullOrWhiteSpace(query.Search)) rows = rows.Where(x => x.FarmName.Contains(query.Search.Trim()));
        var total = await rows.CountAsync(ct);
        var result = await rows.OrderByDescending(x => x.Revision).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new SurveySummary(x.Id, x.Revision, x.FarmName, x.EngineerId, x.CreatedAt)).ToArrayAsync(ct);
        return new(result, total, query.Page, query.PageSize);
    }

    public Task<FarmSurvey?> GetSurveyAsync(int consultationId, int surveyId, CancellationToken ct) =>
        db.FarmSurveys.AsNoTracking().Include(x => x.Zones).Include(x => x.Images).AsSplitQuery().SingleOrDefaultAsync(x => x.Id == surveyId && x.ConsultationId == consultationId, ct);

    private async Task LockEngineerAsync(int id, CancellationToken ct)
    {
        // Serialize with role/status changes so stale eligibility cannot update work.
        var user = await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (user is not { IsActive: true } || !await db.UserRoles.AnyAsync(x => x.UserId == id && x.Role.Name == RoleNames.FarmEngineer, ct))
            throw new AccessDeniedException("Cần quyền kỹ sư nông nghiệp.");
    }

    public async Task BindCustomerAsync(int id, int administratorId, CustomerFarmRequest request, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Stable user lock ordering also serializes with account eligibility changes.
        var locked = await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id IN ({administratorId}, {request.OwnerId}) ORDER BY id FOR UPDATE").ToArrayAsync(ct);
        if (!locked.Any(x => x.Id == administratorId && x.IsActive) || !await db.UserRoles.AnyAsync(x => x.UserId == administratorId && x.Role.Name == RoleNames.FarmAdministrator, ct))
            throw new AccessDeniedException("Cần quyền quản trị viên.");
        if (!locked.Any(x => x.Id == request.OwnerId && x.IsActive) || !await db.UserRoles.AnyAsync(x => x.UserId == request.OwnerId && x.Role.Name == RoleNames.FarmOwner, ct))
            throw new BusinessRuleException("Chọn chủ nông trại đang hoạt động và được gán cho nông trại.");
        var membership = await db.UserFarms.FromSqlInterpolated($"SELECT * FROM user_farms WHERE user_id = {request.OwnerId} AND farm_id = {request.FarmId} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (membership is null) throw new BusinessRuleException("Khách hàng phải là thành viên của nông trại đã chọn.");
        var row = await LockAsync(id, ct);
        if (row.OwnerId == request.OwnerId && row.FarmId == request.FarmId) return;
        if ((row.OwnerId.HasValue && row.OwnerId != request.OwnerId) || row.FarmId.HasValue || row.Status != ConsultationStatus.IN_PROGRESS)
            throw new ConflictException("Chỉ được liên kết nông trại khách hàng một lần khi yêu cầu tư vấn đang được xử lý.");
        row.OwnerId = request.OwnerId; row.FarmId = request.FarmId; row.UpdatedAt = now;
        row.History.Add(new() { Action = ConsultationAction.CUSTOMER_BOUND, UserId = administratorId, Status = row.Status,
            CreatedAt = now, Notes = $"Đã liên kết chủ nông trại #{request.OwnerId} và nông trại #{request.FarmId}." });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
