using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Text;
using FarmMonitoring.Application.Features.Auth;
using FarmMonitoring.Application.Interfaces;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;

namespace FarmMonitoring.Infrastructure.BackgroundJobs;

public sealed class SmtpOptions
{
    public bool Enabled { get; set; }
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public string FromAddress { get; set; } = "";
    public bool EnableSsl { get; set; } = true;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public bool IsValid() => !Enabled || (!string.IsNullOrWhiteSpace(Host) && Port is >= 1 and <= 65535
        && MailAddress.TryCreate(FromAddress, out _) && (string.IsNullOrEmpty(Username) == string.IsNullOrEmpty(Password)));
}

public sealed class SmtpEmailSender(IOptions<SmtpOptions> options, ILogger<SmtpEmailSender>? logger = null,
    IHostEnvironment? environment = null) : IEmailSender
{
    public bool IsConfigured => options.Value.Enabled && options.Value.IsValid() &&
        (!IsTestProcess(environment) || IsLocalTestTransport(options.Value));

    public static bool IsTestProcess(IHostEnvironment? environment) =>
        environment?.IsEnvironment("Testing") == true ||
        Environment.GetEnvironmentVariable("SMARTFARM_AUTOMATED_TEST") == "1";

    private static bool IsLocalTestTransport(SmtpOptions config) =>
        config.Host is "127.0.0.1" or "::1" && !config.EnableSsl
        && string.IsNullOrEmpty(config.Username) && string.IsNullOrEmpty(config.Password);

    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var config = options.Value;
        if (IsTestProcess(environment) &&
            (!config.Enabled || !IsLocalTestTransport(config) || !MailAddress.TryCreate(message.Recipient, out var recipient)
                || !(recipient.Host.EndsWith(".test", StringComparison.OrdinalIgnoreCase)
                    || recipient.Host.Equals("example.com", StringComparison.OrdinalIgnoreCase))))
            throw new InvalidOperationException("Test SMTP requires a loopback receiver without TLS or credentials and a reserved fixture recipient.");
        using var client = new SmtpClient(config.Host, config.Port) { EnableSsl = config.EnableSsl, UseDefaultCredentials = false };
        if (!string.IsNullOrEmpty(config.Username)) client.Credentials = new NetworkCredential(config.Username, config.Password);
        using var mail = new MailMessage(config.FromAddress, message.Recipient, message.Subject, message.Body);
        if (message.HtmlBody is not null)
        {
            mail.SubjectEncoding = Encoding.UTF8;
            mail.BodyEncoding = Encoding.UTF8;
            var html = AlternateView.CreateAlternateViewFromString(message.HtmlBody, Encoding.UTF8, MediaTypeNames.Text.Html);
            mail.AlternateViews.Add(html);
            var logo = typeof(SmtpEmailSender).Assembly.GetManifestResourceStream("SmartFarm.Email.Logo.png")
                ?? throw new InvalidOperationException("The SmartFarm email logo is missing.");
            html.LinkedResources.Add(new LinkedResource(logo, "image/png")
            {
                ContentId = AccountEmailTemplates.LogoContentId, TransferEncoding = TransferEncoding.Base64
            });
        }
        mail.Headers.Add("Message-ID", $"<{message.MessageIdPrefix}-{message.NotificationId}-{Guid.NewGuid():N}@{mail.From!.Host}>");
        try
        {
            await client.SendMailAsync(mail, ct);
            if (message.MessageIdPrefix == "password-reset")
                logger?.LogInformation("SMTP accepted a password recovery email.");
        }
        catch (SmtpException error)
        {
            var enhancedStatus = System.Text.RegularExpressions.Regex.Match(error.Message, @"\b[45]\.\d{1,3}\.\d{1,3}\b").Value;
            var reason = error.Message.Contains("Message-ID", StringComparison.OrdinalIgnoreCase) ? "MessageId"
                : error.Message.Contains("unauthenticated", StringComparison.OrdinalIgnoreCase) ? "Unauthenticated"
                : error.Message.Contains("NoSuchUser", StringComparison.OrdinalIgnoreCase) ? "Recipient"
                : error.Message.Contains("policy", StringComparison.OrdinalIgnoreCase) ? "Policy"
                : "Unclassified";
            logger?.LogWarning("SMTP send failed. StatusCode={StatusCode}; EnhancedStatus={EnhancedStatus}; Reason={Reason}; CauseType={CauseType}",
                (int)error.StatusCode, enhancedStatus, reason, error.InnerException?.GetType().Name ?? error.GetType().Name);
            throw;
        }
    }
}
