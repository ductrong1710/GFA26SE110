using System.Security.Cryptography;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ElectronicRentalRepository
{
    private static IQueryable<PayOsTransaction> BalanceAttempts(AppDbContext database, int id) =>
        database.Set<PayOsTransaction>().Where(x => x.ElectronicRentalId == id && x.PaymentType == "RENTAL_BALANCE");

    public async Task<IReadOnlyList<PayOsTransactionView>> PaymentsAsync(int user, int id, CancellationToken ct)
    {
        var rental = await AccessAsync(await ActorAsync(user, ct), id, false, ct);
        var rows = await BalanceAttempts(db, rental.Id).AsNoTracking().OrderByDescending(x => x.Id).ToArrayAsync(ct);
        return rows.Select(x => PaymentView(x, clock.GetUtcNow())).ToArray();
    }

    public async Task<PayOsTransactionView> CheckoutAsync(int user, int id, IPayOsClient provider, CancellationToken ct)
    {
        var actor = await ActorAsync(user, ct);
        if (actor.Admin) throw AccessDeniedException.OutsideScope();
        PayOsTransaction attempt;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            var rental = await AccessAsync(actor, id, true, ct);
            await ValidateDepositAsync(rental, ct);
            await RequireAcceptedAsync(db, rental, ct);
            if (rental.ActivatedAt.HasValue || rental.BalanceVerifiedAt.HasValue || rental.BalanceVnd <= 0)
                throw new ConflictException("Hợp đồng không còn khoản tiền thuê phải thanh toán.");
            if (await BalanceAttempts(db, id).AnyAsync(x => x.Status != "SUCCEEDED" && x.ProviderCode == "00", ct))
                throw new ConflictException("PayOS đã ghi nhận khoản thu cần đối soát. Chưa thể tạo link mới.");
            var current = await BalanceAttempts(db, id)
                .SingleOrDefaultAsync(x => x.Status == "CREATING" || x.Status == "PENDING" ||
                    x.Status == "RECONCILIATION_REQUIRED" || x.Status == "SUCCEEDED", ct);
            var now = clock.GetUtcNow();
            if (current is { Status: "PENDING" } && current.ExpiresAt > now)
                return PaymentView(current, now);
            if (current is not null)
                throw new ConflictException("Cần kiểm tra trạng thái giao dịch hiện tại trước khi tạo link mới.");
            if (!provider.IsConfigured) throw new ConflictException("PayOS chưa được cấu hình.");
            attempt = new PayOsTransaction
            {
                ElectronicRentalId = id, PaymentType = "RENTAL_BALANCE", AmountVnd = rental.BalanceVnd,
                OrderCode = now.ToUnixTimeMilliseconds() * 1000 + RandomNumberGenerator.GetInt32(1000),
                PublicStatusToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(),
                CreatedBy = user, CreatedAt = now, ExpiresAt = now.AddHours(48)
            };
            db.Add(attempt);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        try
        {
            var link = await provider.CreatePaymentLinkAsync(attempt.OrderCode, attempt.AmountVnd,
                $"THUE-{attempt.OrderCode}", attempt.PublicStatusToken!, attempt.ExpiresAt, ct);
            if (link.ExpiresAt > attempt.ExpiresAt || string.IsNullOrWhiteSpace(link.PaymentLinkId) ||
                !Uri.TryCreate(link.CheckoutUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                throw new ConflictException("Link PayOS cần được đối soát.");
            await BalanceAttempts(db, id).Where(x => x.Id == attempt.Id && x.Status == "CREATING")
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "PENDING").SetProperty(x => x.PaymentLinkId, link.PaymentLinkId)
                    .SetProperty(x => x.CheckoutUrl, link.CheckoutUrl).SetProperty(x => x.QrCode, link.QrCode)
                    .SetProperty(x => x.ExpiresAt, link.ExpiresAt ?? attempt.ExpiresAt), ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            await BalanceAttempts(db, id).Where(x => x.Id == attempt.Id && x.Status == "CREATING")
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "RECONCILIATION_REQUIRED"), ct);
            throw new ConflictException("Chưa xác minh được link PayOS. Cần đối soát giao dịch trước khi tạo lại.");
        }
        await db.Entry(attempt).ReloadAsync(ct);
        return PaymentView(attempt, clock.GetUtcNow());
    }

    public async Task<PayOsTransactionView> ReconcileAsync(int user, int id, long orderCode, IPayOsClient provider, CancellationToken ct)
    {
        var rental = await AccessAsync(await ActorAsync(user, ct), id, false, ct);
        var attempt = await BalanceAttempts(db, rental.Id).AsNoTracking().SingleOrDefaultAsync(x => x.OrderCode == orderCode, ct)
            ?? throw new NotFoundException("Không tìm thấy giao dịch của hợp đồng.");
        if (attempt.Status != "SUCCEEDED")
        {
            var status = await provider.GetPaymentStatusAsync(orderCode, ct);
            await ApplyBalancePaymentAsync(db, id, ProviderCallback(orderCode, status), status, clock.GetUtcNow(), ct);
        }
        else
            await TryActivateAsync(db, id, clock.GetUtcNow(), ct);
        return PaymentView(await BalanceAttempts(db, id).AsNoTracking().SingleAsync(x => x.Id == attempt.Id, ct), clock.GetUtcNow());
    }

    internal static PayOsVerifiedWebhook ProviderCallback(long orderCode, PayOsProviderStatus status) =>
        new(status.Status == "Paid", status.Status == "Paid" ? "00" : status.Status, orderCode,
            status.AmountPaid, status.PaymentLinkId, status.Reference, status.TransactionDateTime);

    public async Task ProcessDeadlinesAsync(IPayOsClient provider, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var due = await db.Set<PayOsTransaction>().AsNoTracking()
            .Where(x => x.ElectronicRentalId != null && x.Status != "SUCCEEDED" && x.ExpiresAt <= now && x.RentalReminderAt == null)
            .OrderBy(x => x.Id).Take(20).ToArrayAsync(ct);
        foreach (var attempt in due)
        {
            if (provider.IsConfigured && attempt.Status is "PENDING" or "CREATING" or "RECONCILIATION_REQUIRED")
            {
                try
                {
                    var status = await provider.GetPaymentStatusAsync(attempt.OrderCode, ct);
                    await ApplyBalancePaymentAsync(db, attempt.ElectronicRentalId!.Value,
                        ProviderCallback(attempt.OrderCode, status), status, now, ct);
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    // A provider error does not authorize another checkout.
                }
            }
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var claimed = await db.Set<PayOsTransaction>().Where(x => x.Id == attempt.Id && x.Status != "SUCCEEDED" && x.RentalReminderAt == null)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.RentalReminderAt, now), ct);
            if (claimed == 0) continue;
            foreach (var adminId in await WorkflowNotifications.RecipientsForRoleAsync(db, RoleNames.FarmAdministrator, ct))
                db.Notifications.Add(new Notification { UserId = adminId, Channel = NotificationChannel.WEB, Status = NotificationStatus.UNREAD,
                    Subject = "Theo dõi thanh toán tiền thuê", Message = $"HĐ-{attempt.ElectronicRentalId}: giao dịch #{attempt.OrderCode} đã đến hạn và chưa xác minh thanh toán.", CreatedAt = now });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
    }

    internal static async Task<bool> ApplyBalancePaymentAsync(AppDbContext db, int id, PayOsVerifiedWebhook callback,
        PayOsProviderStatus? provider, DateTimeOffset now, CancellationToken ct)
    {
        var activate = false;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM electronic_rentals WHERE id = {id} FOR UPDATE", ct);
            var rental = await db.Set<ElectronicRental>().SingleAsync(x => x.Id == id, ct);
            var row = await BalanceAttempts(db, id).SingleAsync(x => x.OrderCode == callback.OrderCode, ct);
            await db.Entry(row).ReloadAsync(ct);
            if (row.Status == "SUCCEEDED") activate = true;
            else
            {
                var identity = provider is not null && provider.OrderCode == row.OrderCode && provider.AmountVnd == row.AmountVnd &&
                    (row.PaymentLinkId is null || provider.PaymentLinkId == row.PaymentLinkId);
                if (provider is not null && PayOsService.IsInactiveUnpaid(provider, row.OrderCode, row.PaymentLinkId, row.AmountVnd))
                {
                    if (row.ProviderCode != "00")
                        row.Status = provider.Status == "Expired" ? "EXPIRED" : "FAILED";
                }
                else if (identity && provider is { Status: "Pending", AmountPaid: 0 } && row.ExpiresAt > now
                    && !string.IsNullOrWhiteSpace(provider.PaymentLinkId))
                {
                    row.PaymentLinkId ??= provider.PaymentLinkId;
                    row.CheckoutUrl = string.IsNullOrWhiteSpace(row.CheckoutUrl) ? provider.CheckoutUrl ?? "" : row.CheckoutUrl;
                    if (row.ProviderCode != "00") row.Status = "PENDING";
                }
                else if (callback.Success && callback.Code == "00")
                {
                    row.ProviderCode = callback.Code;
                    row.ProviderReference = callback.Reference;
                    row.ProviderAmountVnd = callback.Amount;
                    row.ProviderPaymentLinkId = callback.PaymentLinkId;
                    row.ProviderTransactionDateTime = callback.TransactionDateTime;
                    var matches = callback.Amount == row.AmountVnd && callback.Amount == rental.BalanceVnd &&
                        !string.IsNullOrWhiteSpace(callback.PaymentLinkId) &&
                        (row.PaymentLinkId == callback.PaymentLinkId || row.PaymentLinkId is null && identity) &&
                        (provider is null || identity && provider.Status == "Paid" && provider.AmountPaid == row.AmountVnd) &&
                        ConsultationRepository.TryParseProviderDateTime(callback.TransactionDateTime, out var paidAt) &&
                        paidAt >= row.CreatedAt.AddMinutes(-2) && paidAt <= now.AddMinutes(5);
                    var other = await BalanceAttempts(db, id).AnyAsync(x => x.Id != row.Id &&
                        (x.Status == "CREATING" || x.Status == "PENDING" || x.Status == "RECONCILIATION_REQUIRED" || x.Status == "SUCCEEDED"), ct);
                    if (matches && !other)
                    {
                        ConsultationRepository.TryParseProviderDateTime(callback.TransactionDateTime, out var paid);
                        row.PaidAt = paid.ToUniversalTime();
                        row.PaymentLinkId ??= callback.PaymentLinkId;
                        row.Status = "SUCCEEDED";
                        rental.BalanceVerifiedAt = now;
                        activate = true;
                    }
                    else if (!other) row.Status = "RECONCILIATION_REQUIRED";
                }
                else if (provider is not null && row.Status is "CREATING" or "PENDING")
                    row.Status = "RECONCILIATION_REQUIRED";
                row.VerifiedAt = now;
                await db.SaveChangesAsync(ct);
            }
            await transaction.CommitAsync(ct);
        }
        if (activate) await TryActivateAsync(db, id, now, ct);
        return true;
    }

    private static PayOsTransactionView PaymentView(PayOsTransaction row, DateTimeOffset now) =>
        new(row.OrderCode, row.PaymentLinkId, row.AmountVnd,
            row.Status != "SUCCEEDED" && row.ProviderCode == "00" || row.Status == "PENDING" && row.ExpiresAt <= now
                ? "RECONCILIATION_REQUIRED" : row.Status,
            row.CheckoutUrl, row.QrCode, row.ExpiresAt, row.PaidAt, row.ProviderAmountVnd, row.ProviderCode, row.ProviderReference);
}
