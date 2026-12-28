using System.Security.Cryptography;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.BackgroundJobs;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ElectronicRentalRepository
{
    private static IQueryable<PayOsTransaction> BalanceAttempts(AppDbContext database, int id) =>
        database.Set<PayOsTransaction>().Where(x => x.ElectronicRentalId == id && x.PaymentType == "RENTAL_BALANCE");

    public async Task<IReadOnlyList<PayOsTransactionView>> PaymentsAsync(int user, int id, CancellationToken ct)
    {
        var actor = await ActorAsync(user, ct);
        if (!await Scope(actor).AnyAsync(x => x.Id == id, ct)) throw new NotFoundException("Không tìm thấy hợp đồng.");
        var rows = await BalanceAttempts(db, id).AsNoTracking().OrderByDescending(x => x.Id).ToArrayAsync(ct);
        return rows.Select(x => PaymentView(x, clock.GetUtcNow())).ToArray();
    }

    public Task<PayOsTransactionView> CheckoutAsync(int user, int id, IPayOsClient provider, CancellationToken ct) =>
        CheckoutBalanceAsync(user, id, provider, automatic: false, ct);

    internal async Task TryCheckoutAfterAcceptanceAsync(int owner, int id, IPayOsClient provider, CancellationToken ct)
    {
        // The rental balance is issued on acceptance, independently of manual deposit checkout.
        try { await CheckoutBalanceAsync(owner, id, provider, automatic: true, ct); }
        catch (Exception ex) when (ex is ConflictException or BusinessRuleException)
        {
            // The signed acceptance has already been committed.
        }
    }

    private async Task<PayOsTransactionView> CheckoutBalanceAsync(int user, int id, IPayOsClient provider,
        bool automatic, CancellationToken ct)
    {
        var actor = await ActorAsync(user, ct);
        if (actor.Admin == automatic) throw AccessDeniedException.OutsideScope();
        if (!automatic)
        {
            var attempts = BalanceAttempts(db, id);
            var access = await Scope(actor).Where(x => x.Id == id).Select(x => new
            {
                Previous = attempts.OrderByDescending(t => t.Id)
                    .Select(t => new { t.Status, t.OrderCode }).FirstOrDefault()
            }).SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy hợp đồng.");
            var previous = access.Previous;
            if (previous is not null && previous.Status != "SUCCEEDED" && provider.IsConfigured)
                await ReconcileAsync(user, id, previous.OrderCode, provider, ct);
        }
        PayOsTransaction attempt;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM electronic_rentals WHERE id = {id} FOR UPDATE", ct);
            var signoff = await WithSignature(Scope(actor).Where(x => x.Id == id)
                .Include(x => x.Request).Include(x => x.Proposal)).SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("Không tìm thấy hợp đồng.");
            var rental = signoff.Rental;
            await db.Entry(rental).ReloadAsync(ct);
            await ValidateDepositAsync(rental, ct);
            var accepted = await RequireAcceptedAsync(db, signoff, ct);
            if (InstallationFieldRepository.HasSampleBasis(accepted.Report.FieldSnapshotJson) &&
                !environment.AllowsSampleJob(settings, accepted.JobId, payment: true,
                    inventory: InstallationFieldRepository.HasInventorySampleBasis(accepted.Report.FieldSnapshotJson)))
                throw new ConflictException("Chưa bật thanh toán cho báo cáo mẫu của công việc này.");
            if (rental.CancellationJson is not null || rental.ActivatedAt.HasValue || rental.BalanceVerifiedAt.HasValue || rental.BalanceVnd <= 0)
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
            var hasAttempts = await BalanceAttempts(db, id).AnyAsync(ct);
            if (automatic == (hasAttempts || rental.BalanceConfigurationFailedAt != null))
                throw new ConflictException("Lượt tạo link này không phù hợp với trạng thái khoản thanh toán.");
            if (!provider.IsConfigured)
            {
                if (rental.BalanceConfigurationFailedAt == null)
                {
                    rental.BalanceConfigurationFailedAt = now;
                    await NotifyBalanceAdminsAsync(db, "Chưa tạo được link thanh toán tiền thuê",
                        $"HĐ-{id} · /app/rental-contracts/electronic/{id}", now, ct);
                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                }
                throw new ConflictException("Chưa thể tạo link thanh toán tiền thuê.");
            }
            rental.BalanceConfigurationFailedAt = null;
            attempt = new PayOsTransaction
            {
                ElectronicRentalId = id, PaymentType = "RENTAL_BALANCE", AmountVnd = rental.BalanceVnd,
                PublicStatusToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(),
                CreatedBy = user, CreatedAt = now, ExpiresAt = now.Add(PayOsService.RentalLinkLifetime)
            };
            db.Add(attempt);
            for (var retry = 0; ; retry++)
            {
                attempt.OrderCode = (now.ToUnixTimeMilliseconds() + retry) * 1000 + RandomNumberGenerator.GetInt32(1000);
                try
                {
                    await db.SaveChangesAsync(ct);
                    break;
                }
                catch (DbUpdateException ex) when (retry < 3 && ex.InnerException is PostgresException
                    { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_payos_transactions_OrderCode" })
                {
                    // EF rolls back to the transaction savepoint. Reserve a fresh code before contacting PayOS.
                }
            }
            await transaction.CommitAsync(ct);
        }

        try
        {
            var link = await provider.CreatePaymentLinkAsync(attempt.OrderCode, attempt.AmountVnd,
                $"THUE-{attempt.OrderCode}", attempt.PublicStatusToken!, attempt.ExpiresAt, ct);
            PayOsService.ValidateRentalLink(link, attempt.ExpiresAt, clock.GetUtcNow());
            await using var saved = await db.Database.BeginTransactionAsync(ct);
            var updated = await BalanceAttempts(db, id).Where(x => x.Id == attempt.Id && x.Status == "CREATING")
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "PENDING").SetProperty(x => x.PaymentLinkId, link.PaymentLinkId)
                    .SetProperty(x => x.CheckoutUrl, link.CheckoutUrl).SetProperty(x => x.QrCode, link.QrCode)
                    .SetProperty(x => x.ExpiresAt, link.ExpiresAt ?? attempt.ExpiresAt), ct);
            await db.Entry(attempt).ReloadAsync(ct);
            if (updated == 1) await NotifyBalanceOwnerAsync(db, id, attempt, clock.GetUtcNow(), ct);
            await saved.CommitAsync(ct);
        }
        catch (Exception)
        {
            await using var failed = await db.Database.BeginTransactionAsync(CancellationToken.None);
            await BalanceAttempts(db, id).Where(x => x.Id == attempt.Id && x.Status == "CREATING")
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "RECONCILIATION_REQUIRED"), CancellationToken.None);
            await NotifyBalanceAdminsAsync(db, "Chưa tạo được link thanh toán tiền thuê",
                $"HĐ-{id} · giao dịch #{attempt.OrderCode}. Cần đối soát trước khi tạo lại. /app/rental-contracts/electronic/{id}", clock.GetUtcNow(), CancellationToken.None);
            await db.SaveChangesAsync(CancellationToken.None);
            await failed.CommitAsync(CancellationToken.None);
            throw new ConflictException("Chưa xác minh được link PayOS. Cần đối soát giao dịch trước khi tạo lại.");
        }
        await db.Entry(attempt).ReloadAsync(ct);
        return PaymentView(attempt, clock.GetUtcNow());
    }

    public async Task<PayOsTransactionView> ReconcileAsync(int user, int id, long orderCode, IPayOsClient provider, CancellationToken ct)
    {
        var actor = await ActorAsync(user, ct);
        var access = await (from rental in Scope(actor).AsNoTracking()
            where rental.Id == id
            join attemptRow in BalanceAttempts(db, id).Where(t => t.OrderCode == orderCode)
                on rental.Id equals attemptRow.ElectronicRentalId into matches
            from match in matches.DefaultIfEmpty()
            select new { Attempt = match }).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy hợp đồng.");
        var attempt = access.Attempt ?? throw new NotFoundException("Không tìm thấy giao dịch của hợp đồng.");
        if (attempt.Status != "SUCCEEDED" && !(attempt.Status == "FAILED" && attempt.PaymentLinkId is null && attempt.VerifiedAt is null))
        {
            PayOsProviderStatus status;
            try
            {
                status = await PayOsService.VerifyRentalLinkAsync(provider, orderCode, attempt.PaymentLinkId, attempt.AmountVnd,
                    cancel: actor.Admin && attempt.ExpiresAt <= clock.GetUtcNow(), ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                throw new ConflictException("Chưa xác minh được trạng thái giao dịch với PayOS.");
            }
            await ApplyBalancePaymentAsync(db, id, ProviderCallback(orderCode, status), status, clock.GetUtcNow(), ct);
        }
        else if (attempt.Status == "SUCCEEDED")
            await TryActivateAsync(db, id, clock.GetUtcNow(), ct);
        return PaymentView(await BalanceAttempts(db, id).AsNoTracking().SingleAsync(x => x.Id == attempt.Id, ct), clock.GetUtcNow());
    }

    internal static PayOsVerifiedWebhook ProviderCallback(long orderCode, PayOsProviderStatus status) =>
        new(status.Status == "Paid", status.Status == "Paid" ? "00" : status.Status, orderCode,
            status.AmountPaid, status.PaymentLinkId, status.Reference, status.TransactionDateTime);

    private InterruptedCheckoutScan? balanceScan;

    public Task ProcessDeadlinesAsync(IPayOsClient provider, CancellationToken ct) =>
        ProcessDeadlinesAsync(provider, balanceScan ??= new(), ct);

    internal async Task ProcessDeadlinesAsync(IPayOsClient provider, InterruptedCheckoutScan scan, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var missingFirstAttempt = await (from rental in db.Set<ElectronicRental>().AsNoTracking()
            join accepted in db.Set<InstallationAcceptance>() on rental.AcceptanceId equals (int?)accepted.Id
            where rental.CancellationJson == null && rental.ActivatedAt == null && rental.BalanceVerifiedAt == null &&
                rental.BalanceVnd > 0 && rental.BalanceConfigurationFailedAt == null && accepted.DecidedAt <= now.AddMinutes(-2) && rental.RequestId != null &&
                !db.Set<PayOsTransaction>().Any(x => x.ElectronicRentalId == rental.Id && x.PaymentType == "RENTAL_BALANCE")
            orderby accepted.DecidedAt, rental.Id
            select new { rental.Id, rental.Request!.OwnerId }).Take(20).ToArrayAsync(ct);
        foreach (var rental in missingFirstAttempt)
            await TryCheckoutAfterAcceptanceAsync(rental.OwnerId, rental.Id, provider, ct);
        if (provider.IsConfigured)
        {
            var interrupted = await scan.NextAsync(db.Set<PayOsTransaction>()
                .Where(x => x.PaymentType == "RENTAL_BALANCE" && x.ElectronicRentalId != null), now, ct);
            foreach (var attempt in interrupted)
            {
                var proof = await PayOsService.TryReadInterruptedCheckoutAsync(provider, attempt.OrderCode, attempt.AmountVnd, ct);
                if (proof is not null)
                    await ApplyBalancePaymentAsync(db, attempt.ElectronicRentalId!.Value,
                        ProviderCallback(attempt.OrderCode, proof), proof, now, ct);
            }
        }
        var due = await db.Set<PayOsTransaction>().AsNoTracking()
            .Where(x => x.PaymentType == "RENTAL_BALANCE" && x.PaymentLinkId != null &&
                (x.ExpiresAt <= now && x.RentalExpiryNotifiedAt == null && (x.Status == "PENDING" || x.Status == "RECONCILIATION_REQUIRED" || x.Status == "EXPIRED" || x.Status == "FAILED") ||
                 x.ExpiresAt > now && x.ExpiresAt <= now.AddHours(12) && x.RentalReminderAt == null && x.Status == "PENDING"))
            .OrderBy(x => x.ExpiresAt).Take(20).ToArrayAsync(ct);
        foreach (var attempt in due)
        {
            var expired = attempt.ExpiresAt <= now;
            if (expired && provider.IsConfigured)
            {
                try
                {
                    var status = await PayOsService.VerifyRentalLinkAsync(provider, attempt.OrderCode, attempt.PaymentLinkId,
                        attempt.AmountVnd, cancel: true, ct);
                    await ApplyBalancePaymentAsync(db, attempt.ElectronicRentalId!.Value,
                        ProviderCallback(attempt.OrderCode, status), status, now, ct);
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    // Absence of provider proof leaves the checkout protected.
                }
            }
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var rentalId = attempt.ElectronicRentalId!.Value;
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM electronic_rentals WHERE id = {rentalId} FOR UPDATE", ct);
            var customer = await db.Set<ElectronicRental>().AsNoTracking().Where(x => x.Id == rentalId && x.CancellationJson == null && x.BalanceVerifiedAt == null)
                .Select(x => x.Proposal.Consultation.CustomerName).SingleOrDefaultAsync(ct);
            if (customer is null) continue;
            var current = await db.Set<PayOsTransaction>().SingleAsync(x => x.Id == attempt.Id, ct);
            await db.Entry(current).ReloadAsync(ct);
            if (current.Status == "SUCCEEDED") continue;
            if (expired)
            {
                if (current.RentalExpiryNotifiedAt != null) continue;
                current.RentalExpiryNotifiedAt = now;
                if (current.Status is "CREATING" or "PENDING") current.Status = "RECONCILIATION_REQUIRED";
            }
            else
            {
                if (current.Status != "PENDING" || current.RentalReminderAt != null) continue;
                current.RentalReminderAt = now;
            }
            var subject = !expired ? "Nhắc thanh toán tiền thuê còn lại" :
                current.Status is "EXPIRED" or "FAILED" ? "Link thanh toán tiền thuê đã hết hạn" : "Cần đối soát tiền thuê còn lại";
            await NotifyBalanceAdminsAsync(db, subject,
                $"Khách hàng {customer} · HĐ-{rentalId} · đợt 2 · {current.AmountVnd:N0} VNĐ · hạn {LocalDate(current.ExpiresAt)}. /app/rental-contracts/electronic/{rentalId}", now, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
    }

    private static async Task NotifyBalanceAdminsAsync(AppDbContext db, string subject, string message, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var admin in await WorkflowNotifications.RecipientsForRoleAsync(db, RoleNames.FarmAdministrator, ct))
            await WorkflowNotifications.AddWebForUserAsync(db, admin, subject, message, now, ct);
    }

    private static async Task NotifyBalanceOwnerAsync(AppDbContext db, int id, PayOsTransaction attempt, DateTimeOffset now, CancellationToken ct)
    {
        if (attempt.Status != "PENDING") return;
        var owner = await db.Set<ElectronicRental>().Where(x => x.Id == id && x.CancellationJson == null)
            .Select(x => (int?)x.Request!.OwnerId).SingleOrDefaultAsync(ct);
        if (owner is int userId)
        {
            await WorkflowNotifications.AddForUserAsync(db, userId, "Link thanh toán tiền thuê đã sẵn sàng",
                $"HĐ-{id} · {attempt.AmountVnd:N0} VNĐ · hạn {LocalDate(attempt.ExpiresAt)}. /app/rental-contracts/electronic/{id}", now, ct);
            await db.SaveChangesAsync(ct);
        }
    }

    internal static async Task<bool> ApplyBalancePaymentAsync(AppDbContext db, int id, PayOsVerifiedWebhook callback,
        PayOsProviderStatus? provider, DateTimeOffset now, CancellationToken ct)
    {
        var activate = false;
        var recovered = false;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM electronic_rentals WHERE id = {id} FOR UPDATE", ct);
            var rental = await db.Set<ElectronicRental>().SingleAsync(x => x.Id == id, ct);
            await db.Entry(rental).ReloadAsync(ct);
            var row = await BalanceAttempts(db, id).SingleAsync(x => x.OrderCode == callback.OrderCode, ct);
            await db.Entry(row).ReloadAsync(ct);
            if (rental.CancellationJson is not null)
            {
                if (callback.Success && callback.Code == "00")
                {
                    row.ProviderCode = callback.Code;
                    row.ProviderReference = callback.Reference;
                    row.ProviderAmountVnd = callback.Amount;
                    row.ProviderPaymentLinkId = callback.PaymentLinkId;
                    row.ProviderTransactionDateTime = callback.TransactionDateTime;
                    row.VerifiedAt = now;
                    if (row.LatePaymentNoticeAt is null)
                    {
                        row.LatePaymentNoticeAt = now;
                        await NotifyBalanceAdminsAsync(db, "Khoản thu sau khi hủy hợp đồng",
                            $"HĐ-{id} · giao dịch #{row.OrderCode} · PayOS báo thu {callback.Amount:N0} VNĐ. Cần xử lý ngoại lệ tài chính.", now, ct);
                    }
                    await db.SaveChangesAsync(ct);
                }
                await transaction.CommitAsync(ct);
                return true;
            }
            if (row.Status == "SUCCEEDED") activate = true;
            else
            {
                var identity = provider is not null && provider.OrderCode == row.OrderCode && provider.AmountVnd == row.AmountVnd &&
                    (row.PaymentLinkId is null || provider.PaymentLinkId == row.PaymentLinkId);
                if (provider is not null && PayOsService.IsInactiveUnpaid(provider, row.OrderCode, row.PaymentLinkId, row.AmountVnd))
                {
                    if (row.ProviderCode != "00")
                    {
                        var interruptedCreationFailed = row.Status == "CREATING" && row.PaymentLinkId is null && provider.Status == "Failed";
                        row.Status = provider.Status == "Expired" ? "EXPIRED" : "FAILED";
                        if (interruptedCreationFailed)
                            await NotifyBalanceAdminsAsync(db, "Chưa tạo được link thanh toán tiền thuê",
                                $"HĐ-{id} · /app/rental-contracts/electronic/{id}", now, ct);
                    }
                }
                else if (identity && provider is { Status: "Pending", AmountPaid: 0 } && row.ExpiresAt > now &&
                    row.Status is "CREATING" or "RECONCILIATION_REQUIRED" or "PENDING"
                    && !string.IsNullOrWhiteSpace(provider.PaymentLinkId))
                {
                    recovered = row.Status != "PENDING" && string.IsNullOrWhiteSpace(row.CheckoutUrl);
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
                if (recovered && row.Status == "PENDING" && !string.IsNullOrWhiteSpace(row.CheckoutUrl))
                    await NotifyBalanceOwnerAsync(db, id, row, now, ct);
                await db.SaveChangesAsync(ct);
            }
            await transaction.CommitAsync(ct);
        }
        if (activate) await TryActivateAsync(db, id, now, ct);
        return true;
    }

    private static string PaymentStatus(PayOsTransaction row, DateTimeOffset now) =>
        row.Status != "SUCCEEDED" && row.ProviderCode == "00" || row.Status == "PENDING" && row.ExpiresAt <= now
            ? "RECONCILIATION_REQUIRED" : row.Status;

    private static PayOsTransactionView PaymentView(PayOsTransaction row, DateTimeOffset now) =>
        new(row.OrderCode, row.PaymentLinkId, row.AmountVnd, PaymentStatus(row, now),
            row.CheckoutUrl, row.QrCode, row.ExpiresAt, row.PaidAt, row.ProviderAmountVnd, row.ProviderCode, row.ProviderReference,
            row.PaymentLinkId != null && row.CheckoutUrl != "" ? row.ExpiresAt : null);
}
