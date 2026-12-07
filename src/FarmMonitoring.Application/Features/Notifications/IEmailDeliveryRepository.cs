using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Interfaces;

public interface IEmailDeliveryRepository
{
    Task<bool> ProcessNextAsync(Func<Notification, Task> deliver, CancellationToken ct);
    Task<Notification?> ClaimAccountSetupAsync(DateTimeOffset now, DateTimeOffset claimUntil, CancellationToken ct);
    Task FinishAccountEmailAsync(int id, NotificationStatus status, DateTimeOffset now, string? error,
        int attempts, DateTimeOffset? retryAt, CancellationToken ct);
}
