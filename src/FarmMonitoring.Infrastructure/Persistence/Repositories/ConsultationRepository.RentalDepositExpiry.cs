using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ConsultationRepository
{
    public async Task ProcessRentalDepositDeadlinesAsync(IPayOsClient client, DateTimeOffset now, CancellationToken ct)
    {

        var overdueApprovals = await db.Set<RentalStockHold>().AsNoTracking()
            .Where(hold => hold.DeviceProposalId != null && hold.Status == RentalStockHoldStatus.Temporary &&
                hold.CreatedAt <= now.AddHours(-12) && hold.Proposal.SourceReportId != null &&
                hold.Proposal.Status == ProposalStatus.WAITING_DEPOSIT &&
                !db.Set<PayOsTransaction>().Any(row => row.RentalStockHoldId == hold.Id &&
                    row.PaymentLinkId != null && row.CheckoutUrl != ""))
            .Select(hold => new { hold.Id, hold.Proposal.ConsultationId })
            .ToArrayAsync(ct);
        foreach (var approval in overdueApprovals)
            await NotifyMissingRentalLinkAsync(approval.ConsultationId, approval.Id, now, ct);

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

    private async Task NotifyMissingRentalLinkAsync(int consultationId, int holdId, DateTimeOffset now, CancellationToken ct)
    {
        const string subject = "Yêu cầu tạo link thanh toán";
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var lead = await LockAsync(consultationId, ct);
        var hold = await db.Set<RentalStockHold>().AsNoTracking().Include(x => x.Proposal)
            .SingleAsync(x => x.Id == holdId, ct);
        if (hold.Status != RentalStockHoldStatus.Temporary || hold.Proposal.Status != ProposalStatus.WAITING_DEPOSIT ||
            await db.Set<PayOsTransaction>().AnyAsync(row => row.RentalStockHoldId == holdId &&
                row.PaymentLinkId != null && row.CheckoutUrl != "", ct))
            return;

        var prefix = $"Yêu cầu tư vấn #{consultationId}.";
        if (await db.Notifications.AnyAsync(x => x.Subject == subject && x.CreatedAt >= hold.CreatedAt &&
            x.Message.StartsWith(prefix), ct))
            return;

        await NotifyRentalDeadlineAsync(consultationId, subject,
            $"Phương án thuê của khách hàng {lead.CustomerName} (#{lead.Id}) đã được duyệt hơn 12 giờ nhưng chưa có link thanh toán. Thiết bị vẫn đang được giữ trong kho. Vui lòng liên hệ khách hàng và tạo link thanh toán đặt cọc.", now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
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
                $"Link thanh toán của khách hàng {lead.CustomerName} (#{lead.Id}) sắp hết hạn. Hệ thống chưa ghi nhận thanh toán thành công. Vui lòng liên hệ khách hàng để nhắc thanh toán và xác nhận nhu cầu tiếp tục thuê thiết bị. Hết hạn lúc {row.ExpiresAt.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm} (giờ Việt Nam).", now, ct);
        }
        else if (row.ExpiresAt <= now)
        {
            var otherUnresolved = await RentalAttempts(proposal.Id).AnyAsync(attempt => attempt.Id != row.Id &&
                (attempt.Status == "SUCCEEDED" || attempt.Status == "RECONCILIATION_REQUIRED"), ct);
            if (terminal && !otherUnresolved && !(row.ProviderCode == "00" && row.Status == "RECONCILIATION_REQUIRED"))
            {
                row.Status = "EXPIRED";
                row.VerifiedAt = now;
                hold.Status = RentalStockHoldStatus.Released;
                hold.ReleasedAt = now;
                hold.ReleaseReason = "PayOS confirmed an inactive unpaid link.";
                proposal.Status = ProposalStatus.WAITING_CUSTOMER_RESPONSE;
                await NotifyRentalDeadlineAsync(lead.Id, "Đặt cọc hết hạn, đã giải phóng kho",
                    "Link đã hết hiệu lực và chưa thanh toán. Kho đã được giải phóng, hồ sơ chờ phản hồi khách hàng.", now, ct);
            }
            else row.Status = "RECONCILIATION_REQUIRED";
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task NotifyRentalDeadlineAsync(int consultationId, string subject, string message, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var admin in await WorkflowNotifications.RecipientsForRoleAsync(db, RoleNames.FarmAdministrator, ct))
            db.Notifications.Add(new() { UserId = admin, Channel = NotificationChannel.WEB, Status = NotificationStatus.UNREAD,
                Subject = subject, Message = $"Yêu cầu tư vấn #{consultationId}. {message}", CreatedAt = now });
    }
}
