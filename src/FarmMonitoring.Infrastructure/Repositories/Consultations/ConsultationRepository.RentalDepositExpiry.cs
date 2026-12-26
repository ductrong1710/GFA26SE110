using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.BackgroundJobs;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ConsultationRepository
{
    private InterruptedCheckoutScan? depositScan;

    public Task RecoverRentalDepositsAsync(PayOsService checkout, IPayOsClient provider, DateTimeOffset now, CancellationToken ct) =>
        RecoverRentalDepositsAsync(checkout, provider, now, depositScan ??= new(), ct);

    internal async Task RecoverRentalDepositsAsync(PayOsService checkout, IPayOsClient provider, DateTimeOffset now,
        InterruptedCheckoutScan scan, CancellationToken ct)
    {
        var cutoff = now.AddMinutes(-2);
        var missing = await db.DeviceProposals.AsNoTracking()
            .Where(x => x.Status == ProposalStatus.WAITING_DEPOSIT && x.SourceReportId != null
                && x.PlanConfirmedAt <= cutoff && x.PlanConfirmedByUserId != null && x.DepositConfigurationFailedAt == null
                && db.Set<RentalDeposit>().Any(deposit => deposit.Hold.DeviceProposalId == x.Id &&
                    deposit.Hold.Status == RentalStockHoldStatus.Temporary && deposit.CropFlexFeeVnd == 0)
                && !db.Set<PayOsTransaction>().Any(p => p.PaymentType == "RENTAL_DEPOSIT" && p.RentalProposalId == x.Id))
            .OrderBy(x => x.Id).Take(20)
            .Select(x => new { x.Id, x.ConsultationId, Actor = x.PlanConfirmedByUserId!.Value }).ToArrayAsync(ct);
        foreach (var proposal in missing)
            await checkout.RecoverFirstRentalDepositAsync(proposal.ConsultationId, proposal.Id, proposal.Actor, ct);

        if (!provider.IsConfigured) return;
        var interrupted = await scan.NextAsync(db.Set<PayOsTransaction>()
            .Where(x => x.PaymentType == "RENTAL_DEPOSIT"), now, ct);
        foreach (var attempt in interrupted)
        {
            var proof = await PayOsService.TryReadInterruptedCheckoutAsync(provider, attempt.OrderCode, attempt.AmountVnd, ct);
            if (proof is not null) await ApplyReconciliationAsync(attempt.OrderCode, proof, now, ct);
        }
    }

    public async Task ProcessRentalDepositDeadlinesAsync(IPayOsClient client, DateTimeOffset now, CancellationToken ct)
    {
        var unstarted = await db.Set<RentalStockHold>().AsNoTracking()
            .Where(hold => hold.Status == RentalStockHoldStatus.Temporary && hold.ExpiresAt <= now &&
                hold.Proposal != null && hold.Proposal.ApprovedRentalFarmJson != null &&
                hold.Proposal.Status == ProposalStatus.WAITING_DEPOSIT &&
                !db.Set<PayOsTransaction>().Any(order => order.RentalStockHoldId == hold.Id))
            .OrderBy(hold => hold.ExpiresAt).ThenBy(hold => hold.Id)
            .Select(hold => new { hold.Id, hold.Proposal!.ConsultationId }).Take(20).ToArrayAsync(ct);
        foreach (var candidate in unstarted)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await LockAsync(candidate.ConsultationId, ct);
            var hold = await db.Set<RentalStockHold>().Include(x => x.Proposal).SingleAsync(x => x.Id == candidate.Id, ct);
            if (hold.Status != RentalStockHoldStatus.Temporary || hold.ExpiresAt > now ||
                hold.Proposal?.Status != ProposalStatus.WAITING_DEPOSIT ||
                await db.Set<PayOsTransaction>().AnyAsync(order => order.RentalStockHoldId == hold.Id, ct)) continue;
            hold.Status = RentalStockHoldStatus.Released;
            hold.ReleasedAt = now;
            hold.ReleaseReason = "Hết hạn giữ kho, chưa phát hành giao dịch PayOS.";
            hold.Proposal.Status = ProposalStatus.WAITING_CUSTOMER_RESPONSE;
            await NotifyRentalDeadlineAsync(candidate.ConsultationId, "Đặt cọc hết hạn, chờ xử lý", hold.ReleaseReason, now, ct);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        var candidates = await db.Set<PayOsTransaction>().AsNoTracking()
            .Where(row => row.PaymentType == "RENTAL_DEPOSIT" && row.PaymentLinkId != null && row.CheckoutUrl != "" &&
                row.RentalProposal!.Status == ProposalStatus.WAITING_DEPOSIT &&
                !db.Set<PayOsTransaction>().Any(newer => newer.RentalProposalId == row.RentalProposalId && newer.Id > row.Id) &&
                (row.ExpiresAt <= now && (row.Status == "PENDING" || row.Status == "RECONCILIATION_REQUIRED" ||
                    row.Status == "EXPIRED" || row.Status == "FAILED") ||
                 row.Status == "PENDING" && row.RentalReminderAt == null && row.ExpiresAt <= now.AddHours(12)))
            .Select(row => new { row.OrderCode, row.ExpiresAt, row.RentalProposal!.ConsultationId, row.PaymentLinkId, row.AmountVnd })
            .ToArrayAsync(ct);

        foreach (var candidate in candidates)
        {
            if (candidate.ExpiresAt > now)
            {
                await ApplyRentalDeadlineAsync(candidate.ConsultationId, candidate.OrderCode, now, reminder: true, terminal: false, ct);
                continue;
            }

            PayOsProviderStatus? provider = null;
            if (client.IsConfigured)
            {
                try
                {
                    provider = await FarmMonitoring.Application.Features.Consultations.PayOsService.VerifyRentalLinkAsync(
                        client, candidate.OrderCode, candidate.PaymentLinkId, candidate.AmountVnd, cancel: true, ct);
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    provider = null;
                }
            }
            ct.ThrowIfCancellationRequested();
            if (provider?.Status == "Paid")
                await ApplyReconciliationAsync(candidate.OrderCode, provider, now, ct);
            else
            {
                var terminal = provider is { Status: "Expired" or "Cancelled", AmountPaid: 0 } &&
                    Matches(provider, candidate.OrderCode, candidate.PaymentLinkId!, candidate.AmountVnd);
                await ApplyRentalDeadlineAsync(candidate.ConsultationId, candidate.OrderCode, now, reminder: false, terminal, ct);
            }
        }
    }

    private static bool Matches(PayOsProviderStatus provider, long order, string link, long amount) =>
        provider.OrderCode == order && provider.PaymentLinkId == link && provider.AmountVnd == amount;

    private async Task ApplyRentalDeadlineAsync(int consultationId, long order, DateTimeOffset now,
        bool reminder, bool terminal, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var lead = await LockAsync(consultationId, ct);
        if (await HasSupersededPaymentAsync(consultationId, ct)) return;
        var row = await db.Set<PayOsTransaction>().Include(row => row.RentalProposal)
            .SingleAsync(row => row.OrderCode == order, ct);
        await db.Entry(row).ReloadAsync(ct);
        var proposal = row.RentalProposal!;
        await db.Entry(proposal).ReloadAsync(ct);
        var hold = await db.Set<RentalStockHold>().SingleAsync(hold => hold.Id == row.RentalStockHoldId, ct);
        await db.Entry(hold).ReloadAsync(ct);
        if (row.Status == "SUCCEEDED" || proposal.Status != ProposalStatus.WAITING_DEPOSIT ||
            hold.Status != RentalStockHoldStatus.Temporary ||
            await db.Set<PayOsTransaction>().AnyAsync(newer => newer.RentalProposalId == proposal.Id && newer.Id > row.Id, ct))
            return;

        if (reminder)
        {
            if (row.Status != "PENDING" || row.RentalReminderAt != null || row.ExpiresAt <= now || row.ExpiresAt > now.AddHours(12))
                return;
            row.RentalReminderAt = now;
            await NotifyRentalDeadlineAsync(lead.Id, "Nhắc khách hàng thanh toán đặt cọc",
                $"Link thanh toán của khách hàng {lead.CustomerName} (#{lead.Id}) sắp hết hạn. Hệ thống chưa ghi nhận thanh toán thành công. Vui lòng liên hệ khách hàng để nhắc thanh toán và xác nhận nhu cầu tiếp tục thuê thiết bị. Số tiền {row.AmountVnd:N0} VNĐ. Mở /app/payments/rental-deposits/{lead.Id}/{proposal.Id}. Hết hạn lúc {row.ExpiresAt.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm} (giờ Việt Nam).", now, ct);
        }
        else if (row.ExpiresAt <= now)
        {
            var otherUnresolved = await RentalAttempts(proposal.Id).AnyAsync(attempt => attempt.Id != row.Id &&
                (attempt.Status == "SUCCEEDED" || attempt.Status == "RECONCILIATION_REQUIRED"), ct);
            if (terminal && !otherUnresolved && !(row.ProviderCode == "00" && row.Status == "RECONCILIATION_REQUIRED"))
            {
                row.Status = "EXPIRED";
                row.VerifiedAt = now;
                proposal.Status = ProposalStatus.WAITING_CUSTOMER_RESPONSE;
                var releaseFarmHold = proposal.ApprovedRentalFarmJson is not null;
                if (releaseFarmHold)
                {
                    hold.Status = RentalStockHoldStatus.Released;
                    hold.ReleasedAt = now;
                    hold.ReleaseReason = "Hết hạn đặt cọc, PayOS xác nhận chưa thanh toán.";
                }
                await NotifyRentalDeadlineAsync(lead.Id, "Đặt cọc hết hạn, chờ xử lý",
                    $"Link đã hết hiệu lực và chưa thanh toán. {(releaseFarmHold ? "Đã trả thiết bị về tồn khả dụng." : "Thiết bị vẫn được giữ trong kho.")} Mở /app/payments/rental-deposits/{lead.Id}/{proposal.Id}.", now, ct);
            }
            else
            {
                row.Status = "RECONCILIATION_REQUIRED";
                if (row.RentalExpiryNotifiedAt is null)
                {
                    row.RentalExpiryNotifiedAt = now;
                    await NotifyRentalDeadlineAsync(lead.Id, "Cần đối soát đặt cọc hết hạn",
                        $"Giao dịch #{row.OrderCode}, {row.AmountVnd:N0} VNĐ chưa được xác minh. Thiết bị vẫn được giữ trong kho. Mở /app/payments/rental-deposits/{lead.Id}/{proposal.Id}.", now, ct);
                }
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task NotifyRentalDeadlineAsync(int consultationId, string subject, string message, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var admin in await WorkflowNotifications.RecipientsForRoleAsync(db, RoleNames.FarmAdministrator, ct))
            await WorkflowNotifications.AddWebForUserAsync(db, admin, subject, $"Yêu cầu tư vấn #{consultationId}. {message}", now, ct);
    }
}
