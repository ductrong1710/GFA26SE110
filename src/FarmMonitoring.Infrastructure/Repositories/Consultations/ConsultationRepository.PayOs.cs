using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Security.Cryptography;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ConsultationRepository : IPayOsRepository
{
    public Task<int?> FindApprovedRentalProposalIdAsync(int consultationId, CancellationToken ct) =>
        db.DeviceProposals.AsNoTracking().Where(x => x.ConsultationId == consultationId && x.SourceReportId != null &&
                x.Status == ProposalStatus.WAITING_DEPOSIT)
            .OrderByDescending(x => x.Revision).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct);

    public Task<PayOsTransaction?> LatestRentalAttemptAsync(int proposalId, CancellationToken ct) =>
        db.Set<PayOsTransaction>().AsNoTracking().Where(x => x.PaymentType == "RENTAL_DEPOSIT" && x.RentalProposalId == proposalId)
            .Include(x => x.RentalProposal).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);

    public async Task<(PayOsTransaction Transaction, bool Created)> ReserveRentalDepositAsync(int consultationId, int proposalId,
        int actor, DateTimeOffset now, CancellationToken ct, bool firstOnly = false)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var lead = await LockAsync(consultationId, ct);
        var proposal = await db.DeviceProposals.SingleOrDefaultAsync(x => x.Id == proposalId && x.ConsultationId == consultationId, ct)
            ?? throw new NotFoundException("Không tìm thấy phương án thuê.");
        if (await IsZoneExpansionAsync(consultationId, ct) || proposal.Status != ProposalStatus.WAITING_DEPOSIT || proposal.ApprovedRentalZonesJson is null)
            throw new ConflictException("Phương án không còn chờ đặt cọc.");
        if (await HasSupersededPaymentAsync(consultationId, ct))
            throw new ConflictException("Cần đối soát khoản thanh toán đến muộn của phương án đã thay thế.");
        var hold = await db.Set<RentalStockHold>().SingleOrDefaultAsync(x => x.DeviceProposalId == proposalId &&
            x.Status != RentalStockHoldStatus.Released, ct)
            ?? throw new ConflictException("Phương án chưa được giữ kho.");
        if (hold.Status != RentalStockHoldStatus.Temporary)
            throw new ConflictException("Lượt giữ kho không còn hợp lệ để thanh toán.");
        if (await db.Set<PayOsTransaction>().AnyAsync(x => x.RentalProposalId == proposalId && x.RentalStockHoldId != hold.Id &&
                (x.Status == "SUCCEEDED" || x.Status == "RECONCILIATION_REQUIRED" || x.Status == "CREATING" || x.Status == "PENDING"), ct))
            throw new ConflictException("Một lượt đặt cọc trước đó cần được đối soát.");
        var deposit = await db.Set<RentalDeposit>().SingleAsync(x => x.HoldId == hold.Id, ct);
        var existing = await db.Set<PayOsTransaction>().Where(x => x.PaymentType == "RENTAL_DEPOSIT" &&
                x.RentalProposalId == proposalId && x.RentalStockHoldId == hold.Id)
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        if (firstOnly && proposal.DepositConfigurationFailedAt != null)
            throw new ConflictException("Chỉ Admin có thể tạo lại link sau khi lần tạo đầu tiên thất bại.");
        if (firstOnly && existing is not null) return (existing, false);
        if (existing is { Status: "PENDING" } && existing.ExpiresAt > now && !string.IsNullOrWhiteSpace(existing.CheckoutUrl))
        {
            await tx.CommitAsync(ct);
            return (existing, false);
        }
        if (existing is { PaymentLinkId: not null } && existing.ExpiresAt <= now &&
            existing.Status is not ("EXPIRED" or "FAILED" or "CANCELLED"))
            throw new ConflictException("Link đặt cọc đã đến hạn. Phương án cần được đối soát.");
        if (existing is { Status: "CREATING" or "RECONCILIATION_REQUIRED" })
            throw new ConflictException("Giao dịch đặt cọc trước đó cần đối soát trước khi tạo link khác.");
        if (deposit.CropFlexFeeVnd > 0)
            throw new ConflictException("CropFlex đã ngừng bán. Cần điều chỉnh phương án thuê trước khi tạo link đặt cọc mới.");
        var expiresAt = proposal.ApprovedRentalFarmJson is not null
            ? hold.ExpiresAt ?? hold.CreatedAt.Add(PayOsService.RentalLinkLifetime)
            : now.Add(PayOsService.RentalLinkLifetime);
        if (expiresAt <= now) throw new ConflictException("Lượt giữ kho đã hết hạn thanh toán.");
        var orderCode = checked(now.ToUnixTimeMilliseconds() * 1_000 + RandomNumberGenerator.GetInt32(0, 1_000));
        var row = new PayOsTransaction { OrderCode = orderCode, PaymentType = "RENTAL_DEPOSIT", RentalProposalId = proposalId,
            RentalStockHoldId = hold.Id, AmountVnd = deposit.InitialPaymentVnd,
            PublicStatusToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(),
            CreatedAt = now, ExpiresAt = expiresAt, CreatedBy = actor, Status = "CREATING" };
        proposal.DepositConfigurationFailedAt = null;
        db.Add(row);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (row, true);
    }

    public async Task RecordDepositConfigurationFailureAsync(int consultationId, int proposalId, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(consultationId, ct);
        var updated = await db.DeviceProposals.Where(x => x.Id == proposalId && x.ConsultationId == consultationId &&
            x.Status == ProposalStatus.WAITING_DEPOSIT && x.DepositConfigurationFailedAt == null &&
            !db.Set<PayOsTransaction>().Any(p => p.RentalProposalId == x.Id &&
                (p.Status == "CREATING" || p.Status == "PENDING" || p.Status == "RECONCILIATION_REQUIRED" || p.Status == "SUCCEEDED")))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.DepositConfigurationFailedAt, now), ct);
        if (updated == 1) await NotifyRentalLinkFailureAsync(consultationId, ct, proposalId);
        await transaction.CommitAsync(ct);
    }

    public Task NotifyRentalLinkFailureAsync(int consultationId, CancellationToken ct) =>
        NotifyRentalLinkFailureAsync(consultationId, ct, null);

    private async Task NotifyRentalLinkFailureAsync(int consultationId, CancellationToken ct, int? proposalId)
    {
        proposalId ??= await FindApprovedRentalProposalIdAsync(consultationId, ct);
        var path = proposalId is int id ? $" Mở /app/payments/rental-deposits/{consultationId}/{id}." : "";
        foreach (var admin in await WorkflowNotifications.RecipientsForRoleAsync(db, RoleNames.FarmAdministrator, ct))
            await WorkflowNotifications.AddWebForUserAsync(db, admin, "Chưa tạo được link đặt cọc thuê thiết bị",
                $"Yêu cầu tư vấn #{consultationId}. Giao dịch PayOS cần được đối soát trước khi thử lại.{path}", DateTimeOffset.UtcNow, ct);
        await db.SaveChangesAsync(ct);
    }

    public Task<(PayOsTransaction Transaction, bool Created)> ReserveAsync(int consultationId, int revision, int actor, DateTimeOffset now, CancellationToken ct) =>
        WithVisitAsync(consultationId, actor, VisitAccess.Administrator, true, (lead, revisions, _) =>
        {
            var proposal = revisions.LastOrDefault();
            if (proposal is null)
                throw new ConflictException("Hồ sơ chưa có báo giá tư vấn. Không thể tạo link thanh toán PayOS.");
            if (proposal.Revision != revision)
                throw new ConflictException("Báo giá đã thay đổi. Hãy tải lại hồ sơ trước khi tạo link thanh toán PayOS.");
            if (lead.Channel != "ON_SITE" || proposal.Channel != "ON_SITE")
                throw new ConflictException("Chỉ có thể tạo link thanh toán PayOS cho tư vấn tại vườn.");
            if (proposal.ReviewStatus != "APPROVED")
                throw new ConflictException("Báo giá chưa được duyệt. Hãy duyệt báo giá trước khi tạo link thanh toán PayOS.");
            if (proposal.AmountVnd <= 0)
                throw new ConflictException("Báo giá không có khoản phí cần thanh toán qua PayOS.");
            if (revisions.Any(x => x.Payment is not null))
                throw new ConflictException("Hồ sơ đã ghi nhận thanh toán. Không thể tạo thêm link thanh toán PayOS.");
            if (proposal.ScheduledAt is not null)
                throw new ConflictException("Lịch tư vấn đã được chốt. Không thể tạo link thanh toán PayOS.");
            if (proposal.ProposedAt <= now)
                throw new ConflictException("Giờ hẹn dự kiến đã qua. Hãy cập nhật và duyệt lại lịch hẹn trước khi tạo link thanh toán PayOS.");
            var cutoff = SiteVisitLeadTimePolicy.PaymentCutoff(proposal);
            if (cutoff <= now)
                throw new ConflictException("Đã qua hạn thanh toán. Hãy yêu cầu hẹn lại trước khi tạo link PayOS.");

            var all = revisions.SelectMany(x => x.PayOsTransactions).ToArray();
            var active = all.Where(x => x.Status is "CREATING" or "PENDING" or "RECONCILIATION_REQUIRED").ToArray();
            if (active.Length != 0)
            {
                if (active.Length == 1 && active[0].ProposalId == proposal.Id && active[0].Status == "PENDING"
                    && active[0].ExpiresAt > now && !string.IsNullOrWhiteSpace(active[0].CheckoutUrl))
                    return (active[0], false);
                throw new ConflictException("Hồ sơ còn đơn PayOS chưa xác định kết quả. Hãy đối soát đơn hiện tại trước khi tạo link mới.");
            }

            var expiresAt = SiteVisitLeadTimePolicy.CheckoutExpiry(proposal, now);
            if (expiresAt <= now || expiresAt.ToUnixTimeSeconds() > int.MaxValue)
                throw new ConflictException("Thời gian còn lại không đủ để tạo link PayOS. Cần hẹn lại.");
            var orderCode = checked(now.ToUnixTimeMilliseconds() * 1_000 + RandomNumberGenerator.GetInt32(0, 1_000));
            var row = new PayOsTransaction { OrderCode = orderCode, ProposalId = proposal.Id, AmountVnd = proposal.AmountVnd,
                PublicStatusToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(),
                CreatedAt = now, ExpiresAt = expiresAt, CreatedBy = actor, Status = "CREATING" };
            proposal.PayOsTransactions.Add(row);
            return (row, true);
        }, ct);

    internal static IQueryable<PayOsTransaction> SupersededPayments(AppDbContext context) =>
        context.Set<PayOsTransaction>().Where(x => x.RentalProposal != null &&
            x.RentalProposal.Status == ProposalStatus.SUPERSEDED && x.Status == "RECONCILIATION_REQUIRED" && x.ProviderCode == "00");

    public Task<bool> HasSupersededPaymentAsync(int consultationId, CancellationToken ct) =>
        SupersededPayments(db).AnyAsync(x => x.RentalProposal!.ConsultationId == consultationId, ct);

    public async Task<PayOsTransaction?> FindBlockedRentalCheckoutAsync(long orderCode, CancellationToken ct)
    {
        var consultationId = await RentalAttemptsForOrder(orderCode)
            .Select(row => (int?)row.RentalProposal!.ConsultationId).SingleOrDefaultAsync(ct);
        if (consultationId is not int id || !await HasSupersededPaymentAsync(id, ct)) return null;
        return await db.Set<PayOsTransaction>().AsNoTracking().Where(x => x.RentalProposal != null &&
            x.RentalProposal.ConsultationId == id && x.RentalProposal.Status == ProposalStatus.WAITING_DEPOSIT &&
            (x.Status == "PENDING" || x.Status == "RECONCILIATION_REQUIRED") &&
            db.Set<RentalStockHold>().Any(hold => hold.Id == x.RentalStockHoldId && hold.Status == RentalStockHoldStatus.Temporary))
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
    }

    private IQueryable<PayOsTransaction> RentalAttemptsForOrder(long orderCode) =>
        db.Set<PayOsTransaction>().Where(x => x.OrderCode == orderCode && x.RentalProposalId != null &&
            x.PaymentType == "RENTAL_DEPOSIT");

    public async Task MarkBlockedRentalCheckoutAsync(long orderCode, CancellationToken ct)
    {
        var id = await RentalAttemptsForOrder(orderCode).Select(x => x.RentalProposal!.ConsultationId).SingleAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(id, ct);
        if (await HasSupersededPaymentAsync(id, ct))
            await RentalAttemptsForOrder(orderCode).Where(x => x.Status == "PENDING" &&
                x.RentalProposal!.Status == ProposalStatus.WAITING_DEPOSIT)
                .ExecuteUpdateAsync(updates => updates.SetProperty(x => x.Status, "RECONCILIATION_REQUIRED"), ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<PagedResult<PaymentListItem>> ListPaymentsAsync(PaymentListQuery query, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var rows = db.Set<PayOsTransaction>().AsNoTracking()
            .Where(x => x.PaymentType == "SITE_VISIT" || x.PaymentType == "RENTAL_DEPOSIT" || x.PaymentType == "RENTAL_BALANCE" ||
                x.PaymentType == ZoneExpansionRepository.PaymentType || x.PaymentType == CropConversionRepository.PaymentType)
            .Select(x => new {
                x.Id, x.OrderCode, x.PaymentType, x.AmountVnd, x.CreatedAt, x.PaidAt, x.ExpiresAt, x.RentalProposalId, x.ElectronicRentalId, x.CropConversionId,
                ZoneExpansionId = x.ZoneExpansionQuoteId == null ? null : (int?)db.Set<RentalZoneExpansionQuote>().Where(q => q.Id == x.ZoneExpansionQuoteId).Select(q => q.ExpansionId).FirstOrDefault(),
                Status = x.Status == "PENDING" && x.ExpiresAt <= now ||
                    x.PaymentType == "RENTAL_BALANCE" && x.Status != "SUCCEEDED" && x.ProviderCode == "00"
                    ? "RECONCILIATION_REQUIRED" : x.Status,
                ConsultationId = x.PaymentType == "SITE_VISIT" ? x.Proposal.ConsultationId
                    : x.PaymentType == "RENTAL_BALANCE" ? x.ElectronicRental!.Proposal.ConsultationId
                    : x.CropConversionId != null ? db.Set<CropConversion>().Where(c => c.Id == x.CropConversionId).Select(c => c.ConsultationId).FirstOrDefault()
                    : x.ZoneExpansionQuoteId != null ? db.Set<RentalZoneExpansionQuote>().Where(q => q.Id == x.ZoneExpansionQuoteId).Select(q => q.Expansion.ConsultationId).FirstOrDefault() : x.RentalProposal!.ConsultationId,
                CustomerName = x.PaymentType == "SITE_VISIT" ? x.Proposal.Consultation.CustomerName
                    : x.PaymentType == "RENTAL_BALANCE" ? x.ElectronicRental!.Proposal.Consultation.CustomerName
                    : x.CropConversionId != null ? db.Set<CropConversion>().Where(c => c.Id == x.CropConversionId).Select(c => c.Consultation.CustomerName).FirstOrDefault()!
                    : x.ZoneExpansionQuoteId != null ? db.Set<RentalZoneExpansionQuote>().Where(q => q.Id == x.ZoneExpansionQuoteId).Select(q => q.Expansion.Consultation.CustomerName).FirstOrDefault()! : x.RentalProposal!.Consultation.CustomerName
            });
        if (query.OrderCode is long order) rows = rows.Where(x => x.OrderCode == order);
        if (!string.IsNullOrWhiteSpace(query.PaymentType)) rows = rows.Where(x => x.PaymentType == query.PaymentType);
        if (!string.IsNullOrWhiteSpace(query.Status)) rows = rows.Where(x => x.Status == query.Status);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToLowerInvariant();
            _ = long.TryParse(search.TrimStart('#'), out var number);
            rows = rows.Where(x => x.OrderCode == number || x.ConsultationId == number || x.ElectronicRentalId == number || x.CustomerName.ToLower().Contains(search));
        }
        var total = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new PaymentListItem(x.OrderCode, x.ConsultationId, x.RentalProposalId, x.CustomerName,
                x.PaymentType, x.AmountVnd, x.Status, x.CreatedAt, x.PaidAt, x.ExpiresAt, x.ElectronicRentalId, x.ZoneExpansionId, x.CropConversionId)).ToArrayAsync(ct);
        return new(items, total, query.Page, query.PageSize);
    }

    public async Task SaveLinkAsync(long orderCode, string paymentLinkId, string checkoutUrl, string qrCode, DateTimeOffset? expiresAt, CancellationToken ct)
    {
        var consultationId = await db.Set<PayOsTransaction>().Where(x => x.OrderCode == orderCode)
            .Select(x => x.Proposal != null ? x.Proposal.ConsultationId : x.RentalProposal!.ConsultationId).SingleAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(consultationId, ct);
        var row = await db.Set<PayOsTransaction>().SingleAsync(x => x.OrderCode == orderCode, ct);
        // Checkout reserved this attempt in the same context before calling the provider.
        await db.Entry(row).ReloadAsync(ct);
        if (row.Status is not ("CREATING" or "RECONCILIATION_REQUIRED")) return;
        row.PaymentLinkId = paymentLinkId;
        row.CheckoutUrl = checkoutUrl;
        row.QrCode = qrCode;
        var exceedsRequestedExpiry = expiresAt > row.ExpiresAt;
        if (expiresAt is not null) row.ExpiresAt = expiresAt.Value;
        if (row.Status == "CREATING")
            row.Status = exceedsRequestedExpiry ? "RECONCILIATION_REQUIRED" : "PENDING";
        var ownership = row.PaymentType == "RENTAL_DEPOSIT"
            ? await db.DeviceProposals.Where(x => x.Id == row.RentalProposalId).Select(x => new { x.Consultation.EngineerId, x.ConsultationId }).SingleAsync(ct)
            : await db.Set<SiteVisitProposal>().Where(x => x.Id == row.ProposalId).Select(x => new { x.Consultation.EngineerId, x.ConsultationId }).SingleAsync(ct);
        if (row.Status == "PENDING" && row.RentalProposalId is int rentalProposalId)
        {
            var hold = await db.Set<RentalStockHold>().SingleAsync(x => x.Id == row.RentalStockHoldId, ct);
            if (hold.Status == RentalStockHoldStatus.Temporary)
                hold.ExpiresAt = row.ExpiresAt;
            await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Đã tạo link đặt cọc thuê thiết bị",
                $"Yêu cầu tư vấn #{ownership.ConsultationId}: link PayOS có hiệu lực đến {row.ExpiresAt:dd/MM/yyyy HH:mm} UTC. Phương án #{rentalProposalId}, giao dịch #{row.OrderCode}.", row.CreatedAt, ct);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task MarkUncertainAsync(long orderCode, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        await db.Set<PayOsTransaction>().Where(x => x.OrderCode == orderCode && (x.Status == "CREATING" || x.Status == "PENDING"))
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Status, "RECONCILIATION_REQUIRED")
                .SetProperty(x => x.VerifiedAt, now), ct);
    }

    public async Task<PayOsTransaction?> FindAsync(long orderCode, int actor, bool administrator, CancellationToken ct)
    {
        var row = await db.Set<PayOsTransaction>().AsNoTracking().Include(x => x.Proposal).ThenInclude(x => x!.Consultation)
            .Include(x => x.RentalProposal).ThenInclude(x => x!.Consultation).SingleOrDefaultAsync(x => x.OrderCode == orderCode, ct);
        if (row is null) return null;
        if (row.PaymentType is "RENTAL_BALANCE" or RentalSupplementRepository.ServicePaymentType or RentalSupplementRepository.RentPaymentType
            or ZoneExpansionRepository.PaymentType or CropConversionRepository.PaymentType or RentalRenewalRepository.PaymentType)
        {
            if (!administrator) throw AccessDeniedException.OutsideScope();
            return row;
        }
        var consultation = row.PaymentType == "RENTAL_DEPOSIT" ? row.RentalProposal!.Consultation : row.Proposal!.Consultation;
        if (!administrator && consultation.EngineerId != actor) throw AccessDeniedException.OutsideScope();
        return row;
    }

    public async Task<string?> GetPublicStatusAsync(string token, CancellationToken ct)
    {
        var row = await db.Set<PayOsTransaction>().AsNoTracking()
            .Where(x => x.PublicStatusToken == token)
            .Select(x => new { x.Status, x.ExpiresAt })
            .SingleOrDefaultAsync(ct);
        if (row is null) return null;
        return row.Status == "PENDING" && row.ExpiresAt <= DateTimeOffset.UtcNow ? "RECONCILIATION_REQUIRED" : row.Status;
    }

    public Task<PayOsPublicReceipt?> GetPublicReceiptAsync(string token, CancellationToken ct) =>
        db.Set<PayOsTransaction>().AsNoTracking()
            .Where(x => x.PublicStatusToken == token && x.Status == "SUCCEEDED")
            .Select(x => new PayOsPublicReceipt(x.OrderCode, x.AmountVnd, x.PaymentType, x.PaidAt))
            .SingleOrDefaultAsync(ct);

    public Task<bool> ApplyVerifiedAsync(PayOsVerifiedWebhook webhook, DateTimeOffset verifiedAt, CancellationToken ct) =>
        ApplyProviderUpdateAsync(webhook, null, verifiedAt, ct);

    private async Task<bool> ApplyRentalProviderUpdateAsync(PayOsVerifiedWebhook webhook, string? reconciliationStatus,
        DateTimeOffset verifiedAt, CancellationToken ct, PayOsProviderStatus? provider = null)
    {
        var info = await db.Set<PayOsTransaction>().Where(x => x.OrderCode == webhook.OrderCode)
            .Select(x => new { x.RentalProposalId, x.RentalProposal!.ConsultationId }).SingleOrDefaultAsync(ct);
        if (info?.RentalProposalId is not int proposalId) return false;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(info.ConsultationId, ct);
        var row = await db.Set<PayOsTransaction>().SingleAsync(x => x.OrderCode == webhook.OrderCode, ct);
        var proposal = await db.DeviceProposals.SingleAsync(x => x.Id == proposalId, ct);
        var hold = await db.Set<RentalStockHold>().SingleOrDefaultAsync(x => x.Id == row.RentalStockHoldId && x.DeviceProposalId == proposalId, ct);
        await db.Entry(row).ReloadAsync(ct);
        await db.Entry(proposal).ReloadAsync(ct);
        if (hold is not null) await db.Entry(hold).ReloadAsync(ct);
        if (row.Status == "SUCCEEDED")
        {
            await tx.CommitAsync(ct);
            if (reconciliationStatus == "Paid") await ContinuePaidAsync(row.OrderCode, verifiedAt, ct);
            return true;
        }
        if (proposal.Status == ProposalStatus.SUPERSEDED)
        {
            var validPaid = webhook.Success && webhook.Code == "00" && webhook.Amount == row.AmountVnd &&
                !string.IsNullOrWhiteSpace(webhook.PaymentLinkId) &&
                (row.PaymentLinkId == null || row.PaymentLinkId == webhook.PaymentLinkId) &&
                (provider is null || provider.OrderCode == row.OrderCode && provider.AmountVnd == row.AmountVnd &&
                    provider.AmountPaid == row.AmountVnd);
            if (validPaid && (row.Status != "RECONCILIATION_REQUIRED" || row.ProviderCode != "00"))
            {
                row.Status = "RECONCILIATION_REQUIRED";
                row.ProviderCode = "00";
                row.ProviderPaymentLinkId = webhook.PaymentLinkId;
                row.ProviderReference = webhook.Reference;
                row.ProviderAmountVnd = webhook.Amount;
                row.ProviderTransactionDateTime = webhook.TransactionDateTime;
                row.VerifiedAt = verifiedAt;
                await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Cần đối soát đặt cọc đến muộn",
                    $"Yêu cầu tư vấn #{info.ConsultationId}: PayOS ghi nhận thanh toán đến muộn. Phương án #{proposal.Id}, giao dịch #{row.OrderCode}.",
                    verifiedAt, ct);
                await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
            return true;
        }
        if (hold?.Status == RentalStockHoldStatus.Released)
        {
            if (webhook.Success || reconciliationStatus == "Paid")
            {
                row.Status = "RECONCILIATION_REQUIRED";
                row.ProviderReference = webhook.Reference;
                row.ProviderAmountVnd = webhook.Amount;
                row.VerifiedAt = verifiedAt;
                await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
            return true;
        }
        if (reconciliationStatus is not (null or "Paid") && row.ProviderCode == "00" && row.Status == "RECONCILIATION_REQUIRED")
        {
            await tx.CommitAsync(ct);
            return true;
        }
        row.ProviderReference = webhook.Reference;
        row.ProviderPaymentLinkId = webhook.PaymentLinkId;
        row.ProviderCode = webhook.Code;
        row.ProviderAmountVnd = webhook.Amount;
        row.ProviderTransactionDateTime = webhook.TransactionDateTime;
        if (provider is not null && provider.OrderCode == row.OrderCode && provider.AmountVnd == row.AmountVnd &&
            !string.IsNullOrWhiteSpace(provider.PaymentLinkId) &&
            (row.PaymentLinkId is null || row.PaymentLinkId == provider.PaymentLinkId))
        {
            row.PaymentLinkId ??= provider.PaymentLinkId;
            row.CheckoutUrl = string.IsNullOrWhiteSpace(row.CheckoutUrl) ? provider.CheckoutUrl ?? "" : row.CheckoutUrl;
            if (provider.Status == "Pending" && row.ExpiresAt > verifiedAt &&
                row.Status is "CREATING" or "RECONCILIATION_REQUIRED" or "PENDING")
            {
                row.Status = "PENDING";
                row.VerifiedAt = verifiedAt;
                if (hold is { Status: RentalStockHoldStatus.Temporary } && !string.IsNullOrWhiteSpace(row.CheckoutUrl))
                    hold.ExpiresAt = row.ExpiresAt;
                await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return true;
            }
        }
        if (reconciliationStatus is not (null or "Paid" or "Pending"))
        {
            var interruptedCreationFailed = row.Status == "CREATING" && row.PaymentLinkId is null && reconciliationStatus == "Failed";
            row.Status = reconciliationStatus switch { "Cancelled" or "Failed" => "FAILED", "Expired" => "EXPIRED", _ => "RECONCILIATION_REQUIRED" };
            row.VerifiedAt = verifiedAt;
            if (interruptedCreationFailed) await NotifyRentalLinkFailureAsync(info.ConsultationId, ct);
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return true;
        }
        DateTimeOffset paidAt = default;
        var valid = webhook.Success && webhook.Code == "00" && webhook.Amount == row.AmountVnd &&
            row.PaymentLinkId == webhook.PaymentLinkId && hold is { Status: RentalStockHoldStatus.Temporary } &&
            (proposal.Status == ProposalStatus.WAITING_DEPOSIT || proposal.Status == ProposalStatus.WAITING_CUSTOMER_RESPONSE && reconciliationStatus == "Paid") &&
            !await RentalAttempts(proposal.Id).AnyAsync(x => x.Id > row.Id && (x.Status == "PENDING" || x.Status == "CREATING" || x.Status == "RECONCILIATION_REQUIRED"), ct) && TryParseProviderDateTime(webhook.TransactionDateTime, out paidAt) &&
            paidAt >= row.CreatedAt.AddMinutes(-2) && paidAt <= row.ExpiresAt.AddDays(1) &&
            (provider is null || provider.Status == "Paid" && provider.OrderCode == row.OrderCode &&
                provider.AmountVnd == row.AmountVnd && provider.AmountPaid == row.AmountVnd && provider.PaymentLinkId == row.PaymentLinkId);
        if (!valid)
        {
            if (webhook.Success && webhook.Code == "00" || reconciliationStatus == "Paid")
            {
                if (!await RentalAttempts(proposal.Id).AnyAsync(x => x.Id != row.Id && (x.Status == "PENDING" || x.Status == "CREATING" || x.Status == "RECONCILIATION_REQUIRED"), ct))
                    row.Status = "RECONCILIATION_REQUIRED";
                row.VerifiedAt = verifiedAt;
                if (row.LatePaymentNoticeAt is null)
                {
                    row.LatePaymentNoticeAt = verifiedAt;
                    await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Cần đối soát đặt cọc",
                        $"Yêu cầu tư vấn #{info.ConsultationId}: PayOS báo thu tiền giao dịch #{row.OrderCode}, cần xác minh.", verifiedAt, ct);
                }
            }
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return true;
        }
        row.Status = "SUCCEEDED"; row.VerifiedAt = verifiedAt; row.PaidAt = paidAt.ToUniversalTime();
        proposal.Status = ProposalStatus.DEPOSIT_CONFIRMED;
        proposal.DepositConfirmedAt = row.PaidAt;
        proposal.DepositConfirmationNote = $"PayOS:{row.OrderCode}";
        hold!.Status = RentalStockHoldStatus.Confirmed;
        hold.ConfirmedAt = verifiedAt;
        var recipient = await db.Consultations.Where(x => x.Id == info.ConsultationId).Select(x => x.Email).SingleAsync(ct);
        FarmMonitoring.Infrastructure.BackgroundJobs.RentalPaymentEmailService.QueueReceipt(db, row, recipient, verifiedAt);
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Khách hàng đã đặt cọc thuê thiết bị",
            $"Yêu cầu tư vấn #{info.ConsultationId}: Khách hàng {await db.Consultations.Where(x => x.Id == info.ConsultationId).Select(x => x.CustomerName).SingleAsync(ct)} đã thanh toán đặt cọc thuê thiết bị {row.AmountVnd:N0} VNĐ lúc {row.PaidAt.Value.AddHours(7):dd/MM/yyyy HH:mm} (UTC+7). Phương án #{proposal.Id}, giao dịch #{row.OrderCode}. Mở chi tiết tư vấn để xem hồ sơ lắp đặt.", verifiedAt, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await ContinuePaidAsync(row.OrderCode, verifiedAt, ct);
        return true;
    }

    private async Task<bool> ApplyProviderUpdateAsync(PayOsVerifiedWebhook webhook, string? reconciliationStatus,
        DateTimeOffset verifiedAt, CancellationToken ct)
    {
        var transaction = await db.Set<PayOsTransaction>().AsNoTracking().Where(x => x.OrderCode == webhook.OrderCode)
            .Select(x => new { x.PaymentType, x.ElectronicRentalId, x.RentalSupplementQuoteId, x.RentalSupplementFinalQuoteId, x.ZoneExpansionQuoteId,
                x.CropConversionId, x.RentalRenewalId, x.AmountVnd,
                ConsultationId = x.ElectronicRentalId != null || x.RentalSupplementQuoteId != null || x.RentalSupplementFinalQuoteId != null || x.ZoneExpansionQuoteId != null || x.CropConversionId != null || x.RentalRenewalId != null ? (int?)null
                    : x.PaymentType == "RENTAL_DEPOSIT" ? x.RentalProposal!.ConsultationId : x.Proposal!.ConsultationId })
            .SingleOrDefaultAsync(ct);
        if (transaction?.RentalRenewalId is int renewal)
        {
            PayOsProviderStatus? proof = null;
            if (conversionPaymentProvider is { IsConfigured: true } && webhook.Success && webhook.Code == "00")
            {
                try
                {
                    var status = await conversionPaymentProvider.GetPaymentStatusAsync(webhook.OrderCode, ct);
                    if (status.OrderCode == webhook.OrderCode && status.PaymentLinkId == webhook.PaymentLinkId)
                        proof = status;
                }
                catch (Exception) when (!ct.IsCancellationRequested) { }
            }
            return await RentalRenewalRepository.ApplyProofAsync(db, renewal, webhook.OrderCode, proof, verifiedAt, ct);
        }
        if (transaction?.CropConversionId is int conversion)
        {
            PayOsProviderStatus? proof = null;
            if (conversionPaymentProvider is { IsConfigured: true } && webhook.Success && webhook.Code == "00")
                proof = await PayOsService.TryReadInterruptedCheckoutAsync(conversionPaymentProvider, webhook.OrderCode,
                    transaction.AmountVnd, ct);
            return await CropConversionRepository.ApplyPaymentAsync(db, conversion, webhook, proof, verifiedAt, ct);
        }
        if (transaction?.ZoneExpansionQuoteId is int expansionQuote)
            return await ZoneExpansionRepository.ApplyPaymentAsync(db, expansionQuote, webhook, null, verifiedAt, ct);
        if (transaction?.PaymentType == "RENTAL_DEPOSIT")
            return await ApplyRentalProviderUpdateAsync(webhook, reconciliationStatus, verifiedAt, ct);
        if (transaction?.ElectronicRentalId is int electronicId)
            return await ElectronicRentalRepository.ApplyBalancePaymentAsync(db, electronicId, webhook, null, verifiedAt, ct);
        if (transaction?.RentalSupplementQuoteId is int supplementQuote)
            return await RentalSupplementRepository.ApplyPaymentAsync(db, supplementQuote, webhook, null, verifiedAt, ct);
        if (transaction?.RentalSupplementFinalQuoteId is int finalQuote)
            return await RentalSupplementRepository.ApplyRentPaymentAsync(db, finalQuote, webhook, null, verifiedAt, ct);
        var consultationId = transaction?.ConsultationId;
        if (consultationId is null) return false;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var lead = await LockAsync(consultationId.Value, ct);
        var revisions = await db.Set<SiteVisitProposal>().Include(x => x.Payment).Include(x => x.PayOsTransactions)
            .Where(x => x.ConsultationId == consultationId).OrderBy(x => x.Revision).ToListAsync(ct);
        var row = revisions.SelectMany(x => x.PayOsTransactions).SingleOrDefault(x => x.OrderCode == webhook.OrderCode);
        if (row is null) return false;
        if (row.Status == "SUCCEEDED")
        {
            await tx.CommitAsync(ct);
            if (reconciliationStatus == "Paid") await ContinuePaidAsync(row.OrderCode, verifiedAt, ct);
            return true;
        }
        row.ProviderReference = webhook.Reference;
        row.ProviderPaymentLinkId = webhook.PaymentLinkId;
        row.ProviderCode = webhook.Code;
        row.ProviderAmountVnd = webhook.Amount;
        row.ProviderTransactionDateTime = webhook.TransactionDateTime;
        if (reconciliationStatus is not (null or "Paid" or "Pending"))
        {
            row.Status = reconciliationStatus switch
            {
                "Cancelled" or "Failed" => "FAILED",
                "Expired" => "EXPIRED",
                _ => "RECONCILIATION_REQUIRED"
            };
            row.VerifiedAt = verifiedAt;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        }
        if (row.Status == "EXPIRED" && webhook.Success)
        {
            row.Status = "RECONCILIATION_REQUIRED"; row.VerifiedAt = verifiedAt;
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return true;
        }

        var current = revisions.LastOrDefault();
        var amountMatches = webhook.Amount == row.AmountVnd;
        var linkMatches = row.PaymentLinkId == webhook.PaymentLinkId;
        if (!amountMatches || !linkMatches || !webhook.Success || webhook.Code != "00")
        {
            // Ignore provider non-payment notifications; a mismatch on an apparent success needs human reconciliation.
            if (webhook.Success && webhook.Code == "00") { row.Status = "RECONCILIATION_REQUIRED"; row.VerifiedAt = verifiedAt; }
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return true;
        }

        if (current is null || current.Id != row.ProposalId || current.ReviewStatus != "APPROVED" || current.Channel != "ON_SITE"
            || lead.Channel != "ON_SITE" || lead.Status != ConsultationStatus.IN_PROGRESS || revisions.Any(x => x.Payment is not null)
            || current.ScheduledAt is not null || revisions.SelectMany(x => x.PayOsTransactions).Any(x => x.OrderCode != row.OrderCode && x.Status is "PENDING" or "CREATING" or "RECONCILIATION_REQUIRED")
            || !TryParseProviderDateTime(webhook.TransactionDateTime, out var paidAt)
            || paidAt < row.CreatedAt.AddMinutes(-2) || paidAt > row.ExpiresAt.AddDays(1))
        {
            row.Status = "RECONCILIATION_REQUIRED"; row.VerifiedAt = verifiedAt;
        }
        else
        {
            row.Status = "SUCCEEDED"; row.VerifiedAt = verifiedAt; row.PaidAt = paidAt.ToUniversalTime();
            row.ProviderReference = webhook.Reference; row.ProviderCode = webhook.Code;
            current.Payment = new SiteVisitPayment { Source = "PAYOS", PaidAmountVnd = row.AmountVnd,
                PaidAt = row.PaidAt.Value, Reference = webhook.Reference, VerifiedAt = verifiedAt, VerifiedBy = null,
                PayOsTransactionId = row.Id };
            await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Đã nhận thanh toán tư vấn tại vườn",
                $"Yêu cầu tư vấn #{lead.Id}: Khách hàng {lead.CustomerName} đã thanh toán phí tư vấn tại vườn {row.AmountVnd:N0} VNĐ lúc {row.PaidAt.Value.AddHours(7):dd/MM/yyyy HH:mm} (UTC+7). Giao dịch #{row.OrderCode}.", verifiedAt, ct);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (row.Status == "SUCCEEDED") await ContinuePaidAsync(row.OrderCode, verifiedAt, ct);
        return true;
    }

    // A failed follow-up must never roll back a receipt or leak tracked changes into the worker.
    private async Task ContinuePaidAsync(long order, DateTimeOffset verifiedAt, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var store = services.GetRequiredService<AppDbContext>();
            var payment = await store.Set<PayOsTransaction>().AsNoTracking()
                .Where(x => x.OrderCode == order && x.Status == "SUCCEEDED" && x.VerifiedAt != null && x.PaidAt != null)
                .Select(x => new { x.PaymentType, x.Id, x.RentalProposalId, Revision = (int?)x.RentalProposal!.Revision,
                    Visit = (int?)x.Proposal!.ConsultationId }).SingleOrDefaultAsync(ct);
            if (payment is { PaymentType: "RENTAL_DEPOSIT", RentalProposalId: int proposalId, Revision: int revision })
                await services.GetRequiredService<InstallationDossierRepository>()
                    .ConfirmVerifiedDepositAsync(proposalId, revision, verifiedAt, ct);
            else if (payment is { PaymentType: "SITE_VISIT", Visit: int consultationId })
                await services.GetRequiredService<ConsultationRepository>()
                    .ScheduleVerifiedVisitAsync(consultationId, payment.Id, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger?.LogWarning("Payment {Order} committed. Automatic follow-up failed ({ErrorType}).", order, ex.GetType().Name);
        }
    }

    public async Task ApplyReconciliationAsync(long orderCode, PayOsProviderStatus status, DateTimeOffset verifiedAt, CancellationToken ct)
    {
        var target = await db.Set<PayOsTransaction>().Where(x => x.OrderCode == orderCode)
            .Select(x => new { x.ZoneExpansionQuoteId, x.CropConversionId, x.RentalRenewalId }).SingleOrDefaultAsync(ct);
        if (target?.RentalRenewalId is int renewal)
        {
            await RentalRenewalRepository.ApplyProofAsync(db, renewal, orderCode, status, verifiedAt, ct);
            return;
        }
        if (target?.CropConversionId is int conversion)
        {
            await CropConversionRepository.ApplyPaymentAsync(db, conversion,
                ElectronicRentalRepository.ProviderCallback(orderCode, status), status, verifiedAt, ct);
            return;
        }
        if (target?.ZoneExpansionQuoteId is int expansion)
        {
            await ZoneExpansionRepository.ApplyPaymentAsync(db, expansion,
                ElectronicRentalRepository.ProviderCallback(orderCode, status), status, verifiedAt, ct);
            return;
        }
        var finalQuote = await db.Set<PayOsTransaction>().Where(x => x.OrderCode == orderCode)
            .Select(x => x.RentalSupplementFinalQuoteId).SingleOrDefaultAsync(ct);
        if (finalQuote is int final)
        {
            await RentalSupplementRepository.ApplyRentPaymentAsync(db, final, ElectronicRentalRepository.ProviderCallback(orderCode, status), status, verifiedAt, ct);
            return;
        }
        var supplementQuote = await db.Set<PayOsTransaction>().Where(x => x.OrderCode == orderCode)
            .Select(x => x.RentalSupplementQuoteId).SingleOrDefaultAsync(ct);
        if (supplementQuote is int quote)
        {
            await RentalSupplementRepository.ApplyPaymentAsync(db, quote,
                ElectronicRentalRepository.ProviderCallback(orderCode, status), status, verifiedAt, ct);
            return;
        }
        var electronicId = await db.Set<PayOsTransaction>().Where(x => x.OrderCode == orderCode)
            .Select(x => x.ElectronicRentalId).SingleOrDefaultAsync(ct);
        if (electronicId.HasValue)
        {
            await ElectronicRentalRepository.ApplyBalancePaymentAsync(db, electronicId.Value,
                ElectronicRentalRepository.ProviderCallback(orderCode, status), status, verifiedAt, ct);
            return;
        }
        if (await db.Set<PayOsTransaction>().AnyAsync(x => x.OrderCode == orderCode && x.PaymentType == "RENTAL_DEPOSIT", ct))
        {
            var rentalCallback = new PayOsVerifiedWebhook(status.Status == "Paid", status.Status == "Paid" ? "00" : status.Status,
                orderCode, status.AmountPaid, status.PaymentLinkId, status.Reference, status.TransactionDateTime);
            await ApplyRentalProviderUpdateAsync(rentalCallback, status.Status, verifiedAt, ct, status);
            return;
        }
        var callback = new PayOsVerifiedWebhook(status.Status == "Paid", status.Status == "Paid" ? "00" : status.Status,
            orderCode, status.AmountPaid, status.PaymentLinkId, status.Reference, status.TransactionDateTime);
        await ApplyProviderUpdateAsync(callback, status.Status, verifiedAt, ct);
    }

    internal static bool TryParseProviderDateTime(string value, out DateTimeOffset result)
    {
        // payOS webhook examples use a timezone-free local timestamp; payment channels are Vietnam-based (UTC+7).
        if (DateTime.TryParseExact(value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            result = new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeSpan.FromHours(7)).ToUniversalTime();
            return true;
        }
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out result);
    }
}
