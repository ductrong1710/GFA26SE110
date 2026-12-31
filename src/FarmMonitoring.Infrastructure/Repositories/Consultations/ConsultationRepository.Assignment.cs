using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ConsultationRepository
{
    private const int AssignmentCapacity = 10;

    // Trips already scheduled before the return-journey migration may use the legacy completion path.
    private static readonly DateTimeOffset ReturnJourneyCutover = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    private IQueryable<SiteVisitProposal> LegacyTrips() => db.Set<SiteVisitProposal>().Where(visit =>
        visit.ScheduledAt < ReturnJourneyCutover && visit.SurveyDurationMinutes == null &&
        visit.ReturnDurationSeconds == null && visit.ExpectedReturnAt == null &&
        visit.ReturnStartedAt == null && visit.ReturnedAt == null);

    private IQueryable<CropConversion> Reconsultations() => db.Set<CropConversion>().Where(x => x.Status == CropConversionStatus.Reconsulting);

    private Task<bool> IsCropReconsultingAsync(int consultationId, CancellationToken ct) =>
        Reconsultations().AnyAsync(x => x.ConsultationId == consultationId, ct);

    private Task<int?> PreferredCropEngineerAsync(int consultationId, CancellationToken ct) =>
        db.Set<CropConversionEstimate>().Where(x => x.Conversion.ConsultationId == consultationId &&
            x.Conversion.Status == CropConversionStatus.Reconsulting && x.ResponseAction == CropConversionResponseAction.Reconsult)
            .OrderByDescending(x => x.Version).Select(x => x.PreferredEngineerId).FirstOrDefaultAsync(ct);

    private IQueryable<Consultation> CompletedEngineerTasks() => db.Consultations.Where(row =>
        !Reconsultations().Any(x => x.ConsultationId == row.Id) &&
        db.Set<OnlineConsultationReport>().Where(report => report.ConsultationId == row.Id)
            .OrderByDescending(report => report.Revision).Take(1).Any(report => report.Status == OnlineReportStatus.Approved) &&
        !db.Set<SiteVisitProposal>().Where(visit => visit.ConsultationId == row.Id)
            .OrderByDescending(visit => visit.Revision).Take(1)
            .Any(visit => visit.Channel == "ON_SITE" && visit.ReviewStatus == "APPROVED" &&
                !(visit.WorkStatus == "COMPLETED" && visit.WorkIssue == null &&
                    (visit.SurveyDurationMinutes > 0 && visit.ReturnDurationSeconds > 0 && visit.ExpectedReturnAt != null &&
                        visit.ReturnStartedAt != null && visit.ReturnedAt >= visit.ReturnStartedAt ||
                        visit.SurveyCompletedAt != null && LegacyTrips().Any(legacy => legacy.Id == visit.Id) &&
                        db.Set<ConsultationHistory>().Any(history => history.ConsultationId == row.Id &&
                            history.Action == ConsultationAction.SITE_VISIT_COMPLETED &&
                            history.CreatedAt == visit.SurveyCompletedAt)))));

    private IQueryable<Consultation> OpenConsultations() => db.Consultations.Where(row =>
        row.Status == ConsultationStatus.NEW || row.Status == ConsultationStatus.PENDING_ACCEPTANCE ||
        row.Status == ConsultationStatus.IN_PROGRESS &&
        (db.Set<RentalAdjustment>().Any(a => a.ConsultationId == row.Id &&
            (a.Status == RentalAdjustmentStatus.ADJUSTING || a.Status == RentalAdjustmentStatus.WAITING_REVIEW)) ||
         !CompletedEngineerTasks().Any(completed => completed.Id == row.Id)));

    public Task<bool> IsEngineerTaskCompletedAsync(int id, CancellationToken ct) =>
        CompletedEngineerTasks().AnyAsync(row => row.Id == id, ct);

    public async Task<string?> OrdinaryAssignmentBlockAsync(Consultation row, CancellationToken ct)
    {
        if (row.Status is not (ConsultationStatus.NEW or ConsultationStatus.IN_PROGRESS or
                ConsultationStatus.NEEDS_REASSIGNMENT or ConsultationStatus.PENDING_ACCEPTANCE))
            return "Hồ sơ không còn ở bước phân công.";
        if (row.Status == ConsultationStatus.PENDING_ACCEPTANCE)
        {
            var start = await AssignmentStarts(row.Id).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
            if (start == null || clock.GetUtcNow() >= start.CreatedAt + ConsultationAssignmentAttempt.ResponseWindow)
                return "Lượt phân công không còn hiệu lực. Vui lòng tải lại hồ sơ.";
        }
        if (PendingAssignmentRequest(await AssignmentRequestHistory(row.Id, ct)) != null)
            return "Hãy xử lý yêu cầu trả hồ sơ hoặc kết thúc tư vấn trước khi phân công lại.";
        return await OrdinaryReassignmentBlockAsync(row, ct);
    }

    private async Task<bool> TransferForReschedulingAsync(SiteVisitProposal visit, CancellationToken ct)
    {
        if (!SiteVisitLeadTimePolicy.TryCalculateExpectedDepartureAt(visit, out var departure) ||
            departure > clock.GetUtcNow()) return false;
        return await new Mf01ScheduleRepository(db, clock).AffectedAsync("survey", visit.ConsultationId, ct);
    }

    private async Task<string?> OrdinaryReassignmentBlockAsync(Consultation row, CancellationToken ct)
    {
        if (await IsCropReconsultingAsync(row.Id, ct))
        {
            if (row.Status == ConsultationStatus.IN_PROGRESS) return "Kỹ sư đã tiếp nhận yêu cầu tư vấn lại.";
            return await HasUnresolvedSiteVisitPaymentAsync(row.Id, ct)
                ? "Cần đối soát kết quả giao dịch thanh toán trước khi phân công lại." : null;
        }
        if (await TechnicalReportLockedAsync(row.Id, ct) ||
            await db.DeviceProposals.AnyAsync(proposal => proposal.ConsultationId == row.Id && proposal.SourceReportId != null, ct))
            return "Không thể phân công lại khi báo cáo đã gửi hoặc hồ sơ đã chuyển sang thanh toán.";
        var visit = await db.Set<SiteVisitProposal>().Where(p => p.ConsultationId == row.Id)
            .OrderByDescending(p => p.Revision).FirstOrDefaultAsync(ct);
        if (visit?.DepartedAt != null || visit?.WorkStatus is "TRAVELING" or "SURVEYING" or "WAITING_RETURN" or "RETURNING")
            return "Không thể phân công lại khi kỹ sư đang thực hiện chuyến công tác.";
        if (await HasUnresolvedSiteVisitPaymentAsync(row.Id, ct))
            return "Cần đối soát kết quả giao dịch thanh toán trước khi phân công lại.";
        // A proposed replacement does not resolve the affected visit until the new schedule is confirmed.
        var affected = visit is { AffectedAt: not null, ReviewStatus: not "WITHDRAWN" } ? visit : null;
        if (visit is { ScheduledAt: null, AffectedAt: null })
        {
            var previous = await db.Set<SiteVisitProposal>().Where(p => p.ConsultationId == row.Id &&
                    p.Revision < visit.Revision && p.ReviewStatus != "WITHDRAWN" && (p.ScheduledAt != null || p.AffectedAt != null))
                .OrderByDescending(p => p.Revision).FirstOrDefaultAsync(ct);
            if (previous?.AffectedAt != null) affected = previous;
        }
        if (visit is { ScheduledAt: not null, ProposedAt: { } appointment, ReviewStatus: "APPROVED" or "RESCHEDULE_REQUESTED" })
        {
            if ((visit.WorkStartAt ?? appointment) <= clock.GetUtcNow() &&
                (!SiteVisitLeadTimePolicy.TryCalculateExpectedDepartureAt(visit, out _) ||
                 !await new Mf01ScheduleRepository(db, clock)
                     .AffectedAsync("survey", row.Id, ct)))
                return "Không còn đủ thời gian chuẩn bị. Hãy thống nhất lịch mới.";
            var versions = await db.Set<SiteVisitProposal>().Include(p => p.Payment).Include(p => p.PayOsTransactions)
                .Where(p => p.ConsultationId == row.Id).ToListAsync(ct);
            if (!HasConfirmedReceipt(visit, versions, SiteVisitService.ReceiptFor(visit, versions)))
                return "Cần xác minh biên nhận trước khi điều phối.";
        }
        else if (affected != null)
            return "Cần xử lý phiên bản lịch chưa được duyệt hoặc chưa chốt.";
        return null;
    }

    public async Task<IReadOnlyList<ConsultationAssignmentCandidate>> ListAssignmentCandidatesAsync(int id, CancellationToken ct)
    {
        var lead = await db.Consultations.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy yêu cầu tư vấn.");

        var adjustment = await OpenAdjustmentAsync(id, ct);
        if (adjustment != null)
            await EnsureAdjustmentAssignmentAsync(lead, adjustment, RentalAdjustmentStatus.WAITING_ASSIGNMENT, ct);
        else if (await OrdinaryAssignmentBlockAsync(lead, ct) is { } blocked) throw new ConflictException(blocked);
        return await AssignmentCandidates(lead, await AssignmentRequestHistory(id, ct), ct, adjustment: adjustment);
    }

    private IQueryable<User> ActiveEngineers() =>
        db.Users.Where(user => user.IsActive && user.UserRoles.Any(role => role.Role.Name == RoleNames.FarmEngineer));

    private async Task<ConsultationAssignmentCandidate[]> AssignmentCandidates(
        Consultation lead, ConsultationHistory[] returns, CancellationToken ct, int? engineerId = null, RentalAdjustment? adjustment = null)
    {
        var revisiting = adjustment is null && await IsCropReconsultingAsync(lead.Id, ct);
        var returned = PreviouslyReturned(returns);
        var startAction = revisiting ? ConsultationAction.CROP_RECONSULTATION_REQUESTED : ConsultationAction.RENTAL_ADJUSTMENT_REQUESTED;
        var adjustmentStart = adjustment is null && !revisiting ? 0 : await db.Set<ConsultationHistory>()
            .Where(x => x.ConsultationId == lead.Id && x.Action == startAction)
            .MaxAsync(x => (int?)x.Id, ct) ?? 0;
        var originalEngineer = adjustment is null ? await PreferredCropEngineerAsync(lead.Id, ct) : await db.Set<OnlineConsultationReport>()
            .Where(x => x.Id == adjustment.SourceReportId).Select(x => (int?)x.EngineerId).SingleAsync(ct);
        var entries = await db.Set<ConsultationHistory>().AsNoTracking()
            .Where(x => x.ConsultationId == lead.Id &&
                (x.Action == ConsultationAction.ASSIGNMENT_REJECTED || revisiting && x.Action == ConsultationAction.ASSIGNMENT_EXPIRED) &&
                x.UserId != null && x.Id > adjustmentStart)
            .OrderByDescending(x => x.Id).Select(x => new { Id = x.UserId!.Value, x.Notes }).ToArrayAsync(ct);
        var rejected = entries.ToLookup(x => x.Id);
        var adjusting = adjustment != null || revisiting;
        var open = OpenConsultations();
        var users = ActiveEngineers();
        if (engineerId.HasValue) users = users.Where(user => user.Id == engineerId);
        var engineers = await users.Select(user => new { user.Id, user.FullName, OpenCount = open.Count(row => row.EngineerId == user.Id && (!adjusting || row.Id != lead.Id)) })
            .OrderByDescending(user => user.Id == originalEngineer).ThenBy(user => user.OpenCount).ThenBy(user => user.FullName).ThenBy(user => user.Id).ToArrayAsync(ct);

        var visit = adjustment is null && !revisiting
            ? await db.Set<SiteVisitProposal>().AsNoTracking().Where(p => p.ConsultationId == lead.Id)
                .OrderByDescending(p => p.Revision).FirstOrDefaultAsync(ct)
            : null;
        var handoff = visit is not null && await TransferForReschedulingAsync(visit, ct);
        var candidates = new List<ConsultationAssignmentCandidate>();
        foreach (var user in engineers)
        {
            var reasons = new List<string>();
            var rejection = rejected[user.Id].FirstOrDefault();
            if (rejection is not null) reasons.Add("Kỹ sư đã từ chối hồ sơ này.");
            if ((!adjusting || revisiting) && user.Id == lead.EngineerId) reasons.Add("Đang phụ trách hồ sơ");
            if (!adjusting && returned.TryGetValue(user.Id, out var returnReason)) reasons.Add(returnReason);
            var atCapacity = user.OpenCount >= AssignmentCapacity;
            if (atCapacity) reasons.Add("Đã đạt giới hạn công việc");
            if (!handoff && visit is { ScheduledAt: not null, ProposedAt: { } appointment, ReviewStatus: "APPROVED" or "RESCHEDULE_REQUESTED" } &&
                await EngineerCalendarConflictAsync(lead.Id, user.Id, visit.WorkStartAt ?? appointment,
                    visit.ExpectedReturnAt ?? appointment, true, ct) is { } conflict)
                reasons.Add(conflict);
            var availability = rejection is not null ? "REJECTED" : atCapacity ? "AT_CAPACITY" :
                reasons.Count > 0 ? "BLOCKED" : "AVAILABLE";
            candidates.Add(new ConsultationAssignmentCandidate(user.Id, user.FullName, user.OpenCount, AssignmentCapacity,
                reasons.FirstOrDefault(), rejection?.Notes, reasons, availability, user.Id == originalEngineer));
        }
        return candidates.ToArray();
    }

    public async Task RequestReturnAsync(int id, int engineerId, string reason, bool cancelConsultation, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockEngineerAsync(engineerId, ct);
        var row = await LockAsync(id, ct);
        if (row.EngineerId != engineerId) throw AccessDeniedException.OutsideScope();
        if (PendingAssignmentRequest(await AssignmentRequestHistory(id, ct)) != null)
            throw new ConflictException("Hồ sơ đã có yêu cầu trả hoặc kết thúc tư vấn đang chờ duyệt.");
        await EnsureAssignmentRequestAllowedAsync(row, cancelConsultation, ct);

        AddAssignmentEvent(row, engineerId, cancelConsultation ? ConsultationAction.CANCEL_REQUESTED : ConsultationAction.RETURN_REQUESTED, reason, now);
        var action = cancelConsultation ? "kết thúc tư vấn" : "trả hồ sơ";
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, $"Yêu cầu {action}",
            $"Kỹ sư đã yêu cầu {action} cho hồ sơ #{id}. Mở hồ sơ để xem lý do và quyết định.", now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task ReviewReturnAsync(int id, int adminId, ConsultationReturnDecision decision, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var admin = await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {adminId} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (admin is not { IsActive: true } || !await db.UserRoles.AnyAsync(role => role.UserId == adminId && role.Role.Name == RoleNames.FarmAdministrator, ct))
            throw AccessDeniedException.OutsideScope();
        var row = await LockAsync(id, ct);
        var request = PendingAssignmentRequest(await AssignmentRequestHistory(id, ct));
        if (request is null || request.Id != decision.RequestId ||
            row.EngineerId is not int engineerId || request.UserId != engineerId)
            throw new ConflictException("Yêu cầu đã được xử lý hoặc không còn hiệu lực.");

        var cancelConsultation = request.Action == ConsultationAction.CANCEL_REQUESTED;
        if (decision.Approve)
        {
            await EnsureAssignmentRequestAllowedAsync(row, cancelConsultation, ct);
            row.Status = cancelConsultation ? ConsultationStatus.CANCELLED : ConsultationStatus.NEW;
            if (!cancelConsultation) row.EngineerId = null;
            if (cancelConsultation && await db.Set<CropConversion>().SingleOrDefaultAsync(x =>
                x.ConsultationId == id && x.Status == CropConversionStatus.Consulting, ct) is { } conversion)
                conversion.Status = CropConversionStatus.Cancelled;
        }
        var outcome = cancelConsultation
            ? (decision.Approve ? ConsultationAction.CANCEL_APPROVED : ConsultationAction.CANCEL_REJECTED)
            : (decision.Approve ? ConsultationAction.RETURN_APPROVED : ConsultationAction.RETURN_REJECTED);
        AddAssignmentEvent(row, adminId, outcome, null, now);
        var title = (decision.Approve ? "Đã duyệt " : "Đã từ chối ") + (cancelConsultation ? "kết thúc tư vấn" : "trả hồ sơ");
        await WorkflowNotifications.AddForUserAsync(db, engineerId, title,
            $"Quản trị viên đã xử lý yêu cầu của hồ sơ tư vấn #{id}.", now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<string?> AssignmentRequestBlockAsync(Consultation row, bool engineerTaskCompleted, bool cancelConsultation, CancellationToken ct)
    {
        if (row.Status != ConsultationStatus.IN_PROGRESS || engineerTaskCompleted)
            return "Nhiệm vụ tư vấn không còn hiệu lực.";
        var id = row.Id;
        if (await db.Set<OnlineConsultationReport>().AnyAsync(report => report.ConsultationId == id &&
                (report.Status == OnlineReportStatus.Pending || report.Status == OnlineReportStatus.Approved), ct) ||
            await db.DeviceProposals.AnyAsync(p => p.ConsultationId == id &&
                (p.SourceReportId != null || p.DepositConfirmedAt != null ||
                 p.Status == ProposalStatus.DEPOSIT_CONFIRMED || p.Status == ProposalStatus.SUBMITTED ||
                 p.Status == ProposalStatus.WAITING_ADMIN || p.Status == ProposalStatus.RETURNED), ct))
            return "Hồ sơ đã gửi báo cáo chờ duyệt hoặc đã chuyển sang bước tiếp theo.";
        if (await db.Set<SiteVisitProposal>().AnyAsync(p => p.ConsultationId == id && p.DepartedAt != null &&
                p.ReturnedAt == null && p.WorkStatus != "COMPLETED", ct))
            return "Hãy xác nhận đã về công ty trước khi trả hồ sơ hoặc kết thúc tư vấn.";
        if (!cancelConsultation)
            return await OrdinaryReassignmentBlockAsync(row, ct);
        if (await HasUnresolvedSiteVisitPaymentAsync(id, ct))
            return "Cần đối soát giao dịch thanh toán trước khi trả hồ sơ hoặc kết thúc tư vấn.";
        if (await HasPaidSiteVisitAsync(id, ct))
            return "Hồ sơ đã thanh toán phí tư vấn tại vườn.";
        return null;
    }

    private Task<bool> HasPaidSiteVisitAsync(int id, CancellationToken ct) =>
        db.Set<SiteVisitProposal>().AnyAsync(p => p.ConsultationId == id &&
            (p.Payment != null || p.PayOsTransactions.Any(t => t.PaidAt != null || t.Status == "SUCCEEDED")), ct);

    private async Task EnsureAssignmentRequestAllowedAsync(Consultation row, bool cancelConsultation, CancellationToken ct)
    {
        if (await AssignmentRequestBlockAsync(row, await IsEngineerTaskCompletedAsync(row.Id, ct), cancelConsultation, ct) is { } blocked)
            throw new ConflictException(blocked);
    }

    private async Task EnsureNoUnresolvedPayment(int id, CancellationToken ct)
    {
        if (await HasUnresolvedSiteVisitPaymentAsync(id, ct)) throw new ConflictException("Cần đối soát kết quả giao dịch thanh toán trước khi trả hoặc đóng hồ sơ.");
    }

    private Task<bool> HasUnresolvedSiteVisitPaymentAsync(int id, CancellationToken ct) =>
        db.Set<SiteVisitProposal>().Where(p => p.ConsultationId == id).SelectMany(p => p.PayOsTransactions)
            .AnyAsync(t => t.Status == "CREATING" || t.Status == "PENDING" || t.Status == "RECONCILIATION_REQUIRED", ct);

    private Task<ConsultationHistory[]> AssignmentRequestHistory(int id, CancellationToken ct) =>
        db.Set<ConsultationHistory>().AsNoTracking().Where(entry => entry.ConsultationId == id &&
            (entry.Action == ConsultationAction.RETURN_REQUESTED || entry.Action == ConsultationAction.RETURN_APPROVED ||
             entry.Action == ConsultationAction.RETURN_REJECTED || entry.Action == ConsultationAction.CANCEL_REQUESTED ||
             entry.Action == ConsultationAction.CANCEL_APPROVED || entry.Action == ConsultationAction.CANCEL_REJECTED))
            .OrderBy(entry => entry.Id).ToArrayAsync(ct);

    private static ConsultationHistory? PendingAssignmentRequest(ConsultationHistory[] history) =>
        history.LastOrDefault() is { Action: ConsultationAction.RETURN_REQUESTED or ConsultationAction.CANCEL_REQUESTED } request ? request : null;

    private static Dictionary<int, string> PreviouslyReturned(ConsultationHistory[] history)
    {
        var reasons = new Dictionary<int, string>();
        for (var index = 1; index < history.Length; index++)
        {
            if (history[index].Action == ConsultationAction.RETURN_APPROVED &&
                history[index - 1] is { Action: ConsultationAction.RETURN_REQUESTED, UserId: int id, Notes: { } reason })
                reasons[id] = reason;
        }
        return reasons;
    }

    private static void AddAssignmentEvent(Consultation row, int actor, ConsultationAction action, string? reason, DateTimeOffset now)
    {
        row.UpdatedAt = now;
        row.History.Add(new() { UserId = actor, Action = action, Notes = reason, Status = row.Status, CreatedAt = now });
    }
}
