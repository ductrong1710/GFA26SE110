using System.Security.Cryptography;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class RentalRenewalRepository
{
    public async Task CheckoutAsync(int user, int rental, int id, CancellationToken ct)
    {
        var actor = await AccessAsync(user, rental, ct);
        if (!provider.IsConfigured) throw new ConflictException("PayOS chưa được cấu hình.");
        PayOsTransaction payment;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var row = await LockRequestAsync(rental, id, ct);
            if (!actor.Admin && (row.OwnerId != user || row.Assisted)) throw AccessDeniedException.OutsideScope();
            var now = clock.GetUtcNow();
            if (row.Status != RentalRenewalStatus.PendingPayment || row.CancellationRequestedAt is not null ||
                row.DeadlineAt is not { } deadline || deadline <= now || !row.Assisted && row.OwnerConfirmedAt is null ||
                Hash(ReadQuote(row)) != row.QuoteHash)
                throw new ConflictException("Yêu cầu chưa đủ điều kiện tạo link.");
            var existing = await Payments(db, id).SingleOrDefaultAsync(ct);
            if (existing is { Status: "PENDING" } && existing.ExpiresAt > now) return;
            if (existing is not null) throw new ConflictException("Cần đối soát giao dịch gia hạn.");
            var term = await db.Set<ElectronicRentalZone>().Include(x => x.Rental).ThenInclude(x => x.RentalContract)
                .SingleAsync(x => x.Id == row.RentalZoneId, ct);
            await RequireTermAsync(db, term, ct);
            if (term.EndsAt != row.OldEndsAt || row.Assisted != (term.EndsAt <= now))
                throw new ConflictException("Kỳ thuê đã thay đổi.");
            if (row.Assisted) row.DeadlineAt = deadline = now.AddHours(24);
            payment = new PayOsTransaction
            {
                RentalRenewalId = id, PaymentType = PaymentType, CreatedBy = user, AmountVnd = row.AmountVnd,
                CreatedAt = now, ExpiresAt = deadline, OrderCode = now.ToUnixTimeMilliseconds() * 1000 + RandomNumberGenerator.GetInt32(1000),
                PublicStatusToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant()
            };
            db.Add(payment);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        PayOsLinkResult link;
        try
        {
            link = await provider.CreatePaymentLinkAsync(payment.OrderCode, payment.AmountVnd,
                $"GH{payment.OrderCode}", payment.PublicStatusToken!, payment.ExpiresAt, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            await MarkUncertainAsync(rental, id, ct);
            throw new ConflictException("Chưa xác minh được link PayOS. Hãy đối soát trước khi tiếp tục.");
        }
        await using var confirm = await db.Database.BeginTransactionAsync(ct);
        var current = await LockRequestAsync(rental, id, ct);
        await db.Entry(payment).ReloadAsync(ct);
        if (payment.Status != "CREATING") return;
        payment.PaymentLinkId = link.PaymentLinkId;
        if (link.ExpiresAt > payment.ExpiresAt || string.IsNullOrWhiteSpace(link.PaymentLinkId) ||
            !Uri.TryCreate(link.CheckoutUrl, UriKind.Absolute, out var checkout) || checkout.Scheme != Uri.UriSchemeHttps)
            Uncertain(current, payment, clock.GetUtcNow());
        else
        {
            payment.CheckoutUrl = link.CheckoutUrl;
            payment.QrCode = link.QrCode;
            payment.ExpiresAt = link.ExpiresAt ?? payment.ExpiresAt;
            payment.Status = "PENDING";
            await NotifyAsync(db, current, "Đã có link thanh toán gia hạn", clock.GetUtcNow(), owner: true, admins: false, ct);
        }
        await db.SaveChangesAsync(ct);
        await confirm.CommitAsync(ct);
    }

    private async Task MarkUncertainAsync(int rental, int id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockRequestAsync(rental, id, ct);
        var payment = await Payments(db, id).SingleOrDefaultAsync(ct);
        if (payment is null || row.Status is RentalRenewalStatus.Cancelled or RentalRenewalStatus.Completed or RentalRenewalStatus.PaymentException)
            return;
        await db.Entry(payment).ReloadAsync(ct);
        Uncertain(row, payment, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static void Uncertain(RentalRenewal row, PayOsTransaction payment, DateTimeOffset now)
    {
        row.Status = RentalRenewalStatus.PaymentReconciliation;
        row.Issue = "Chưa đủ bằng chứng xác nhận hoặc hủy giao dịch PayOS.";
        payment.Status = "RECONCILIATION_REQUIRED";
        payment.VerifiedAt = now;
    }

    public async Task ReconcileAsync(int user, int rental, int id, CancellationToken ct)
    {
        await AccessAsync(user, rental, ct);
        await ProcessPaymentAsync(rental, id, ct);
    }

    public async Task CancelAsync(int user, int rental, int id, CancellationToken ct)
    {
        var actor = await AccessAsync(user, rental, ct);
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var row = await LockRequestAsync(rental, id, ct);
            if (row.Assisted && !actor.Admin) throw AccessDeniedException.OutsideScope();
            if (row.Status == RentalRenewalStatus.Cancelled) return;
            if (row.Status is RentalRenewalStatus.Completed or RentalRenewalStatus.Rejected or RentalRenewalStatus.PaymentException)
                throw new ConflictException("Yêu cầu cần được xử lý theo trạng thái hiện tại.");
            row.CancellationRequestedAt ??= clock.GetUtcNow();
            if (!await Payments(db, id).AnyAsync(ct))
            {
                await CloseUnpaidAsync(row, clock.GetUtcNow(), ct);
                await tx.CommitAsync(ct);
                return;
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        await ProcessPaymentAsync(rental, id, ct);
    }

    private async Task ProcessPaymentAsync(int rental, int id, CancellationToken ct)
    {
        var row = await db.Set<RentalRenewal>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.ElectronicRentalId == rental && x.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy yêu cầu gia hạn.");
        if (row.Status is RentalRenewalStatus.Completed or RentalRenewalStatus.Rejected || row.ResolvedById is not null) return;
        var payment = await Payments(db, id).AsNoTracking().SingleOrDefaultAsync(ct);
        if (payment is null) return;
        var now = clock.GetUtcNow();
        PayOsProviderStatus proof;
        try
        {
            proof = await PayOsService.VerifyRentalLinkAsync(provider, payment.OrderCode, payment.PaymentLinkId,
                payment.AmountVnd, row.CancellationRequestedAt is not null || row.DeadlineAt <= now || payment.ExpiresAt <= now, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            await MarkUncertainAsync(rental, id, ct);
            return;
        }
        await ApplyProofAsync(db, id, payment.OrderCode, proof, clock.GetUtcNow(), ct);
    }

    private static bool VerifiedPayment(PayOsTransaction payment, PayOsProviderStatus proof, DateTimeOffset now,
        out DateTimeOffset paidAt) =>
        ConsultationRepository.TryParseProviderDateTime(proof.TransactionDateTime, out paidAt) &&
        proof.Status == "Paid" && proof.OrderCode == payment.OrderCode && proof.AmountVnd == payment.AmountVnd &&
        proof.AmountPaid == payment.AmountVnd && !string.IsNullOrWhiteSpace(proof.PaymentLinkId) &&
        (payment.PaymentLinkId is null || payment.PaymentLinkId == proof.PaymentLinkId) &&
        paidAt >= payment.CreatedAt.AddSeconds(-1) && paidAt <= now.AddMinutes(5);

    internal static async Task<bool> ApplyProofAsync(AppDbContext store, int id, long order, PayOsProviderStatus? proof,
        DateTimeOffset now, CancellationToken ct)
    {
        var target = await store.Set<RentalRenewal>().Where(x => x.Id == id)
            .Select(x => new { x.ElectronicRentalId, x.RentalZone.ZoneId }).SingleAsync(ct);
        await using var tx = await store.Database.BeginTransactionAsync(ct);
        await LockAsync(store, target.ElectronicRentalId, target.ZoneId, ct);
        var row = await store.Set<RentalRenewal>().SingleAsync(x => x.Id == id, ct);
        var payment = await Payments(store, id).SingleAsync(x => x.OrderCode == order, ct);
        await store.Entry(row).ReloadAsync(ct);
        await store.Entry(payment).ReloadAsync(ct);
        if (row.Status == RentalRenewalStatus.Completed || row.ResolvedById is not null ||
            row.Status == RentalRenewalStatus.PaymentException && payment.PaidAt is not null) return true;

        var previous = row.Status;
        if (proof is null)
        {
            if (row.Status is not (RentalRenewalStatus.Cancelled or RentalRenewalStatus.PaymentException))
                Uncertain(row, payment, now);
        }
        else if (VerifiedPayment(payment, proof, now, out var paidAt))
        {
            payment.PaidAt = paidAt;
            payment.ProviderCode = "00";
            payment.ProviderAmountVnd = proof.AmountPaid;
            payment.ProviderReference = proof.Reference;
            payment.ProviderPaymentLinkId = payment.PaymentLinkId = proof.PaymentLinkId;
            payment.ProviderTransactionDateTime = proof.TransactionDateTime;
            payment.VerifiedAt = now;
            payment.Status = "SUCCEEDED";
            var error = row.Status is RentalRenewalStatus.Cancelled or RentalRenewalStatus.PaymentException ||
                paidAt >= row.DeadlineAt || paidAt >= payment.ExpiresAt
                ? "Khoản thanh toán cần xử lý thủ công sau hạn hoặc sau ngoại lệ."
                : await TryCompleteAsync(store, row, target.ZoneId, payment, now, manual: false, ct);
            if (error is not null) RecordException(row, error);
        }
        else if (proof.Status == "Paid" || proof.AmountPaid > 0)
        {
            payment.ProviderAmountVnd = proof.AmountPaid;
            payment.ProviderPaymentLinkId = proof.PaymentLinkId;
            payment.ProviderReference = proof.Reference;
            payment.ProviderTransactionDateTime = proof.TransactionDateTime;
            payment.VerifiedAt = now;
            payment.Status = "RECONCILIATION_REQUIRED";
            RecordException(row, "Thanh toán khác đơn, thiếu tiền hoặc thiếu bằng chứng hợp lệ.");
        }
        else if (row.Status != RentalRenewalStatus.PaymentException &&
            PayOsService.IsInactiveUnpaid(proof, order, payment.PaymentLinkId, payment.AmountVnd) &&
            (row.CancellationRequestedAt is not null || row.DeadlineAt <= now || payment.ExpiresAt <= now))
        {
            payment.Status = "EXPIRED";
            payment.VerifiedAt = now;
            row.Status = RentalRenewalStatus.Cancelled;
            row.Issue = "PayOS xác nhận chưa thanh toán.";
            row.ClosedAt ??= now;
        }
        else if (row.Status is not (RentalRenewalStatus.Cancelled or RentalRenewalStatus.PaymentException))
        {
            var knownLink = !string.IsNullOrWhiteSpace(payment.CheckoutUrl) && proof.PaymentLinkId == payment.PaymentLinkId;
            var recoveredLink = payment.PaymentLinkId is null && !string.IsNullOrWhiteSpace(proof.PaymentLinkId) &&
                Uri.TryCreate(proof.CheckoutUrl, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps;
            if (proof is { Status: "Pending", AmountPaid: 0 } && proof.OrderCode == order &&
                proof.AmountVnd == payment.AmountVnd && (knownLink || recoveredLink) &&
                row.CancellationRequestedAt is null && row.DeadlineAt > now && payment.ExpiresAt > now)
            {
                row.Status = RentalRenewalStatus.PendingPayment;
                row.Issue = null;
                if (recoveredLink)
                {
                    payment.PaymentLinkId = proof.PaymentLinkId;
                    payment.CheckoutUrl = proof.CheckoutUrl!;
                    await NotifyAsync(store, row, "Đã có link thanh toán gia hạn", now, owner: true, admins: false, ct);
                }
                payment.Status = "PENDING";
                payment.VerifiedAt = now;
            }
            else Uncertain(row, payment, now);
        }
        if (row.Status != previous && row.Status is RentalRenewalStatus.Completed or RentalRenewalStatus.Cancelled or RentalRenewalStatus.PaymentException)
            await NotifyAsync(store, row, row.Status switch
            {
                RentalRenewalStatus.Completed => "Đã gia hạn Zone",
                RentalRenewalStatus.Cancelled => "Đã đóng yêu cầu gia hạn",
                _ => "Thanh toán gia hạn cần Admin xử lý"
            }, now, owner: true, admins: true, ct);
        await store.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private static void RecordException(RentalRenewal row, string reason)
    {
        row.Status = RentalRenewalStatus.PaymentException;
        row.Issue = reason;
    }

    private async Task CloseUnpaidAsync(RentalRenewal row, DateTimeOffset now, CancellationToken ct)
    {
        row.Status = RentalRenewalStatus.Cancelled;
        row.ClosedAt = now;
        row.Issue = "Đã đóng yêu cầu chưa phát sinh giao dịch.";
        await NotifyAsync(db, row, "Đã đóng yêu cầu gia hạn", now, owner: true, admins: true, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task ResolveAsync(int user, int rental, int id, ResolutionInput input, CancellationToken ct)
    {
        if (!(await AccessAsync(user, rental, ct)).Admin) throw AccessDeniedException.OutsideScope();
        if (input.Reason?.Trim() is not { Length: > 0 and <= 2000 } reason)
            throw new ValidationException("Nhập lý do xử lý ngoại lệ.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockRequestAsync(rental, id, ct);
        if (row.ResolvedById is not null) return;
        if (row.Status != RentalRenewalStatus.PaymentException)
            throw new ConflictException("Yêu cầu không ở trạng thái ngoại lệ thanh toán.");
        var payment = await Payments(db, id).SingleAsync(ct);
        var zone = await db.Set<ElectronicRentalZone>().Where(x => x.Id == row.RentalZoneId).Select(x => x.ZoneId).SingleAsync(ct);
        var now = clock.GetUtcNow();
        row.ResolvedById = user;
        row.ResolutionNote = reason;
        if (input.Complete)
        {
            var shared = ReadQuote(row).FarmMonthlyVnd > 0;
            if (await OpenRequests(db).AnyAsync(x => x.Id != id && (x.RentalZoneId == row.RentalZoneId ||
                shared && x.ElectronicRentalId == rental && x.Status != RentalRenewalStatus.PaymentException), ct))
                throw new ConflictException("Còn yêu cầu gia hạn khác cần xử lý.");
            if (payment.Status != "SUCCEEDED" || payment.PaidAt is null || payment.VerifiedAt is null)
                throw new ConflictException("Cần khoản thanh toán đúng và đủ đã xác minh.");
            var error = await TryCompleteAsync(db, row, zone, payment, now, manual: true, ct);
            if (error is not null) throw new ConflictException(error);
        }
        else
        {
            row.Status = RentalRenewalStatus.Cancelled;
            row.ClosedAt = now;
        }
        await NotifyAsync(db, row, input.Complete ? "Admin đã xác nhận gia hạn" : "Admin đã đóng ngoại lệ gia hạn",
            now, owner: true, admins: true, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
