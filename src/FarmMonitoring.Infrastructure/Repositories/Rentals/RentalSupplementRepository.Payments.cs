using System.Security.Cryptography;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class RentalSupplementRepository
{
    internal const string ServicePaymentType = "SUPPLEMENT_SERVICE";

    private static IQueryable<PayOsTransaction> ServiceAttempts(AppDbContext database, int quote) =>
        database.Set<PayOsTransaction>().Where(x => x.RentalSupplementQuoteId == quote && x.PaymentType == ServicePaymentType);

    public async Task<PayOsTransactionView[]> PaymentsAsync(int actor, int id, CancellationToken ct)
    {
        var row = await FindAsync(actor, await IsAdminAsync(actor, ct), id, false, ct);
        var selected = row.Quotes.Select(x => x.Id).ToArray();
        var finals = await db.Set<RentalSupplementFinalQuote>().Where(x => x.RequestId == id).Select(x => x.Id).ToArrayAsync(ct);
        var payments = await db.Set<PayOsTransaction>().AsNoTracking().Where(x => x.RentalSupplementQuoteId.HasValue &&
            selected.Contains(x.RentalSupplementQuoteId.Value) || x.RentalSupplementFinalQuoteId.HasValue && finals.Contains(x.RentalSupplementFinalQuoteId.Value)).OrderByDescending(x => x.Id).ToArrayAsync(ct);
        return payments.Select(x => PaymentView(x, clock.GetUtcNow())).ToArray();
    }

    public async Task<PayOsTransactionView> CheckoutAsync(int actor, int id, IPayOsClient provider, CancellationToken ct)
    {
        if (await IsAdminAsync(actor, ct)) throw AccessDeniedException.OutsideScope();
        if (!provider.IsConfigured) throw new ConflictException("PayOS chưa được cấu hình.");
        PayOsTransaction attempt;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            var row = await FindAsync(actor, false, id, true, ct);
            var quote = row.Quotes.MaxBy(x => x.Version);
            var now = clock.GetUtcNow();
            if (row.Status != RentalSupplementStatus.WaitingServicePayment || quote?.AcceptedAt is null ||
                quote.ExpiresAt <= now || !await ActiveZones(actor, now).AnyAsync(x => x.Id == row.RentalZoneId, ct))
                throw new ConflictException("Yêu cầu chưa đủ điều kiện thanh toán phí dịch vụ.");
            var amount = ReadQuote(quote).ServiceVnd;
            if (amount <= 0) throw new ConflictException("Yêu cầu không phát sinh phí dịch vụ.");
            var current = await ServiceAttempts(db, quote.Id).SingleOrDefaultAsync(x => x.Status == "PENDING" ||
                x.Status == "CREATING" || x.Status == "RECONCILIATION_REQUIRED" || x.Status == "SUCCEEDED", ct);
            if (current is { Status: "PENDING" } && current.ExpiresAt > now) return PaymentView(current, now);
            if (current is not null) throw new ConflictException("Cần đối soát giao dịch trước khi tạo link mới.");
            if (!await db.Set<RentalStockHold>().AnyAsync(x => x.Id == quote.HoldId && x.Status == RentalStockHoldStatus.Temporary, ct))
                throw new ConflictException("Lượt giữ kho đã hết hiệu lực.");
            attempt = new PayOsTransaction
            {
                RentalSupplementQuoteId = quote.Id, PaymentType = ServicePaymentType, AmountVnd = amount,
                PublicStatusToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(),
                CreatedBy = actor, CreatedAt = now, ExpiresAt = quote.ExpiresAt
            };
            db.Add(attempt);
            await ReserveSupplementOrderAsync(attempt, now, ct);
            await transaction.CommitAsync(ct);
        }

        return await CreateLinkAsync(attempt, provider, ct);
    }

    private async Task ReserveSupplementOrderAsync(PayOsTransaction attempt, DateTimeOffset now, CancellationToken ct)
    {
        for (var retry = 0; ; retry++)
        {
            attempt.OrderCode = (now.ToUnixTimeMilliseconds() + retry) * 1000 + RandomNumberGenerator.GetInt32(1000);
            try
            {
                await db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateException ex) when (retry < 3 && ex.InnerException is PostgresException
                { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_payos_transactions_OrderCode" })
            {
                // EF restores the transaction savepoint. Move beyond the occupied
                // millisecond; the caller commits the reservation before contacting PayOS.
            }
        }
    }

    private async Task<PayOsTransactionView> CreateLinkAsync(PayOsTransaction attempt, IPayOsClient provider, CancellationToken ct)
    {
        if (await HasDeclinedQuoteAsync(attempt, ct))
            throw new ConflictException("FarmOwner đã từ chối báo phí. Không thể mở link thanh toán.");
        try
        {
            var link = await provider.CreatePaymentLinkAsync(attempt.OrderCode, attempt.AmountVnd, $"BS-{attempt.OrderCode}",
                attempt.PublicStatusToken!, attempt.ExpiresAt, ct);
            if (link.ExpiresAt > attempt.ExpiresAt || string.IsNullOrWhiteSpace(link.PaymentLinkId) ||
                !Uri.TryCreate(link.CheckoutUrl, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
                throw new ConflictException("Link PayOS cần đối soát.");
            await db.Set<PayOsTransaction>().Where(x => x.Id == attempt.Id && x.Status == "CREATING")
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.Status, "PENDING").SetProperty(x => x.PaymentLinkId, link.PaymentLinkId)
                    .SetProperty(x => x.CheckoutUrl, link.CheckoutUrl).SetProperty(x => x.QrCode, link.QrCode)
                    .SetProperty(x => x.ExpiresAt, link.ExpiresAt ?? attempt.ExpiresAt), ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            await db.Set<PayOsTransaction>().Where(x => x.Id == attempt.Id && x.Status == "CREATING")
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.Status, "RECONCILIATION_REQUIRED"), ct);
            throw new ConflictException("Chưa xác minh được link PayOS. Cần đối soát trước khi tạo lại.");
        }
        await db.Entry(attempt).ReloadAsync(ct);
        if (await HasDeclinedQuoteAsync(attempt, ct))
            throw new ConflictException("FarmOwner đã từ chối báo phí. Hệ thống đang đóng link thanh toán.");
        return PaymentView(attempt, clock.GetUtcNow());
    }

    private Task<bool> HasDeclinedQuoteAsync(PayOsTransaction attempt, CancellationToken ct) =>
        attempt.RentalSupplementQuoteId is int quoteId
            ? db.Set<RentalSupplementQuote>().AnyAsync(x => x.Id == quoteId && x.DeclinedAt != null, ct)
            : Task.FromResult(false);

    public async Task<PayOsTransactionView> ReconcileAsync(int actor, int id, long order, IPayOsClient provider, CancellationToken ct)
    {
        var row = await FindAsync(actor, await IsAdminAsync(actor, ct), id, false, ct);
        var quotes = row.Quotes.Select(x => x.Id).ToArray();
        var finals = await db.Set<RentalSupplementFinalQuote>().Where(x => x.RequestId == id).Select(x => x.Id).ToArrayAsync(ct);
        var payment = await db.Set<PayOsTransaction>().AsNoTracking().SingleOrDefaultAsync(x =>
            x.OrderCode == order && (x.RentalSupplementQuoteId.HasValue && quotes.Contains(x.RentalSupplementQuoteId.Value) ||
                x.RentalSupplementFinalQuoteId.HasValue && finals.Contains(x.RentalSupplementFinalQuoteId.Value)), ct)
            ?? throw new NotFoundException("Không tìm thấy giao dịch của yêu cầu thuê bổ sung.");
        if (payment.Status != "SUCCEEDED")
        {
            var declined = payment.RentalSupplementQuoteId is int source && row.Quotes.Any(x => x.Id == source && x.DeclinedAt != null);
            var status = declined
                ? await PayOsService.VerifyRentalLinkAsync(provider, order, payment.PaymentLinkId, payment.AmountVnd, cancel: true, ct)
                : await provider.GetPaymentStatusAsync(order, ct);
            var callback = ElectronicRentalRepository.ProviderCallback(order, status);
            if (payment.RentalSupplementFinalQuoteId is int final)
                await ApplyRentPaymentAsync(db, final, callback, status, clock.GetUtcNow(), ct);
            else await ApplyPaymentAsync(db, payment.RentalSupplementQuoteId!.Value, callback, status, clock.GetUtcNow(), ct);
        }
        if (row.Quotes.MaxBy(x => x.Version) is { DeclinedAt: not null } quote)
            await ResolveDeclineAsync(id, quote.Id, provider, ct);
        else
            await ExpireAsync(id, ct);
        payment = await db.Set<PayOsTransaction>().AsNoTracking().SingleAsync(x => x.Id == payment.Id, ct);
        return PaymentView(payment, clock.GetUtcNow());
    }

    private static bool MatchesPaidProvider(PayOsTransaction row, PayOsProviderStatus? provider) =>
        provider is not null && provider.Status == "Paid" && provider.OrderCode == row.OrderCode &&
        provider.AmountVnd == row.AmountVnd && provider.AmountPaid == row.AmountVnd &&
        (row.PaymentLinkId is null || provider.PaymentLinkId == row.PaymentLinkId);

    private static void RecordProviderDetails(PayOsTransaction row, PayOsVerifiedWebhook callback)
    {
        row.ProviderCode = callback.Code;
        row.ProviderReference = callback.Reference;
        row.ProviderAmountVnd = callback.Amount;
        row.ProviderPaymentLinkId = callback.PaymentLinkId;
        row.ProviderTransactionDateTime = callback.TransactionDateTime;
    }

    internal static async Task<bool> ApplyPaymentAsync(AppDbContext db, int quoteId, PayOsVerifiedWebhook callback,
        PayOsProviderStatus? provider, DateTimeOffset now, CancellationToken ct)
    {
        var requestId = await db.Set<RentalSupplementQuote>().Where(x => x.Id == quoteId).Select(x => x.RequestId).SingleAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""SELECT "Id" FROM rental_supplements WHERE "Id" = {requestId} FOR UPDATE""", ct);
        var request = await db.Set<RentalSupplement>().Include(x => x.RentalZone).Include(x => x.Quotes)
            .SingleAsync(x => x.Id == requestId, ct);
        await db.Entry(request).ReloadAsync(ct);
        var quote = request.Quotes.Single(x => x.Id == quoteId);
        await db.Entry(quote).ReloadAsync(ct);
        var row = await ServiceAttempts(db, quoteId).SingleAsync(x => x.OrderCode == callback.OrderCode, ct);
        await db.Entry(row).ReloadAsync(ct);
        if (provider is null && row.WebhookReceivedAt is null) row.WebhookReceivedAt = now;
        if (row.Status == "SUCCEEDED")
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        }
        // A checkout reserved before decline may still be waiting for PayOS to create the link.
        if (quote.DeclinedAt.HasValue && row.Status == "CREATING" && provider?.Status == "Failed" &&
            string.IsNullOrEmpty(provider.PaymentLinkId) && now < row.ExpiresAt)
            return true;
        if (provider is not null && PayOsService.IsInactiveUnpaid(provider, row.OrderCode, row.PaymentLinkId, row.AmountVnd))
        {
            if (row.ProviderCode != "00") row.Status = provider.Status == "Expired" ? "EXPIRED" : "FAILED";
        }
        else if (callback.Success && callback.Code == "00")
        {
            var previouslyReported = row.ProviderCode == "00" && row.ProviderAmountVnd == callback.Amount &&
                row.ProviderPaymentLinkId == callback.PaymentLinkId && row.ProviderReference == callback.Reference;
            var identity = MatchesPaidProvider(row, provider);
            RecordProviderDetails(row, callback);
            var other = await ServiceAttempts(db, quoteId).AnyAsync(x => x.Id != row.Id && (x.Status == "PENDING" ||
                x.Status == "CREATING" || x.Status == "RECONCILIATION_REQUIRED" || x.Status == "SUCCEEDED"), ct);
            var matches = quote.AcceptedAt.HasValue && callback.Amount == row.AmountVnd &&
                callback.Amount == ReadQuote(quote).ServiceVnd && !string.IsNullOrWhiteSpace(callback.PaymentLinkId) &&
                (row.PaymentLinkId == callback.PaymentLinkId || row.PaymentLinkId is null && identity) &&
                (provider is null || identity) && ConsultationRepository.TryParseProviderDateTime(callback.TransactionDateTime, out var paid) &&
                paid >= row.CreatedAt.AddMinutes(-2) && paid <= row.ExpiresAt && paid <= now.AddMinutes(5);
            if (quote.DeclinedAt.HasValue)
            {
                row.Status = matches && (identity || request.Status != RentalSupplementStatus.Cancelled) ? "SUCCEEDED" : "RECONCILIATION_REQUIRED";
                if (row.Status == "SUCCEEDED")
                {
                    ConsultationRepository.TryParseProviderDateTime(callback.TransactionDateTime, out var verifiedPaid);
                    row.PaidAt = verifiedPaid.ToUniversalTime();
                    row.PaymentLinkId ??= callback.PaymentLinkId;
                }
                // A completed decline must not reopen and conflict with a later request in the same Zone.
                if (!previouslyReported)
                {
                    request.ReviewReason = "Có bằng chứng thanh toán trên báo phí đã từ chối. Admin cần đối soát.";
                    request.Revision++;
                    await NotifyExceptionAsync(db, request, now, ct);
                }
            }
            else if (!other && matches && request.Status == RentalSupplementStatus.WaitingServicePayment &&
                now < request.RentalZone.EndsAt &&
                await db.Set<RentalStockHold>().AnyAsync(x => x.Id == quote.HoldId && x.Status == RentalStockHoldStatus.Temporary, ct))
            {
                ConsultationRepository.TryParseProviderDateTime(callback.TransactionDateTime, out var verifiedPaid);
                row.Status = "SUCCEEDED";
                row.PaidAt = verifiedPaid.ToUniversalTime();
                row.PaymentLinkId ??= callback.PaymentLinkId;
                await CompleteServiceAsync(db, request, quote, now, row.OrderCode, ct);
                request.Revision++;
            }
            else
            {
                if (!other) row.Status = "RECONCILIATION_REQUIRED";
                request.Status = RentalSupplementStatus.Exception;
                request.Revision++;
                request.ReviewReason = "Giao dịch phí dịch vụ cần Admin đối soát.";

                await NotifyExceptionAsync(db, request, now, ct);
            }
        }
        else if (provider is not null && row.Status is "PENDING" or "CREATING" && row.ExpiresAt <= now)
            row.Status = "RECONCILIATION_REQUIRED";
        row.VerifiedAt = now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task ProcessDeadlinesAsync(IPayOsClient provider, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var due = await db.Set<RentalSupplementQuote>().AsNoTracking()
            .Where(x => x.ExpiresAt <= now && x.DeclinedAt == null && x.Hold.Status == RentalStockHoldStatus.Temporary)
            .OrderBy(x => x.Id).Take(20).ToArrayAsync(ct);
        foreach (var quote in due)
        {
            var pending = await ServiceAttempts(db, quote.Id).AsNoTracking()
                .SingleOrDefaultAsync(x => x.Status == "CREATING" || x.Status == "PENDING" || x.Status == "RECONCILIATION_REQUIRED", ct);
            if (pending is not null && provider.IsConfigured)
            {
                try
                {
                    var status = await PayOsService.VerifyRentalLinkAsync(provider, pending.OrderCode, pending.PaymentLinkId, pending.AmountVnd, cancel: true, ct);
                    await ApplyPaymentAsync(db, quote.Id, ElectronicRentalRepository.ProviderCallback(pending.OrderCode, status), status, now, ct);
                }
                catch (HttpRequestException) when (!ct.IsCancellationRequested)
                {
                    // Keep the hold until PayOS confirms the outcome.
                }
            }
            await ExpireAsync(quote.RequestId, ct);
            db.ChangeTracker.Clear();
        }

        var declines = await db.Set<RentalSupplementQuote>().AsNoTracking()
            .Where(x => x.DeclinedAt != null && x.Hold.Status == RentalStockHoldStatus.Temporary &&
                !db.Set<PayOsTransaction>().Any(p => p.RentalSupplementQuoteId == x.Id && p.Status == "SUCCEEDED"))
            .OrderBy(x => x.Id).Take(20).ToArrayAsync(ct);
        foreach (var quote in declines)
        {
            await ResolveDeclineAsync(quote.RequestId, quote.Id, provider, ct);
            db.ChangeTracker.Clear();
        }
    }

    private async Task ExpireAsync(int id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""SELECT "Id" FROM rental_supplements WHERE "Id" = {id} FOR UPDATE""", ct);
        var row = await db.Set<RentalSupplement>().Include(x => x.Quotes).SingleAsync(x => x.Id == id, ct);
        await db.Entry(row).ReloadAsync(ct);
        var quote = row.Quotes.MaxBy(x => x.Version);
        var now = clock.GetUtcNow();
        if (quote is null || quote.ExpiresAt > now || row.Status is not (RentalSupplementStatus.Quoted or RentalSupplementStatus.WaitingServicePayment))
            return;
        if (await ServiceAttempts(db, quote.Id).AnyAsync(x => x.ProviderCode == "00" || x.Status == "CREATING" ||
            x.Status == "PENDING" || x.Status == "RECONCILIATION_REQUIRED" || x.Status == "SUCCEEDED", ct)) return;
        var hold = await db.Set<RentalStockHold>().SingleAsync(x => x.Id == quote.HoldId, ct);
        if (hold.Status != RentalStockHoldStatus.Temporary) return;
        await RentalStock.LockTypesAsync(db, await db.Set<RentalStockHoldLine>().Where(x => x.HoldId == hold.Id)
            .Select(x => x.InventoryDeviceTypeId).ToArrayAsync(ct), ct);
        hold.Status = RentalStockHoldStatus.Released;
        hold.ReleasedAt = now;
        hold.ReleaseReason = "Hết hạn báo phí thuê bổ sung.";
        row.Status = RentalSupplementStatus.Returned;
        row.ReviewReason = "Báo phí đã hết hạn. Bạn có thể gửi lại yêu cầu.";
        row.Revision++;
        AddWebNotice(db, row.OwnerId, "Báo phí thuê bổ sung đã hết hạn", $"Yêu cầu #{row.Id}: {row.ReviewReason}", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static PayOsTransactionView PaymentView(PayOsTransaction row, DateTimeOffset now) =>
        new(row.OrderCode, row.PaymentLinkId, row.AmountVnd, PayOsService.DisplayStatus(row, now), row.CheckoutUrl, row.QrCode,
            row.ExpiresAt, row.PaidAt, row.ProviderAmountVnd, row.ProviderCode, row.ProviderReference);
}
