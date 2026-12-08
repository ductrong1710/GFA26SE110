using System.Net.Mail;
using FarmMonitoring.Application.Features.Auth;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Features.Alerts;

public sealed class EmailDeliverySettings
{
    public string? ConsultationAppUrl { get; set; }
    public bool AllowLoopbackAccountSetup { get; set; }
    public bool Enabled { get; set; }
    public bool WorkerEnabled { get; set; } = true;
    public int IntervalSeconds { get; set; } = 30;
    public int BatchSize { get; set; } = 100;
    public int TimeoutSeconds { get; set; } = 30;
}

public sealed class EmailDeliveryService(IEmailDeliveryRepository repository, IEmailSender sender, EmailDeliverySettings settings,
    TimeProvider clock, IAccountSetupToken? setupTokens = null)
{
    public async Task RunOnceAsync(CancellationToken ct)
    {
        if (!settings.Enabled) return;
        if (setupTokens is not null)
        {
            for (var i = 0; i < settings.BatchSize; i++)
            {
                var now = clock.GetUtcNow();
                var notice = await repository.ClaimAccountSetupAsync(now, now.AddSeconds(settings.TimeoutSeconds + 30), ct);
                if (notice is null) break;
                await DeliverSetupAsync(notice, setupTokens, ct);
            }
        }
        for (var i = 0; i < settings.BatchSize; i++)
        {
            var processed = await repository.ProcessNextAsync(async notification =>
            {
                if (!notification.User.IsActive)
                {
                    notification.Status = NotificationStatus.FAILED;
                    notification.ErrorMessage = "Tài khoản người nhận đã ngừng hoạt động.";
                    return;
                }
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
                try
                {
                    await sender.SendAsync(new(notification.Id, notification.User.Email, notification.Subject ?? "Cảnh báo giám sát nông trại",
                        BuildNotificationBody(notification.Message)), timeout.Token);
                    notification.Status = NotificationStatus.SENT;
                    notification.SentAt = clock.GetUtcNow();
                    notification.ErrorMessage = null;
                    notification.NextEmailAttemptAt = null;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception)
                {
                    if (notification.EmailAttempts is int previousAttempts)
                    {
                        notification.EmailAttempts = previousAttempts + 1;
                        if (previousAttempts < 3)
                            notification.NextEmailAttemptAt = clock.GetUtcNow().AddMinutes(1 << previousAttempts);
                    }
                    notification.Status = notification.EmailAttempts is > 0 and <= 3
                        ? NotificationStatus.PENDING : NotificationStatus.FAILED;
                    if (notification.Status == NotificationStatus.FAILED) notification.NextEmailAttemptAt = null;
                    notification.ErrorMessage = "Không gửi được email. Vui lòng kiểm tra cấu hình và tình trạng dịch vụ email.";
                }
            }, ct);
            if (!processed) break;
        }
    }

    private string BuildNotificationBody(string message)
    {
        var (text, path) = AlertService.SplitLegacyNotificationRoute(message);
        if (path is null || !Uri.TryCreate(settings.ConsultationAppUrl, UriKind.Absolute, out var site)
            || site.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(site.UserInfo))
            return message;

        return $"{text}\n\nMở hồ sơ: {new Uri(site, path).AbsoluteUri}";
    }

    private async Task DeliverSetupAsync(Notification notice, IAccountSetupToken tokens, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var user = notice.User;
        var token = tokens.Create(user);
        var attempts = notice.EmailAttempts ?? 0;
        var role = user.UserRoles.Count == 1 ? user.UserRoles.Single().Role.Name : null;
        var status = NotificationStatus.FAILED;
        DateTimeOffset? retryAt = null;
        string? error = "Liên kết thiết lập tài khoản đã hết hạn hoặc đã được thay thế.";
        if (user.IsActive && user.PasswordResetExpiresAt > now && user.PasswordResetHash == AccountProvisioning.Hash(token)
            && role is RoleNames.FarmEngineer or RoleNames.Technician or RoleNames.FarmOwner)
        {
            if (!Uri.TryCreate(settings.ConsultationAppUrl, UriKind.Absolute, out var site)
                || !string.IsNullOrEmpty(site.UserInfo) || !string.IsNullOrEmpty(site.Query) || !string.IsNullOrEmpty(site.Fragment)
                || !(site.Scheme == Uri.UriSchemeHttps && !site.IsLoopback ||
                    settings.AllowLoopbackAccountSetup && site.Scheme == Uri.UriSchemeHttp && site.IsLoopback))
                error = "Cần địa chỉ HTTPS công khai của ứng dụng để thiết lập tài khoản.";
            else
            {
                var link = new Uri(site, "/dat-lai-mat-khau#setup=" + token);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
                attempts++;
                try
                {
                    await sender.SendAsync(AccountEmailTemplates.Setup(notice.Id, user.Email, user.FullName, role, link, now.Year), timeout.Token);
                    status = NotificationStatus.SENT;
                    error = null;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (SmtpException ex) when ((int)ex.StatusCode is >= 400 and <= 599)
                {
                    error = "Máy chủ email đã từ chối thư thiết lập tài khoản.";
                    if (attempts <= 3)
                    {
                        status = NotificationStatus.PENDING;
                        retryAt = now.AddMinutes(1 << (attempts - 1));
                    }
                }
                catch (Exception)
                {
                    error = "Chưa thể xác nhận việc gửi email thiết lập tài khoản.";
                }
            }
        }
        await repository.FinishAccountEmailAsync(notice.Id, status, clock.GetUtcNow(), error, attempts, retryAt, ct);
    }
}
