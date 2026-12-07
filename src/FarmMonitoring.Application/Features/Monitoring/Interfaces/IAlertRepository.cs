using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Alerts;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Interfaces;

public interface IAlertRepository
{
    Task<T> InTransactionAsync<T>(Func<Task<T>> action, CancellationToken ct);
    Task LockSubjectAsync(AlertSignal signal, CancellationToken ct);
    Task<Alert?> FindActiveAsync(AlertSignal signal, CancellationToken ct);
    Task<Alert?> FindAsync(int id, bool forUpdate, CancellationToken ct);
    Task<SensorThreshold?> ThresholdAsync(int channelId, CancellationToken ct);
    Task<int[]> RecipientsAsync(AlertSignal signal, CancellationToken ct);
    void Add(Alert alert);
    void AddNotification(Notification notification);
    Task SaveAsync(CancellationToken ct);
    Task<PagedResult<AlertResponse>> ListAsync(AlertQuery query, FarmAccessScope scope, CancellationToken ct);
    Task<PagedResult<NotificationResponse>> NotificationsAsync(int userId, NotificationQuery query, CancellationToken ct);
    Task<NotificationFeed> NotificationFeedAsync(int userId, NotificationFeedQuery query, CancellationToken ct);
    Task<int> ReadAllNotificationsAsync(int userId, CancellationToken ct);
    Task<Notification?> SetNotificationReadAsync(int userId, int id, bool read, CancellationToken ct);
}
