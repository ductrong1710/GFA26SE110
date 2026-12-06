using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Application.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class EmailDeliveryRepository(AppDbContext db, ILogger<EmailDeliveryRepository> logger) : IEmailDeliveryRepository
{
    public async Task<bool> ProcessNextAsync(Func<Domain.Entities.Notification, Task> deliver, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Keep ownership until delivery result is saved; another worker skips this row.
        var rows = await db.Notifications.FromSqlRaw("SELECT * FROM notifications WHERE channel = 'EMAIL' AND email_kind IS NULL AND status = 'PENDING' AND (next_email_attempt_at IS NULL OR next_email_attempt_at <= CURRENT_TIMESTAMP) ORDER BY id LIMIT 1 FOR UPDATE SKIP LOCKED").ToListAsync(ct);
        var notification = rows.SingleOrDefault();
        if (notification is null) return false;
        await db.Entry(notification).Reference(x => x.User).LoadAsync(ct);
        await db.Entry(notification.User).ReloadAsync(ct);
        await deliver(notification);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        if (notification.ErrorMessage is not null)
            logger.LogWarning("Email delivery failed for notification {NotificationId}. Status: {Status}.",
                notification.Id, notification.Status);
        return true;
    }

    public async Task<Notification?> ClaimAccountSetupAsync(DateTimeOffset now, DateTimeOffset claimUntil, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // An interrupted send may already have been accepted by SMTP. Never send that attempt again.
        await db.Notifications.Where(x => x.EmailKind != null && x.Status == NotificationStatus.SENDING
                && x.NextEmailAttemptAt <= now)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, NotificationStatus.FAILED)
                .SetProperty(x => x.NextEmailAttemptAt, (DateTimeOffset?)null)
                .SetProperty(x => x.ErrorMessage, "Email delivery could not be confirmed."), ct);
        var rows = await db.Notifications.FromSqlInterpolated($"""
            SELECT * FROM notifications WHERE channel = 'EMAIL' AND email_kind = 'ACCOUNT_SETUP'
                AND status = 'PENDING' AND (next_email_attempt_at IS NULL OR next_email_attempt_at <= {now})
            ORDER BY id LIMIT 1 FOR UPDATE SKIP LOCKED
            """).ToListAsync(ct);
        var notice = rows.SingleOrDefault();
        if (notice is null)
        {
            await transaction.CommitAsync(ct);
            return null;
        }
        notice.Status = NotificationStatus.SENDING;
        notice.NextEmailAttemptAt = claimUntil;
        await db.SaveChangesAsync(ct);
        await db.Entry(notice).Reference(x => x.User).Query()
            .Include(x => x.UserRoles).ThenInclude(x => x.Role).LoadAsync(ct);
        await transaction.CommitAsync(ct);
        return notice;
    }

    public async Task FinishAccountEmailAsync(int id, NotificationStatus status, DateTimeOffset now, string? error,
        int attempts, DateTimeOffset? retryAt, CancellationToken ct)
    {
        await db.Notifications.Where(x => x.Id == id && x.Status == NotificationStatus.SENDING)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, status)
                .SetProperty(x => x.SentAt, status == NotificationStatus.SENT ? now : (DateTimeOffset?)null)
                .SetProperty(x => x.EmailAttempts, attempts).SetProperty(x => x.NextEmailAttemptAt, retryAt)
                .SetProperty(x => x.ErrorMessage, error), ct);
        // ExecuteUpdate does not sync objects tracked by this worker scope.
        var tracked = db.ChangeTracker.Entries<Notification>().SingleOrDefault(x => x.Entity.Id == id);
        if (tracked is not null) tracked.State = EntityState.Detached;
    }
}
