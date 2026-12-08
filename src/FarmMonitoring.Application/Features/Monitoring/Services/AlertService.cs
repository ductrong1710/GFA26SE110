using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Alerts;

public sealed class AlertService(FarmAccessService access, IAlertRepository repository, IValidator<AlertQuery> queries, IValidator<PageQuery> pages, TimeProvider clock, EmailDeliverySettings emailSettings)
{
    // Called inside the caller's transaction: readings, alerts, histories and web notifications commit together.
    public async Task EvaluateReadingAsync(SensorReading reading, CancellationToken ct)
    {
        if (!reading.IsValid) return;
        var threshold = await repository.ThresholdAsync(reading.SensorChannelId, ct);
        if (threshold is not { IsEnabled: true } || !threshold.SensorChannel.IsActive || !threshold.SensorChannel.SensorNode.IsActive) return;
        if ((threshold.MinValue.HasValue && reading.Value < threshold.MinValue) || (threshold.MaxValue.HasValue && reading.Value > threshold.MaxValue))
            await RaiseAsync(new(AlertType.SENSOR_THRESHOLD, AlertSeverity.WARNING, threshold.SensorChannel.SensorNodeId,
                reading.SensorChannelId, reading.GatewayId, null, reading.MissionId, "Giá trị cảm biến nằm ngoài ngưỡng đã cấu hình.", reading.Value,
                reading.HistoricalFarmId, reading.HistoricalZoneId, reading.HistoricalOwnerId), ct);
    }
    public async Task RaiseAsync(AlertSignal signal, CancellationToken ct)
    {
        if (signal.Type == AlertType.GATEWAY_ERROR && !signal.GatewayId.HasValue) throw new BusinessRuleException("Cảnh báo lỗi bộ thu phải chỉ rõ bộ thu liên quan.");
        await repository.LockSubjectAsync(signal, ct);
        if (await repository.FindActiveAsync(signal, ct) is not null) return;
        var now = clock.GetUtcNow();
        var alert = new Alert { AlertType = signal.Type, Severity = signal.Severity, SensorNodeId = signal.SensorNodeId,
            SensorChannelId = signal.SensorChannelId, GatewayId = signal.GatewayId, UavId = signal.UavId, MissionId = signal.MissionId,
            Message = signal.Message, TriggeredValue = signal.Value, OpenedAt = now,
            HistoricalFarmId = signal.HistoricalFarmId, HistoricalZoneId = signal.HistoricalZoneId, HistoricalOwnerId = signal.HistoricalOwnerId,
            History = [new AlertHistory { Action = AlertAction.CREATED, Note = signal.Message, CreatedAt = now }] };
        repository.Add(alert);
        foreach (var userId in await repository.RecipientsAsync(signal, ct))
        {
            repository.AddNotification(new Notification { Alert = alert, UserId = userId, Channel = NotificationChannel.WEB,
                Subject = signal.Type.ToString(), Message = signal.Message, Status = NotificationStatus.UNREAD, CreatedAt = now, SentAt = now });
            if (emailSettings.Enabled)
                repository.AddNotification(new Notification { Alert = alert, UserId = userId, Channel = NotificationChannel.EMAIL,
                    Subject = signal.Type.ToString(), Message = signal.Message, Status = NotificationStatus.PENDING, CreatedAt = now });
        }
    }
    public async Task<PagedResult<AlertResponse>> ListAsync(AlertQuery query, CancellationToken ct)
    {
        await queries.ValidateAndThrowAsync(query, ct);
        if (query.FarmId is int farmId) await access.EnsureHistoricalSensorReadAsync(FarmResource.Farm, farmId, ct);
        if (query.ZoneId is int zoneId) await access.EnsureHistoricalSensorReadAsync(FarmResource.Zone, zoneId, ct);
        if (query.SensorNodeId is int nodeId) await access.EnsureHistoricalSensorReadAsync(FarmResource.SensorNode, nodeId, ct);
        await access.CheckFilterAsync(FarmResource.Mission, query.MissionId, ct);
        return await repository.ListAsync(query, await access.GetScopeAsync(ct), ct);
    }
    public async Task<AlertResponse> GetAsync(int id, CancellationToken ct)
    {
        await access.EnsureAsync(FarmResource.Alert, id, ct);
        return Map(await repository.FindAsync(id, false, ct) ?? throw new NotFoundException("Không tìm thấy cảnh báo."));
    }
    public async Task<AlertResponse> HandleAsync(int id, AlertAction action, AlertNoteRequest request, int userId, CancellationToken ct)
    {
        if (request.Note?.Length > 10000 || request.Note?.Contains('\0') == true || (action == AlertAction.NOTE_ADDED && string.IsNullOrWhiteSpace(request.Note)))
            throw new ValidationException("Nhập ghi chú hợp lệ, tối đa 10.000 ký tự.");
        return await repository.InTransactionAsync(async () =>
        {
            await access.EnsureAsync(FarmResource.Alert, id, ct);
            var alert = await repository.FindAsync(id, true, ct) ?? throw new NotFoundException("Không tìm thấy cảnh báo.");
            var now = clock.GetUtcNow();
            if (action == AlertAction.ACKNOWLEDGED)
            {
                if (alert.Status != AlertStatus.OPEN) throw new ConflictException("Chỉ được tiếp nhận cảnh báo đang mở.");
                alert.Status = AlertStatus.ACKNOWLEDGED;
                alert.AcknowledgedAt = now;
            }
            else if (action == AlertAction.CLOSED)
            {
                if (alert.Status == AlertStatus.CLOSED) throw new ConflictException("Cảnh báo đã đóng.");
                alert.Status = AlertStatus.CLOSED;
                alert.ClosedAt = now;
            }
            else if (action != AlertAction.NOTE_ADDED) throw new ValidationException("Thao tác cảnh báo không được hỗ trợ.");
            alert.History.Add(new AlertHistory { UserId = userId, Action = action, Note = request.Note?.Trim(), CreatedAt = now });
            await repository.SaveAsync(ct);
            return Map(alert);
        }, ct);
    }
    public async Task<PagedResult<NotificationResponse>> NotificationsAsync(int userId, NotificationQuery query, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(query, ct);
        if (query.AlertId <= 0) throw new ValidationException("Mã cảnh báo không hợp lệ.");
        var result = await repository.NotificationsAsync(userId, query, ct);
        return result with { Items = result.Items.Select(DisplayNotification).ToArray() };
    }
    public async Task<NotificationFeed> NotificationFeedAsync(int userId, NotificationFeedQuery query, CancellationToken ct)
    {
        if (query.BeforeCreatedAt.HasValue != query.BeforeId.HasValue || query.BeforeId <= 0)
            throw new ValidationException("Mốc phân trang thông báo không hợp lệ.");
        if (query.Term?.Length > 120 || query.Group is not (null or "consultation" or "payment" or "contract" or "installation" or "device" or "crop"))
            throw new ValidationException("Bộ lọc thông báo không hợp lệ.");
        var feed = await repository.NotificationFeedAsync(userId, query, ct);
        return feed with { Items = feed.Items.Select(DisplayNotification).ToArray() };
    }

    public Task<int> ReadAllNotificationsAsync(int userId, CancellationToken ct) =>
        repository.ReadAllNotificationsAsync(userId, ct);

    public async Task<NotificationResponse> ReadAsync(int userId, int id, bool read, CancellationToken ct)
    {
        var notification = await repository.SetNotificationReadAsync(userId, id, read, ct) ?? throw new NotFoundException("Không tìm thấy thông báo.");
        return DisplayNotification(new(notification.Id, notification.AlertId, notification.Channel.ToString(), notification.Subject,
            notification.Message, notification.Status.ToString(), notification.SentAt, notification.CreatedAt, notification.NavigationPath));
    }

    private static NotificationResponse DisplayNotification(NotificationResponse notification)
    {
        if (notification.NavigationPath is not null) return notification;
        var (message, path) = SplitLegacyNotificationRoute(notification.Message);
        return notification with { Message = message, NavigationPath = path };
    }

    public static (string Message, string? Path) SplitLegacyNotificationRoute(string message)
    {
        var route = System.Text.RegularExpressions.Regex.Match(message,
            @"(?:\s+Mở)?\s+(?<path>/app/(?:payments/rental-deposits/[1-9][0-9]*/[1-9][0-9]*|rental-contracts/electronic/[1-9][0-9]*))\b\.?");
        return route.Success
            ? (message.Remove(route.Index, route.Length).Trim(), route.Groups["path"].Value)
            : (message, null);
    }
    public static AlertResponse Map(Alert x) => new(x.Id, x.AlertType.ToString(), x.Severity.ToString(), x.Status.ToString(), x.SensorNodeId,
        x.SensorChannelId, x.GatewayId, x.UavId, x.MissionId, x.Message, x.TriggeredValue, x.OpenedAt, x.AcknowledgedAt, x.ClosedAt,
        x.History.OrderBy(h => h.Id).Select(h => new AlertHistoryResponse(h.Id, h.UserId, h.Action.ToString(), h.Note, h.CreatedAt)).ToArray());
}
