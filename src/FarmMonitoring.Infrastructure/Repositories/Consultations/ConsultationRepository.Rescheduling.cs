using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ConsultationRepository
{
    public async Task<Mf01SchedulePlan?> ChangeSurveyTimeAsync(int id, int actor, Mf01ScheduleChange change,
        bool preview, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockEngineerAsync(actor, ct);
        if (!await ActiveEngineers().AnyAsync(u => u.Id == actor, ct)) throw AccessDeniedException.OutsideScope();
        var lead = await LockAsync(id, ct);
        if (lead.EngineerId != actor) throw AccessDeniedException.OutsideScope();
        await LoadProcessingHistoryAsync(lead, ct);
        var revisions = await db.Set<SiteVisitProposal>().Include(p => p.Payment).Include(p => p.PayOsTransactions)
            .Where(p => p.ConsultationId == id).OrderBy(p => p.Revision).ToListAsync(ct);
        var current = revisions.LastOrDefault() ?? throw new ConflictException("Chưa có lịch khảo sát.");
        await Mf01Journal.CheckAsync(db, "survey", id, current.Revision, change, preview, ct);
        if (lead.Status != ConsultationStatus.IN_PROGRESS || lead.ProcessingChannel != "ON_SITE" ||
            current is not { Channel: "ON_SITE", ReviewStatus: "APPROVED" or "RESCHEDULE_REQUESTED",
                ProposedAt: { } old, DepartedAt: null, ArrivedAt: null, SurveyStartedAt: null, SurveyCompletedAt: null,
                WorkStatus: null or "WAITING_DEPARTURE", ReviewedAt: not null, ReviewedBy: not null } ||
            await TechnicalReportLockedAsync(id, ct) || await db.FarmSurveys.AnyAsync(s => s.ConsultationId == id, ct) ||
            PendingAssignmentRequest(await AssignmentRequestHistory(id, ct)) != null)
            throw new ConflictException("Chỉ hẹn lại lịch tại vườn đã duyệt và chưa xuất phát.");
        await EnsureNoUnresolvedPayment(id, ct);
        var receipt = SiteVisitService.ReceiptFor(current, revisions);
        if (!HasConfirmedReceipt(current, revisions, receipt))
            throw new ConflictException("Cần đối soát biên nhận gốc trước khi hẹn lại.");

        await LockEngineerCalendarAsync(actor, ct);
        var now = clock.GetUtcNow();
        Mf01SchedulePlan? plan = null;
        if (change.AppointmentAt is { } appointment)
        {
            if (appointment.UtcTicks / TimeSpan.TicksPerMicrosecond == old.UtcTicks / TimeSpan.TicksPerMicrosecond ||
                appointment.Year >= 9999 || current.PreparationDurationSeconds is not > 0 ||
                current.DrivingDurationSeconds is not > 0 || current.SurveyDurationMinutes is not > 0 ||
                current.ReturnDurationSeconds is not > 0)
                throw new ConflictException("Chọn giờ mới và kiểm tra đủ thời lượng chuẩn bị, khảo sát và tuyến đi về.");
            var next = SiteVisitService.TimeRevision(id, current, actor, appointment, now);
            next.PreparationDurationSeconds = current.PreparationDurationSeconds;
            next.PreparationReason = current.PreparationReason;
            next.LeadTimePolicyVersion = current.LeadTimePolicyVersion;
            next.PaymentDeadlineAt = current.PaymentDeadlineAt;
            next.PaymentDeadlineDate = current.PaymentDeadlineDate;
            next.PaymentScheduleType = current.PaymentScheduleType;
            next.PaymentBufferMinutes = current.PaymentBufferMinutes;
            next.PaymentLinkValidityMinutes = current.PaymentLinkValidityMinutes;
            if (!SiteVisitLeadTimePolicy.TryResolveWorkStartAt(next, out var start) ||
                !SiteVisitLeadTimePolicy.TryCalculateExpectedDepartureAt(next, out var departure))
                throw new ConflictException("Không đủ thời gian chuẩn bị và di chuyển.");
            start = change.WorkStart(old, start, departure, now);
            if (start <= now) throw new ConflictException("Không đủ thời gian chuẩn bị và di chuyển.");
            SiteVisitLeadTimePolicy.ApplyReturnPlan(next, current.SurveyDurationMinutes, current.ReturnDurationSeconds);
            await RequireAvailableEngineerAsync(id, actor, start, next.ExpectedReturnAt!.Value, true, ct, replan: true);
            now = clock.GetUtcNow();
            if (start <= now) throw new ConflictException("Giờ chuẩn bị đã qua.");
            next.WorkStartAt = start;
            next.InheritedPaymentProposalId = receipt?.ProposalId;
            next.ReviewStatus = "APPROVED";
            next.ReviewedBy = current.ReviewedBy;
            next.ReviewedAt = current.ReviewedAt;
            next.ScheduledBy = actor;
            next.ScheduledAt = now;
            next.WorkStatus = "WAITING_DEPARTURE";
            next.ChangeReason = change.Note?.Trim();
            plan = new(next.Revision, start, departure, appointment.ToUniversalTime(),
                appointment.ToUniversalTime().AddMinutes(current.SurveyDurationMinutes.Value), next.ExpectedReturnAt.Value);
            if (preview) return plan;
            db.Add(next);
        }
        await Mf01Journal.ContactAsync(db, "survey", id, plan?.Revision ?? current.Revision, null, actor, old, change, now, ct);
        lead.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return plan;
    }

    private static bool HasConfirmedReceipt(SiteVisitProposal current, List<SiteVisitProposal> revisions, SiteVisitPayment? receipt) =>
        current.AmountVnd == 0 || !(receipt is null || receipt.PaidAmountVnd != current.AmountVnd ||
            receipt.VerifiedAt == default || receipt.Source is not ("PAYOS" or "MANUAL") ||
            receipt.Source == "MANUAL" && receipt.VerifiedBy == null || receipt.Source == "PAYOS" &&
            !revisions.SelectMany(p => p.PayOsTransactions).Any(t => t.Id == receipt.PayOsTransactionId &&
                t.ProposalId == receipt.ProposalId && t.PaymentType == "SITE_VISIT" && t.Status == "SUCCEEDED" &&
                t.VerifiedAt != null && t.AmountVnd == receipt.PaidAmountVnd && t.PaidAt == receipt.PaidAt));
}
