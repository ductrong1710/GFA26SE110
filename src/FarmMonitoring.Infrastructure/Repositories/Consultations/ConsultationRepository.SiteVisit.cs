using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ConsultationRepository : ISiteVisitRepository
{
    public async Task<T> WithVisitAsync<T>(int id, int actor, VisitAccess access, bool write,
        Func<Consultation, List<SiteVisitProposal>, bool, T> action, CancellationToken ct, Func<Task>? beforeMutation = null,
        Func<Consultation, List<SiteVisitProposal>, Task>? beforeChannelChange = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var user = await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actor} FOR SHARE").SingleOrDefaultAsync(ct);
        var roles = await db.UserRoles.Where(x => x.UserId == actor).Select(x => x.Role.Name).ToListAsync(ct);
        var admin = roles.Contains(RoleNames.FarmAdministrator);
        var engineer = roles.Contains(RoleNames.FarmEngineer);
        if (user is not { IsActive: true } || (!admin && !engineer) || (access == VisitAccess.Administrator && !admin)
            || (access == VisitAccess.Engineer && !engineer)) throw AccessDeniedException.OutsideScope();
        var lead = await LockAsync(id, ct);
        if ((access == VisitAccess.Engineer || !admin) && lead.EngineerId != actor) throw AccessDeniedException.OutsideScope();
        if (write && lead.Status != ConsultationStatus.IN_PROGRESS) throw new ConflictException("Yêu cầu tư vấn không ở trạng thái đang xử lý.");

        var revisions = await db.Set<SiteVisitProposal>().Include(x => x.Payment).Include(x => x.PayOsTransactions).Where(x => x.ConsultationId == id)
            .OrderBy(x => x.Revision).ToListAsync(ct);
        if (admin && revisions.LastOrDefault()?.Payment is { } payment)
            await db.Entry(payment).Reference(x => x.Bill).LoadAsync(ct);
        await LoadProcessingHistoryAsync(lead, ct);
        var processingVersion = lead.ProcessingVersion;
            var historyCount = lead.History.Count;
        var previousChannel = lead.Channel;
        var count = revisions.Count;
        var previousReview = revisions.LastOrDefault()?.ReviewStatus;
        var previousSchedule = revisions.LastOrDefault()?.ScheduledAt;
        var previousDeparture = revisions.LastOrDefault()?.DepartedAt;
        var previousReturn = revisions.LastOrDefault()?.ReturnedAt;
        var previousIssue = revisions.LastOrDefault()?.WorkIssue;
        if (beforeMutation is not null) await beforeMutation();
        if (beforeChannelChange is not null)
        {
            if (await TechnicalReportLockedAsync(id, ct) || await db.FarmSurveys.AnyAsync(s => s.ConsultationId == id, ct))
                throw new ConflictException("Không thể đổi hình thức sau khi đã ghi nhận hoặc gửi báo cáo khảo sát.");
            await beforeChannelChange(lead, revisions);
        }
        var result = action(lead, revisions, admin);
            if (lead.History.Skip(historyCount).Any(x => x.Action == ConsultationAction.SITE_VISIT_ARRIVED))
                await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Kỹ sư đã đến trang trại",
                    $"Yêu cầu tư vấn #{id}: kỹ sư đã xác nhận đến trang trại; đang chờ bắt đầu khảo sát.",
                    lead.History.Last(x => x.Action == ConsultationAction.SITE_VISIT_ARRIVED).CreatedAt, ct);
        if (write)
        {
            var current = revisions.LastOrDefault();
            if (lead.EngineerId is int engineerIdForSchedule && current is { ProposedAt: { } appointment })
            {
                var departing = previousDeparture == null && current.DepartedAt != null;
                var returning = previousReturn == null && current.ReturnedAt != null;
                var reserving = revisions.Count > count || previousReview != "APPROVED" && current.ReviewStatus == "APPROVED" ||
                    previousSchedule == null && current.ScheduledAt != null;
                if (departing || returning || reserving)
                    await LockEngineerCalendarAsync(engineerIdForSchedule, ct);
                if (departing && await db.Set<SiteVisitProposal>().AnyAsync(p => p.Id == current.Id && p.AffectedAt != null, ct))
                    throw new ConflictException("Lịch công tác bị ảnh hưởng. Hãy chờ Admin xử lý lịch.");
                if (departing || reserving)
                    await RequireAvailableEngineerAsync(id, engineerIdForSchedule, current.WorkStartAt ?? appointment,
                        current.ExpectedReturnAt ?? appointment, departing, ct);
                if (departing && current.DepartedAt is { } actual &&
                    VietnamDayStart(actual) != VietnamDayStart(current.WorkStartAt ?? appointment))
                    await RequireAvailableEngineerAsync(id, engineerIdForSchedule, actual, actual, true, ct);
                if (departing) Mf01Departure.RequireValid(clock.GetUtcNow(), appointment);
                if (returning)
                    await MarkAffectedVisitsAsync(id, engineerIdForSchedule, current.ReturnedAt!.Value, ct);
            }
            if (current?.WorkIssue is { } issue && issue != previousIssue)
                await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Công tác tại vườn bị gián đoạn",
                    $"Yêu cầu #{id}: {issue}", lead.UpdatedAt!.Value, ct);

            if ((processingVersion != lead.ProcessingVersion || previousChannel != lead.Channel && revisions.Count == 0 || revisions.Count > count) && await TechnicalReportLockedAsync(id, ct))
                throw new ConflictException("Không thể thay đổi hình thức vì báo cáo khảo sát đã được gửi Admin.");
            if (revisions.Count > count)
            {
                db.Add(revisions[^1]);
                if (current is { Channel: "ON_SITE", ProposedAt: { } appointmentAt })
                {
                    var ae = await db.Users.Where(x => x.Id == lead.EngineerId).Select(x => x.FullName).SingleOrDefaultAsync(ct);
                    var message = $"Mã yêu cầu: #{id}\nNhân viên tư vấn: {ae ?? user.FullName}\nKhách hàng: {lead.CustomerName}\nĐịa điểm khảo sát: {current.GardenAddress ?? lead.FarmLocation}\nThời gian hẹn: {appointmentAt.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm} (giờ Việt Nam)\nPhí khảo sát: {current.AmountVnd.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"))} VNĐ\n\nVui lòng xem xét và phê duyệt sớm để đảm bảo tiến độ công tác.";
                    await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Báo cáo khảo sát chờ phê duyệt",
                        message, lead.UpdatedAt!.Value, ct, $"/app/consultations/{id}?section=visit&openReport=1");
                }
                else
                    await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Báo cáo tư vấn chờ duyệt",
                        $"Yêu cầu tư vấn #{id} có báo cáo mới cần xem xét.", lead.UpdatedAt!.Value, ct);
            }
            else if (lead.EngineerId is int assigned && previousSchedule == null && revisions.LastOrDefault()?.ScheduledAt != null)
            {
                await NotifyScheduledAsync(id, assigned, revisions[^1].ProposedAt!.Value, lead.UpdatedAt!.Value, ct);
            }
            else if (lead.EngineerId is int engineerId && previousReview != "RESCHEDULE_REQUESTED" && current?.ReviewStatus == "RESCHEDULE_REQUESTED")
            {
                await WorkflowNotifications.AddForUserAsync(db, engineerId, "Yêu cầu hẹn lại lịch tư vấn tại vườn",
                    $"Yêu cầu #{id}: hãy liên hệ khách hàng để thống nhất giờ hẹn mới và báo lại kết quả.", lead.UpdatedAt!.Value, ct);
            }
            else if (lead.EngineerId is int assignedForReview && previousReview == "PENDING" && revisions[^1].ReviewStatus != previousReview)
            {
                var approved = revisions[^1].ReviewStatus == "APPROVED";
                await WorkflowNotifications.AddForUserAsync(db, assignedForReview, approved ? "Báo cáo tư vấn đã được duyệt" : "Báo cáo tư vấn cần chỉnh sửa",
                    $"Mở yêu cầu tư vấn #{id} để xem kết quả duyệt và link thanh toán nếu có.", lead.UpdatedAt!.Value, ct);
            }
            if (previousReturn is null && current?.ReturnedAt is { } returnedAt)
                await db.Set<RentalAdjustment>().Where(x => x.ConsultationId == id && x.Status == RentalAdjustmentStatus.WAITING_RETURN)
                    .ExecuteUpdateAsync(update => update.SetProperty(x => x.Status, RentalAdjustmentStatus.WAITING_ASSIGNMENT)
                        .SetProperty(x => x.UpdatedAt, returnedAt), ct);
            await db.SaveChangesAsync(ct);
        }
        if (result is SiteVisitState { CanChangeProcessingChannel: true } state &&
            (await TechnicalReportLockedAsync(id, ct) || await db.FarmSurveys.AnyAsync(s => s.ConsultationId == id, ct)))
            result = (T)(object)(state with { CanChangeProcessingChannel = false });
        await transaction.CommitAsync(ct);
        return result;
    }
    private async Task ScheduleVerifiedVisitAsync(int id, long paymentId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var lead = await LockAsync(id, ct);
        if (lead.EngineerId is not int engineer) return;
        await LoadProcessingHistoryAsync(lead, ct);
        var revisions = await db.Set<SiteVisitProposal>().Include(x => x.Payment).Include(x => x.PayOsTransactions)
            .Where(x => x.ConsultationId == id).OrderBy(x => x.Revision).ToListAsync(ct);
        if (revisions.LastOrDefault() is not { ProposedAt: { } appointment } visit ||
            SiteVisitService.ReceiptFor(visit, revisions)?.PayOsTransactionId != paymentId) return;
        await LockEngineerCalendarAsync(engineer, ct);
        var now = clock.GetUtcNow();
        if (!SiteVisitService.TrySchedulePaid(lead, revisions, now)) return;
        await RequireAvailableEngineerAsync(id, engineer, visit.WorkStartAt ?? appointment,
            visit.ExpectedReturnAt ?? appointment, false, ct);
        lead.UpdatedAt = now;
        await NotifyScheduledAsync(id, engineer, appointment, now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private Task NotifyScheduledAsync(int id, int engineer, DateTimeOffset appointment, DateTimeOffset now, CancellationToken ct) =>
        WorkflowNotifications.AddForUserAsync(db, engineer, "Đã chốt lịch tư vấn tại vườn",
            $"Yêu cầu #{id}: {appointment.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm} (giờ Việt Nam). Mở yêu cầu để xem địa chỉ và lộ trình.", now, ct);

    private Task LockEngineerCalendarAsync(int engineerId, CancellationToken ct) =>
        TechnicianCalendar.LockEmployeeAsync(db, engineerId, ct);

    private static DateTimeOffset VietnamDayStart(DateTimeOffset time) =>
        TechnicianCalendar.FieldDayStart(time);

    internal static IQueryable<SiteVisitProposal> EngineerVisits(AppDbContext store, int engineerId) =>
        store.Set<SiteVisitProposal>().Where(p => p.Channel == "ON_SITE" &&
            (p.WorkEngineerId ?? p.Consultation.EngineerId) == engineerId);

    private IQueryable<SiteVisitProposal> EngineerVisits(int engineerId) => EngineerVisits(db, engineerId);

    private IQueryable<SiteVisitProposal> ReservedVisits(int engineerId) => ReservedVisits(db, engineerId, clock.GetUtcNow());

    internal static IQueryable<SiteVisitProposal> ReservedVisits(AppDbContext store, int engineerId, DateTimeOffset now)
    {
        var proposals = store.Set<SiteVisitProposal>();
        return EngineerVisits(store, engineerId).Where(p => (p.Consultation.Status == ConsultationStatus.IN_PROGRESS ||
            p.Consultation.Status == ConsultationStatus.PENDING_ACCEPTANCE) &&
            (p.ReviewStatus == "PENDING" || p.ReviewStatus == "APPROVED" ||
             p.ReviewStatus == "RESCHEDULE_REQUESTED" && p.Consultation.Status == ConsultationStatus.PENDING_ACCEPTANCE) &&
            (p.ScheduledAt != null || p.AmountVnd == 0 || p.PaymentDeadlineAt == null || p.PaymentDeadlineAt > now ||
             p.Payment != null || p.InheritedPaymentProposalId != null || p.PayOsTransactions.Any(t =>
                t.Status == "CREATING" || t.Status == "PENDING" || t.Status == "RECONCILIATION_REQUIRED")) &&
            !proposals.Any(later => later.ConsultationId == p.ConsultationId && later.Revision > p.Revision));
    }

    private async Task RequireAvailableEngineerAsync(int consultationId, int engineerId,
        DateTimeOffset start, DateTimeOffset end, bool departing, CancellationToken ct, bool replan = false)
    {
        if (await EngineerCalendarConflictAsync(consultationId, engineerId, start, end, departing, ct, replan) is { } reason)
            throw new ConflictException(reason);
    }

    private async Task<string?> EngineerCalendarConflictAsync(int consultationId, int engineerId,
        DateTimeOffset start, DateTimeOffset end, bool departing, CancellationToken ct, bool replan = false)
    {
        var firstDay = VietnamDayStart(start);
        var afterLastDay = VietnamDayStart(end).AddDays(1);
        var overlaps = await ReservedVisits(engineerId).AnyAsync(p => p.ConsultationId != consultationId &&
            p.ReturnedAt == null && p.WorkStatus != "COMPLETED" &&
            (p.ExpectedReturnAt ?? p.ProposedAt) >= firstDay && (p.WorkStartAt ?? p.ProposedAt) < afterLastDay, ct);
        var actualConflict = await EngineerVisits(engineerId).AnyAsync(p =>
            p.DepartedAt != null && (p.ReturnedAt != null || p.WorkStatus == "COMPLETED"
                ? p.DepartedAt < afterLastDay && (p.ReturnedAt ?? p.SurveyCompletedAt ?? p.DepartedAt) >= firstDay
                : p.ConsultationId != consultationId && departing && !(replan && firstDay > clock.GetUtcNow())), ct);
        if (overlaps || actualConflict)
            return "Bạn đã có lịch công tác tại vườn trong khoảng thời gian này. Vui lòng lựa chọn ngày khảo sát khác.";
        return await Mf01Calendar.ConflictAsync(db, engineerId, start, end, null, null, ct, clock.GetUtcNow(),
            installationTrip: true, includeConsultations: false, replan: replan);
    }

    public async Task<IReadOnlyList<SiteVisitCalendarItem>> CalendarAsync(int engineerId, DateTimeOffset from, DateTimeOffset to,
        CancellationToken ct)
    {
        if (!await ActiveEngineers().AnyAsync(x => x.Id == engineerId, ct))
            throw AccessDeniedException.OutsideScope();
        var now = clock.GetUtcNow();
        var reserved = ReservedVisits(engineerId).Select(p => p.Id);
        var proposals = db.Set<SiteVisitProposal>();
        var visits = await EngineerVisits(engineerId).AsNoTracking()
            .Where(p => p.ProposedAt.HasValue && (p.DepartedAt.HasValue || reserved.Contains(p.Id) ||
                p.AffectedAt.HasValue && p.ReviewStatus == "RESCHEDULE_REQUESTED" &&
                !proposals.Any(later => later.ConsultationId == p.ConsultationId && later.Revision > p.Revision)) &&
                (p.DepartedAt ?? p.WorkStartAt ?? p.ProposedAt) < to &&
                (p.ReturnedAt ?? (p.DepartedAt != null && p.WorkStatus != "COMPLETED" &&
                    (p.ExpectedReturnAt ?? p.ProposedAt) < now ? now : p.ExpectedReturnAt ?? p.ProposedAt)) >= from)
            .OrderBy(p => p.ProposedAt)
            .Select(p => new { Visit = p, p.Consultation.CustomerName, p.Consultation.FarmLocation,
                Paid = p.Payment != null || p.InheritedPaymentProposalId != null }).ToListAsync(ct);
        return visits.Select(row =>
        {
            var p = row.Visit;
            var appointment = p.ProposedAt!.Value;
            var start = p.DepartedAt ?? p.WorkStartAt ?? appointment;
            var end = p.ReturnedAt ?? p.ExpectedReturnAt ?? p.SurveyCompletedAt ?? appointment;
            if (p.DepartedAt.HasValue && p.ReturnedAt is null && p.WorkStatus != "COMPLETED" && end < now)
                end = now;
            var status = p.ReturnedAt.HasValue || p.WorkStatus == "COMPLETED" ? "COMPLETED"
                : p.DepartedAt.HasValue ? "IN_PROGRESS"
                : p.AffectedAt.HasValue ? "AFFECTED"
                : p.ScheduledAt.HasValue ? "SCHEDULED"
                : p.ReviewStatus == "PENDING" ? "PENDING_REVIEW"
                : p.AmountVnd > 0 && !row.Paid ? "PENDING_PAYMENT" : "PENDING_SCHEDULE";
            return new SiteVisitCalendarItem(p.ConsultationId, p.Revision, row.CustomerName, p.GardenAddress ?? row.FarmLocation,
                p.OfficeLabel, appointment, start, end < start ? start : end, p.WorkStartAt, p.ExpectedReturnAt, p.ReturnedAt, status);
        }).ToArray();
    }

    public async Task MarkOverdueVisitsAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var day = VietnamDayStart(now);
        var active = await db.Set<SiteVisitProposal>().AsNoTracking()
            .Where(p => p.Channel == "ON_SITE" && p.DepartedAt < day && p.ReturnedAt == null &&
                p.WorkStatus != "COMPLETED" && (p.WorkEngineerId ?? p.Consultation.EngineerId) != null)
            .Select(p => new { p.ConsultationId, EngineerId = (p.WorkEngineerId ?? p.Consultation.EngineerId)!.Value })
            .Distinct().ToArrayAsync(ct);
        foreach (var trip in active)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await LockEngineerCalendarAsync(trip.EngineerId, ct);
            if (!await EngineerVisits(trip.EngineerId).AnyAsync(p => p.ConsultationId == trip.ConsultationId &&
                p.DepartedAt < day && p.ReturnedAt == null && p.WorkStatus != "COMPLETED", ct))
                continue;
            await MarkAffectedVisitsAsync(trip.ConsultationId, trip.EngineerId, now, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
    }

    private async Task MarkAffectedVisitsAsync(int sourceId, int engineerId, DateTimeOffset now, CancellationToken ct)
    {
        var day = VietnamDayStart(now);
        var tomorrow = day.AddDays(1);
        var affected = await ReservedVisits(engineerId).Where(p => p.ConsultationId != sourceId &&
            p.DepartedAt == null && p.AffectedAt == null &&
            (p.WorkStartAt ?? p.ProposedAt) < tomorrow && (p.ExpectedReturnAt ?? p.ProposedAt) >= day).ToListAsync(ct);
        if (affected.Count == 0) return;
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtext('mf01-schedule-notify'))", ct);
        foreach (var visit in affected)
        {
            visit.AffectedAt = now;
            if (await db.Set<Mf01ScheduleEvent>().AnyAsync(e => e.Kind == "survey" &&
                e.ResourceId == visit.ConsultationId && e.EmployeeId == engineerId && e.Action == "AFFECTED" &&
                e.AppointmentAt == visit.ProposedAt && e.Revision == visit.Revision, ct)) continue;
            if (visit.ProposedAt is { } scheduled)
                db.Add(new Mf01ScheduleEvent { Kind = "survey", ResourceId = visit.ConsultationId,
                    EmployeeId = engineerId, Revision = visit.Revision, PreviousAt = scheduled, AppointmentAt = scheduled,
                    At = now, Action = "AFFECTED", Source = $"consultation:{sourceId}" });
            var message = $"Yêu cầu #{visit.ConsultationId}: lịch khảo sát bị ảnh hưởng bởi chuyến công tác trước.";
            await WorkflowNotifications.AddForUserAsync(db, engineerId, "Lịch công tác bị ảnh hưởng", message, now, ct);
            await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Lịch công tác bị ảnh hưởng", message, now, ct);
        }
    }

    private async Task LoadProcessingHistoryAsync(Consultation lead, CancellationToken ct)
    {
        await db.Entry(lead).Collection(x => x.History).Query()
            .Where(x => x.Action == ConsultationAction.PROCESSING_CHANNEL_SELECTED || x.Action == ConsultationAction.SITE_VISIT_COMPLETED ||
                x.Action == ConsultationAction.SURVEY_RECORDED ||
                x.Action == ConsultationAction.SITE_VISIT_DEPARTED || x.Action == ConsultationAction.SITE_VISIT_ARRIVED ||
                x.Action == ConsultationAction.SURVEY_REPORT_SUBMITTED || x.Action == ConsultationAction.SURVEY_REPORT_APPROVED || x.Action == ConsultationAction.SURVEY_REPORT_RETURNED ||
                x.Action == ConsultationAction.SITE_VISIT_SURVEY_STARTED ||
                x.Action == ConsultationAction.INSTALLATION_SUBMITTED || x.Action == ConsultationAction.INSTALLATION_APPROVED ||
                x.Action == ConsultationAction.INSTALLATION_RETURNED)
            .OrderBy(x => x.Id).LoadAsync(ct);
    }

    private Task<bool> TechnicalReportLockedAsync(int id, CancellationToken ct) =>
        db.Set<OnlineConsultationReport>().AnyAsync(x => x.ConsultationId == id && x.Status != OnlineReportStatus.Draft, ct);
}
