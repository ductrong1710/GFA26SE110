using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class RentalSupplementRepository
{
    private const string DeclinePending = "FarmOwner đã từ chối báo phí. Đang xác minh giao dịch trước khi đóng.";
    private const string DeclineNeedsReview = "FarmOwner đã từ chối báo phí. Admin cần đối soát trước khi đóng.";
    public async Task DeclineAsync(int actor, int id, DeclineInput input, IPayOsClient provider, CancellationToken ct)
    {
        if (await IsAdminAsync(actor, ct)) throw AccessDeniedException.OutsideScope();
        var reason = input.Reason?.Trim();
        if (reason?.Length > 1000 || reason?.Contains('\0') == true)
            throw new BusinessRuleException("Lý do từ chối tối đa 1.000 ký tự.");

        int quoteId;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var row = await FindAsync(actor, false, id, true, ct);
            var quote = row.Quotes.MaxBy(x => x.Version);
            if (quote is null || quote.Version != input.Version || quote.Sha256 != input.Sha256)
                throw new ConflictException("Báo phí đã thay đổi. Hãy tải lại.");
            if (quote.DeclinedById == actor) return;

            var now = clock.GetUtcNow();
            if (row.Revision != input.Revision || quote.ExpiresAt <= now ||
                row.Status is not (RentalSupplementStatus.Quoted or RentalSupplementStatus.WaitingServicePayment) ||
                !await ActiveZones(actor, now).AnyAsync(x => x.Id == row.RentalZoneId, ct))
                throw new ConflictException("Báo phí không còn có thể từ chối.");

            quote.DeclinedById = actor;
            quote.DeclinedAt = now;
            quote.DeclineReason = string.IsNullOrWhiteSpace(reason) ? null : reason;
            row.Status = RentalSupplementStatus.Exception;
            row.ReviewReason = DeclinePending;
            row.Revision++;
            quoteId = quote.Id;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        await ResolveDeclineAsync(id, quoteId, provider, ct);
    }

    private async Task ResolveDeclineAsync(int id, int quoteId, IPayOsClient provider, CancellationToken ct)
    {
        var pending = await ServiceAttempts(db, quoteId).AsNoTracking()
            .Where(x => x.Status == "CREATING" || x.Status == "PENDING" || x.Status == "RECONCILIATION_REQUIRED")
            .ToArrayAsync(ct);
        if (provider.IsConfigured)
        {
            foreach (var attempt in pending)
            {
                PayOsProviderStatus proof;
                try
                {
                    proof = await PayOsService.VerifyRentalLinkAsync(provider, attempt.OrderCode, attempt.PaymentLinkId,
                        attempt.AmountVnd, cancel: true, ct);
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    continue;
                }
                await ApplyPaymentAsync(db, quoteId, ElectronicRentalRepository.ProviderCallback(attempt.OrderCode, proof),
                    proof, clock.GetUtcNow(), ct);
            }
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""SELECT "Id" FROM rental_supplements WHERE "Id" = {id} FOR UPDATE""", ct);
        var row = await db.Set<RentalSupplement>().SingleAsync(x => x.Id == id, ct);
        await db.Entry(row).ReloadAsync(ct);
        if (row.Status != RentalSupplementStatus.Exception) return;
        var quote = await db.Set<RentalSupplementQuote>().AsNoTracking().SingleAsync(x => x.Id == quoteId && x.RequestId == id, ct);
        if (quote.DeclinedAt is null) return;
        var now = clock.GetUtcNow();
        var unresolved = await ServiceAttempts(db, quoteId).AnyAsync(x => x.ProviderCode == "00" || x.VerifiedAt == null ||
            x.Status != "FAILED" && x.Status != "EXPIRED", ct);
        var hold = await db.Set<RentalStockHold>().Include(x => x.Lines).SingleAsync(x => x.Id == quote.HoldId, ct);
        if (unresolved || hold.Status != RentalStockHoldStatus.Temporary)
        {
            if (row.ReviewReason == DeclinePending)
            {
                row.ReviewReason = DeclineNeedsReview;
                row.Revision++;
                await NotifyExceptionAsync(db, row, now, ct);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            return;
        }
        await RentalStock.LockTypesAsync(db, hold.Lines.Select(x => x.InventoryDeviceTypeId).ToArray(), ct);
        hold.Status = RentalStockHoldStatus.Released;
        hold.ReleasedAt = now;
        hold.ReleaseReason = "FarmOwner từ chối báo phí, đã xác minh không có khoản thanh toán.";
        row.Status = RentalSupplementStatus.Cancelled;
        row.ReviewReason = hold.ReleaseReason;
        row.Revision++;
        AddWebNotice(db, row.OwnerId, "Đã đóng yêu cầu thuê bổ sung", $"Yêu cầu #{id}: {row.ReviewReason}", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
