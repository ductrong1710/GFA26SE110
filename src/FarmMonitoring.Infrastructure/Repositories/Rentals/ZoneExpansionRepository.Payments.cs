using System.Security.Cryptography;
using System.Text;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ZoneExpansionRepository
{
    internal const string PaymentType = "ZONE_EXPANSION_RENT";

    private static IQueryable<PayOsTransaction> Attempts(AppDbContext store, int id) =>
        from payment in store.Set<PayOsTransaction>()
        join q in store.Set<RentalZoneExpansionQuote>() on payment.ZoneExpansionQuoteId equals (int?)q.Id
        where q.ExpansionId == id && payment.PaymentType == PaymentType
        select payment;

    private static IQueryable<PayOsTransaction> Unresolved(IQueryable<PayOsTransaction> rows) =>
        rows.Where(x => x.Status == "CREATING" || x.Status == "PENDING" || x.Status == "RECONCILIATION_REQUIRED" ||
            x.Status == "SUCCEEDED" || x.ProviderCode == "00");

    public async Task QuoteFinalAsync(int id, int actor, CancellationToken ct)
    {
        await AccessAsync(id, actor, true, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockAsync(db, id, ct);
        var now = clock.GetUtcNow();
        var contract = RequireContract(row, now);
        if (row.Status is not (ZoneExpansionStatus.FinalQuote or ZoneExpansionStatus.AwaitingPayment))
            throw new ConflictException("Yêu cầu chưa đủ điều kiện lập báo giá chính thức.");
        var accepted = await RequireAcceptedAsync(db, row, ct);
        var today = SupplementRent.VietnamDate(now);
        var latest = await LatestAsync(db, id, ZoneExpansionQuoteKind.Final, ct);
        if (latest is not null && latest.AcceptanceId == accepted.Id && latest.RentDate == today && latest.ExpiresAt > now &&
            ReadQuote(latest).CropFlex is null && !await QuoteTermsNeedReviewAsync(latest, ct))
        {
            await tx.CommitAsync(ct);
            return;
        }
        if (await Unresolved(Attempts(db, id)).AnyAsync(ct))
            throw new ConflictException("Cần đối soát giao dịch cũ trước khi lập báo giá mới.");
        var estimate = await LatestAsync(db, id, ZoneExpansionQuoteKind.Estimate, ct)
            ?? throw new ConflictException("Thiếu báo giá dự kiến.");
        var termsVersionId = estimate.TermsVersionId;
        if (await QuoteTermsNeedReviewAsync(estimate, ct))
        {
            var terms = await db.Set<RentalTermsVersion>().AsNoTracking().OrderByDescending(x => x.Id).FirstAsync(ct);
            if (RentalTermsContent.RequiresReview(terms.Terms)) throw new ConflictException(RentalTermsContent.ReviewMessage);
            termsVersionId = terms.Id;
        }
        var prior = ReadQuote(estimate);
        var term = ZoneExpansionTerm.Calculate(today, SupplementRent.VietnamDate(contract.EndAt), row.RequestedMonths, row.RequestedDays,
            prior.Devices.Sum(x => x.Snapshot.MonthlyRentVnd!.Value * x.Snapshot.Quantity));
        var priced = prior with { Term = term, CropFlex = null };
        var endOfDay = new DateTimeOffset(today.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7)).ToUniversalTime();
        var expires = endOfDay < contract.EndAt ? endOfDay : contract.EndAt;
        var json = System.Text.Json.JsonSerializer.Serialize(priced, Json);
        db.Add(new RentalZoneExpansionQuote
        {
            ExpansionId = id, Kind = ZoneExpansionQuoteKind.Final, Version = (latest?.Version ?? 0) + 1, ProposalId = estimate.ProposalId,
            AcceptanceId = accepted.Id, TermsVersionId = termsVersionId, RentDate = today, ExpiresAt = expires,
            AmountVnd = term.Price.AmountVnd, SnapshotJson = json, Sha256 = Hash(json)
        });
        row.Status = ZoneExpansionStatus.FinalQuote;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task<bool> QuoteTermsNeedReviewAsync(RentalZoneExpansionQuote quote, CancellationToken ct) =>
        RentalTermsContent.RequiresReview(await db.Set<RentalTermsVersion>().Where(x => x.Id == quote.TermsVersionId)
            .Select(x => x.Terms).SingleAsync(ct));

    private static object PaymentView(PayOsTransaction row, DateTimeOffset now) => new
    {
        orderCode = row.OrderCode.ToString(System.Globalization.CultureInfo.InvariantCulture), row.PaymentType,
        row.AmountVnd, status = PayOsService.DisplayStatus(row, now), row.CheckoutUrl, row.QrCode, row.ExpiresAt,
        row.PaidAt, row.VerifiedAt
    };

    public async Task<object[]> PaymentsAsync(int id, int actor, CancellationToken ct)
    {
        await AccessAsync(id, actor, false, ct);
        var rows = await Attempts(db, id).AsNoTracking().OrderByDescending(x => x.Id).ToArrayAsync(ct);
        return rows.Select(x => PaymentView(x, clock.GetUtcNow())).ToArray();
    }

    public async Task<object> CheckoutAsync(int id, int actor, CancellationToken ct)
    {
        await AccessAsync(id, actor, true, ct);
        if (!provider.IsConfigured) throw new ConflictException("PayOS chưa được cấu hình.");
        var now = clock.GetUtcNow();
        PayOsTransaction attempt;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var row = await LockAsync(db, id, ct);
            RequireContract(row, now);
            var quote = await LatestAsync(db, id, ZoneExpansionQuoteKind.Final, ct);
            var accepted = await RequireAcceptedAsync(db, row, ct);
            if (row.Status != ZoneExpansionStatus.AwaitingPayment || quote?.AcceptedById != actor ||
                quote.AcceptanceId != accepted.Id || quote.ExpiresAt <= now || quote.RentDate != SupplementRent.VietnamDate(now) ||
                quote.AmountVnd <= 0)
                throw new ConflictException("Xác nhận báo giá chính thức còn hiệu lực trước khi thanh toán.");
            var current = await Unresolved(Attempts(db, id)).OrderBy(x => x.Id).Take(2).ToArrayAsync(ct);
            if (current is [{ Status: "PENDING" } active] && active.ZoneExpansionQuoteId == quote.Id && active.ExpiresAt > now)
            {
                await tx.CommitAsync(ct);
                return PaymentView(active, now);
            }
            if (current.Length != 0) throw new ConflictException("Cần đối soát giao dịch đang tồn tại.");
            if (ReadQuote(quote).CropFlex is not null)
                throw new ConflictException("CropFlex đã ngừng bán. Hãy lập và xác nhận lại báo giá chỉ gồm tiền thuê Zone.");
            if (await QuoteTermsNeedReviewAsync(quote, ct))
                throw new ConflictException("Hãy lập và xác nhận lại báo giá Zone với điều khoản đã cập nhật.");
            attempt = new PayOsTransaction
            {
                ZoneExpansionQuoteId = quote.Id, PaymentType = PaymentType, AmountVnd = quote.AmountVnd, CreatedBy = actor,
                OrderCode = now.ToUnixTimeMilliseconds() * 1000 + RandomNumberGenerator.GetInt32(1000),
                PublicStatusToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(),
                CreatedAt = now, ExpiresAt = quote.ExpiresAt, Status = "CREATING"
            };
            db.Add(attempt);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        try
        {
            var link = await provider.CreatePaymentLinkAsync(attempt.OrderCode, attempt.AmountVnd, $"ZONE-{attempt.OrderCode}",
                attempt.PublicStatusToken!, attempt.ExpiresAt, ct);
            await db.Set<PayOsTransaction>().Where(x => x.Id == attempt.Id && x.Status == "CREATING")
                .ExecuteUpdateAsync(x => x.SetProperty(r => r.PaymentLinkId, link.PaymentLinkId).SetProperty(r => r.CheckoutUrl, link.CheckoutUrl)
                    .SetProperty(r => r.QrCode, link.QrCode)
                    .SetProperty(r => r.ExpiresAt, link.ExpiresAt.HasValue && link.ExpiresAt.Value < attempt.ExpiresAt ? link.ExpiresAt.Value : attempt.ExpiresAt)
                    .SetProperty(r => r.Status, link.ExpiresAt > attempt.ExpiresAt ? "RECONCILIATION_REQUIRED" : "PENDING"), ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            await db.Set<PayOsTransaction>().Where(x => x.Id == attempt.Id && x.Status == "CREATING")
                .ExecuteUpdateAsync(x => x.SetProperty(r => r.Status, "RECONCILIATION_REQUIRED"), ct);
            throw new ConflictException("Chưa xác minh được link PayOS. Cần đối soát trước khi tạo lại.");
        }
        await db.Entry(attempt).ReloadAsync(ct);
        return PaymentView(attempt, clock.GetUtcNow());
    }

    public async Task ReconcileAsync(int id, long order, int actor, CancellationToken ct)
    {
        var expansion = await AccessAsync(id, actor, false, ct);
        if (expansion.Consultation.OwnerId != actor && !(await RolesAsync(actor, ct)).Contains(RoleNames.FarmAdministrator))
            throw AccessDeniedException.OutsideScope();
        var payment = await Attempts(db, id).AsNoTracking().SingleOrDefaultAsync(x => x.OrderCode == order, ct)
            ?? throw new NotFoundException("Không tìm thấy giao dịch của Zone mới.");
        if (payment.Status == "SUCCEEDED") return;
        var now = clock.GetUtcNow();
        var result = await PayOsService.VerifyRentalLinkAsync(provider, order, payment.PaymentLinkId, payment.AmountVnd,
            cancel: payment.ExpiresAt <= now, ct);
        await ApplyPaymentAsync(db, payment.ZoneExpansionQuoteId!.Value, ElectronicRentalRepository.ProviderCallback(order, result), result, now, ct);
    }

    internal static async Task<bool> ApplyPaymentAsync(AppDbContext store, int quoteId, PayOsVerifiedWebhook callback,
        PayOsProviderStatus? providerStatus, DateTimeOffset now, CancellationToken ct)
    {
        var id = await store.Set<RentalZoneExpansionQuote>().Where(x => x.Id == quoteId).Select(x => x.ExpansionId).SingleAsync(ct);
        var activate = false;
        await using (var tx = await store.Database.BeginTransactionAsync(ct))
        {
            var row = await LockAsync(store, id, ct);
            var quote = await store.Set<RentalZoneExpansionQuote>().SingleAsync(q => q.Id == quoteId, ct);
            var payment = await Attempts(store, id).SingleAsync(x => x.OrderCode == callback.OrderCode, ct);
            if (providerStatus is null && payment.WebhookReceivedAt is null) payment.WebhookReceivedAt = now;
            if (payment.Status == "SUCCEEDED")
            {
                activate = row.Status == ZoneExpansionStatus.Paid;
            }
            else if (providerStatus is not null && PayOsService.IsInactiveUnpaid(providerStatus, payment.OrderCode, payment.PaymentLinkId, payment.AmountVnd)
                && payment.ProviderCode != "00")
            {
                payment.Status = "FAILED";
                payment.VerifiedAt = now;
            }
            else if (callback.Success && callback.Code == "00")
            {
                payment.ProviderCode = callback.Code;
                payment.ProviderAmountVnd = callback.Amount;
                payment.ProviderReference = callback.Reference;
                payment.ProviderPaymentLinkId = callback.PaymentLinkId;
                payment.ProviderTransactionDateTime = callback.TransactionDateTime;
                payment.VerifiedAt = now;
                var identity = providerStatus is not null && providerStatus.Status == "Paid" && providerStatus.OrderCode == payment.OrderCode &&
                    providerStatus.AmountVnd == payment.AmountVnd && providerStatus.AmountPaid == callback.Amount &&
                    providerStatus.PaymentLinkId == callback.PaymentLinkId;
                var hasTime = ConsultationRepository.TryParseProviderDateTime(callback.TransactionDateTime, out var paid);
                var verified = payment.ZoneExpansionQuoteId == quoteId && hasTime && paid >= payment.CreatedAt.AddMinutes(-2) && paid <= now.AddMinutes(5) &&
                    quote.AcceptedAt != null && quote.AmountVnd == payment.AmountVnd && callback.Amount == payment.AmountVnd &&
                    !string.IsNullOrWhiteSpace(callback.PaymentLinkId) &&
                    (payment.PaymentLinkId == callback.PaymentLinkId || payment.PaymentLinkId is null && (identity || providerStatus is null)) &&
                    (providerStatus is null || identity);
                if (verified)
                {
                    payment.Status = "SUCCEEDED";
                    payment.PaidAt = paid.ToUniversalTime();
                    payment.PaymentLinkId ??= callback.PaymentLinkId;
                }
                else payment.Status = "RECONCILIATION_REQUIRED";
                var latest = await LatestAsync(store, id, ZoneExpansionQuoteKind.Final, ct);
                activate = verified && row.Status == ZoneExpansionStatus.AwaitingPayment && latest?.Id == quoteId &&
                    quote.AcceptanceId == row.AcceptanceId && paid <= payment.ExpiresAt && now < quote.ExpiresAt &&
                    quote.RentDate == SupplementRent.VietnamDate(now) &&
                    row.Rental.RentalContract is { Status: RentalStatus.ACTIVE } contract && contract.EndAt > now &&
                    !await Unresolved(Attempts(store, id)).AnyAsync(x => x.Id != payment.Id, ct);
                if (row.Status != ZoneExpansionStatus.Activated)
                {
                    row.Status = activate ? ZoneExpansionStatus.Paid : ZoneExpansionStatus.Exception;
                    row.Note = activate ? null : verified && paid <= payment.ExpiresAt && now >= quote.ExpiresAt
                        ? "PayOS ghi nhận thanh toán đúng hạn. Xác minh đến sau khi báo giá hết hiệu lực; cần Admin đối soát."
                        : "Giao dịch cần đối soát do thời điểm, báo giá hoặc điều kiện thuê không còn phù hợp.";
                    if (!activate) await NotifyAdminAsync(store, row, now, ct);
                }
            }
            await store.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        if (activate)
        {
            store.ChangeTracker.Clear();
            await TryActivateAsync(store, id, now, ct);
        }
        return true;
    }

    public async Task RetryAsync(int id, int actor, CancellationToken ct)
    {
        await AccessAsync(id, actor, false, ct);
        if (!(await RolesAsync(actor, ct)).Contains(RoleNames.FarmAdministrator)) throw AccessDeniedException.OutsideScope();
        if (!await TryActivateAsync(db, id, clock.GetUtcNow(), ct))
            throw new ConflictException("Chưa thể kích hoạt. Cần kiểm tra giao dịch và điều kiện thuê.");
    }

    public async Task<byte[]> AppendixAsync(int id, int version, int actor, CancellationToken ct)
    {
        await AccessAsync(id, actor, false, ct);
        return await db.Set<RentalZoneExpansionQuote>().Where(q => q.ExpansionId == id &&
            q.Kind == ZoneExpansionQuoteKind.Final && q.Version == version && q.PublishedAt != null)
            .Select(q => q.AppendixPdf).SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Phụ lục chưa được phát hành.");
    }
}
