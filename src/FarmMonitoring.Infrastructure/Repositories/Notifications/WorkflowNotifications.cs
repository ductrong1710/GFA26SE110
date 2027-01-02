using FarmMonitoring.Application.Features.Alerts;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static class WorkflowNotifications
{
    public static async Task AddForUserAsync(AppDbContext db, int userId, string subject, string message, DateTimeOffset now, CancellationToken ct, bool retryEmail = false, string? navigationPath = null)
    {
        if (await db.Users.AnyAsync(x => x.Id == userId && x.IsActive, ct))
        {
            if (navigationPath is null) Add(db, userId, subject, message, now, retryEmail);
            else foreach (var channel in new[] { NotificationChannel.WEB, NotificationChannel.EMAIL })
                AddChannel(db, userId, channel, subject, message, now, retryEmail, navigationPath);
        }
    }
    public static async Task AddForRoleAsync(AppDbContext db, string role, string subject, string message, DateTimeOffset now, CancellationToken ct, string? navigationPath = null)
    {
        var ids = await RecipientsForRoleAsync(db, role, ct);
        if (navigationPath is null) AddForUsers(db, ids, subject, message, now);
        else foreach (var id in ids)
            foreach (var channel in new[] { NotificationChannel.WEB, NotificationChannel.EMAIL })
                AddChannel(db, id, channel, subject, message, now, false, navigationPath);
    }
    public static Task<int[]> RecipientsForRoleAsync(AppDbContext db, string role, CancellationToken ct) =>
        db.Users.Where(x => x.IsActive && x.UserRoles.Any(r => r.Role.Name == role)).Select(x => x.Id).ToArrayAsync(ct);

    public static async Task AddWebForUserAsync(AppDbContext db, int userId, string subject, string message, DateTimeOffset now,
        CancellationToken ct, string? navigationPath = null)
    {
        if (await db.Users.AnyAsync(x => x.Id == userId && x.IsActive, ct))
            AddChannel(db, userId, NotificationChannel.WEB, subject, message, now, false, navigationPath);
    }

    public static void AddForUsers(AppDbContext db, IEnumerable<int> ids, string subject, string message, DateTimeOffset now, bool retryEmail = false)
    {
        foreach (var id in ids) Add(db, id, subject, message, now, retryEmail);
    }
    private static void Add(AppDbContext db, int userId, string subject, string message, DateTimeOffset now, bool retryEmail = false)
    {
        foreach (var channel in new[] { NotificationChannel.WEB, NotificationChannel.EMAIL })
            AddChannel(db, userId, channel, subject, message, now, retryEmail);
    }
    private static void AddChannel(AppDbContext db, int userId, NotificationChannel channel, string subject, string message,
        DateTimeOffset now, bool retryEmail, string? navigationPath = null)
    {
        var (displayMessage, path) = channel == NotificationChannel.WEB && navigationPath is null
            ? AlertService.SplitLegacyNotificationRoute(message)
            : (message, navigationPath);
        db.Notifications.Add(new() { UserId = userId, Channel = channel, Subject = subject, Message = displayMessage,
            NavigationPath = path, Status = channel == NotificationChannel.WEB ? NotificationStatus.UNREAD : NotificationStatus.PENDING,
            CreatedAt = now, EmailAttempts = retryEmail && channel == NotificationChannel.EMAIL ? 0 : null });
    }
}
