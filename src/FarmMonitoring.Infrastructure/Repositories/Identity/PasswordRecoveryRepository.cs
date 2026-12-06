using System.Security.Cryptography;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Application.Features.Auth;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class PasswordRecoveryRepository(AppDbContext db, TimeProvider clock) : IPasswordRecoveryRepository
{
    private const int CodeFailureLimit = 5;
    private const int AccountFailureLimit = 10;
    private const int AccountIssueLimit = 3;

    private Task<User?> LockAsync(int id, CancellationToken ct) => db.Users
        .FromSqlInterpolated($"SELECT * FROM users WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct);

    public async Task<int?> IssueAsync(User expected, string hash, TimeSpan deliveryTimeout, CancellationToken ct)
    {
        db.Entry(expected).State = EntityState.Detached;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var user = await LockAsync(expected.Id, ct);
        var now = clock.GetUtcNow();
        if (user is null || !user.IsActive || user.Email != expected.Email || user.PasswordVersion != expected.PasswordVersion ||
            user.PasswordResetRequestedAt > now.AddMinutes(-1) || user.PasswordResetHash == hash) return null;
        var windowStart = now.AddHours(-1);
        if (IsAccountVerificationLimited(user, windowStart) ||
            await db.Notifications.CountAsync(x => x.UserId == user.Id && x.EmailKind == NotificationEmailKind.PASSWORD_RECOVERY &&
                x.CreatedAt > windowStart, ct) >= AccountIssueLimit) return null;
        user.PasswordResetHash = hash;
        user.PasswordResetExpiresAt = now.AddMinutes(15);
        user.PasswordResetRequestedAt = now;
        user.RecoveryCodeFailures = 0;
        var delivery = new Notification
        {
            UserId = user.Id, Channel = NotificationChannel.EMAIL, EmailKind = NotificationEmailKind.PASSWORD_RECOVERY,
            Subject = AccountEmailTemplates.RecoverySubject, Message = "Gửi mã khôi phục mật khẩu.",
            CreatedAt = now, Status = NotificationStatus.SENDING, NextEmailAttemptAt = now.Add(deliveryTimeout).AddSeconds(30)
        };
        db.Notifications.Add(delivery);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return delivery.Id;
    }

    public Task<User?> FindResetAsync(string hash, CancellationToken ct) => db.Users.AsNoTracking()
        .SingleOrDefaultAsync(x => x.PasswordResetHash == hash && x.RecoveryCodeFailures == null &&
            x.IsActive && x.PasswordResetExpiresAt > clock.GetUtcNow(), ct);

    public async Task<bool> RedeemCodeAsync(User expected, string hash, Func<User, string> hashNewPassword, CancellationToken ct)
    {
        db.Entry(expected).State = EntityState.Detached;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var user = await LockAsync(expected.Id, ct);
        var now = clock.GetUtcNow();
        var windowStart = now.AddHours(-1);
        if (user is null || !user.IsActive || user.Email != expected.Email || user.PasswordVersion != expected.PasswordVersion ||
            user.PasswordResetExpiresAt is not DateTimeOffset expires || expires <= now || user.PasswordResetHash is null ||
            user.RecoveryCodeFailures is not int failures || failures >= CodeFailureLimit ||
            IsAccountVerificationLimited(user, windowStart)) return false;

        if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(user.PasswordResetHash), Convert.FromHexString(hash)))
        {
            if (user.RecoveryFailureWindowStartedAt is not DateTimeOffset start || start <= windowStart)
            {
                user.RecoveryFailureWindowStartedAt = now;
                user.RecoveryWindowFailures = 0;
            }
            user.RecoveryWindowFailures++;
            user.RecoveryCodeFailures++;
            if (user.RecoveryCodeFailures >= CodeFailureLimit) user.PasswordResetExpiresAt = now;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return false;
        }

        await SavePasswordAsync(user, hashNewPassword(user), now, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private static bool IsAccountVerificationLimited(User user, DateTimeOffset windowStart) =>
        user.RecoveryFailureWindowStartedAt > windowStart && user.RecoveryWindowFailures >= AccountFailureLimit;

    public async Task<bool> ReplaceAsync(User expected, string passwordHash, string? resetHash, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var user = await LockAsync(expected.Id, ct);
        var now = clock.GetUtcNow();
        if (user is null || !user.IsActive || user.Email != expected.Email ||
            user.PasswordVersion != expected.PasswordVersion || user.PasswordHash != expected.PasswordHash) return false;
        if (resetHash is not null && (user.RecoveryCodeFailures is not null || user.PasswordResetHash != resetHash ||
            user.PasswordResetExpiresAt is null || user.PasswordResetExpiresAt <= now)) return false;
        await SavePasswordAsync(user, passwordHash, now, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private async Task SavePasswordAsync(User user, string passwordHash, DateTimeOffset now, CancellationToken ct)
    {
        user.PasswordHash = passwordHash;
        user.PasswordVersion++;
        user.PasswordResetHash = null;
        user.PasswordResetExpiresAt = null;
        user.RecoveryCodeFailures = null;
        user.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await db.RefreshTokens.Where(x => x.UserId == user.Id && x.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), ct);
    }
}
