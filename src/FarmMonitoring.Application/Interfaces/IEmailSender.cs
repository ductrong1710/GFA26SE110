namespace FarmMonitoring.Application.Interfaces;

public sealed record EmailMessage(int NotificationId, string Recipient, string Subject, string Body, string MessageIdPrefix = "notification");
public interface IEmailSender
{
    bool IsConfigured => true;
    Task SendAsync(EmailMessage message, CancellationToken ct);
}
