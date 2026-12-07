using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Text.Json;
using System.Text.RegularExpressions;
using FarmMonitoring.Application.Features.Alerts;
using FarmMonitoring.Application.Features.Auth;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class AccountProvisioningTests(ApiFactory factory)
{
    private const string FixturePassword = "Initial-fixture-password-42!";

    [Theory]
    [InlineData("FarmEngineer", "Kỹ sư nông nghiệp (AE)")]
    [InlineData("Technician", "Kỹ thuật viên (KTV)")]
    [InlineData("FarmOwner", "Chủ nông trại")]
    public async Task New_account_gets_one_setup_email_and_can_sign_in_after_using_its_link(string role, string roleLabel)
    {
        using var admin = await AdminAsync();
        var email = $"account-{Guid.NewGuid():N}@example.test";
        using var created = await admin.PostAsJsonAsync("/api/users", new
        {
            email, fullName = "Nguyễn <Linh>", roles = new[] { role }
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.False((await created.Content.ReadAsStringAsync()).Contains("password", StringComparison.OrdinalIgnoreCase));
        using var duplicate = await admin.PostAsJsonAsync("/api/users", new { email, fullName = "Duplicate", roles = new[] { role } });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        using var visitor = factory.CreateApiClient();
        async Task<HttpStatusCode> Login() => (await visitor.PostAsJsonAsync("/api/auth/login",
            new { email, password = FixturePassword })).StatusCode;
        Assert.Equal(HttpStatusCode.Unauthorized, await Login());
        await Task.WhenAll(factory.DeliverPendingEmailAsync(), factory.DeliverPendingEmailAsync());
        var mailbox = await factory.DeliverPendingEmailAsync();
        var message = Assert.Single(mailbox.Messages, x => x.Recipient == email && x.Subject == AccountEmailTemplates.SetupSubject);
        Assert.Contains(roleLabel, message.Body);
        Assert.Contains("Nguyễn <Linh>", message.Body);
        Assert.Contains("&lt;Linh&gt;", message.HtmlBody);
        Assert.Contains("Nguyễn <Linh>", WebUtility.HtmlDecode(message.HtmlBody));
        Assert.Contains("cid:smartfarm-logo", message.HtmlBody);
        var token = SetupToken(message);
        var notice = await ReadNoticeAsync(email);
        Assert.Equal(NotificationStatus.SENT, notice.Status);
        Assert.NotNull(notice.SentAt);
        Assert.Equal(1, notice.EmailAttempts);
        Assert.False(Regex.IsMatch(notice.Message, @"\b[A-F0-9]{64}\b"), "The notification must not contain credentials.");

        Assert.Equal(HttpStatusCode.BadRequest, await ResetAsync(visitor, new string('0', 64)));
        Assert.Equal(HttpStatusCode.OK, await ResetAsync(visitor, token));
        Assert.Equal(HttpStatusCode.BadRequest, await ResetAsync(visitor, token));
        Assert.Equal(HttpStatusCode.OK, await Login());
    }

    [Fact]
    public async Task Expired_setup_link_can_be_replaced_through_password_recovery()
    {
        using var admin = await AdminAsync();
        var email = await CreateAsync(admin);
        var mailbox = await factory.DeliverPendingEmailAsync();
        var token = SetupToken(Assert.Single(mailbox.Messages, x => x.Recipient == email));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Users.Where(x => x.Email == email).ExecuteUpdateAsync(set =>
            set.SetProperty(x => x.PasswordResetExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        using var visitor = factory.CreateApiClient();
        Assert.Equal(HttpStatusCode.BadRequest, await ResetAsync(visitor, token));

        var recovery = new PasswordRecoveryService(scope.ServiceProvider.GetRequiredService<IAuthRepository>(),
            scope.ServiceProvider.GetRequiredService<IPasswordRecoveryRepository>(),
            scope.ServiceProvider.GetRequiredService<IPasswordService>(), mailbox, new EmailDeliverySettings { Enabled = true },
            scope.ServiceProvider.GetRequiredService<IPasswordResetQueue>(),
            scope.ServiceProvider.GetRequiredService<IEmailDeliveryRepository>(), TimeProvider.System,
            scope.ServiceProvider.GetRequiredService<IRecoveryCodeHasher>());
        await recovery.DeliverResetAsync(email, default);
        await recovery.DeliverResetAsync(email, default);
        var message = Assert.Single(mailbox.Messages, x => x.Recipient == email && x.Subject == AccountEmailTemplates.RecoverySubject);
        var code = Regex.Match(message.Body, @"(?m)^([0-9]{6})\r?$").Groups[1].Value;
        Assert.True(code.Length == 6);
        Assert.Equal(HttpStatusCode.BadRequest, await ResetAsync(visitor, token));
        Assert.Equal(HttpStatusCode.OK, await ResetAsync(visitor, code, email));
        var history = await db.Notifications.AsNoTracking().SingleAsync(x => x.Id == message.NotificationId);
        Assert.Equal(NotificationStatus.SENT, history.Status);
        Assert.False(history.Message.Contains(code), "The notification must not contain credentials.");
    }

    [Fact]
    public async Task Explicit_smtp_rejection_can_retry_without_losing_account_and_an_abandoned_claim_is_not_resent()
    {
        using var admin = await AdminAsync();
        var email = await CreateAsync(admin);
        var sender = new RejectOnceSender();
        async Task Drain()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // Other tests in this collection may have pending setup emails.
            var settings = new EmailDeliverySettings { Enabled = true, ConsultationAppUrl = "https://smartfarm.example.test", BatchSize = 1000 };
            sender.Target = email;
            await new EmailDeliveryService(scope.ServiceProvider.GetRequiredService<IEmailDeliveryRepository>(), sender, settings,
                TimeProvider.System, scope.ServiceProvider.GetRequiredService<IAccountSetupToken>()).RunOnceAsync(default);
            Assert.True(await db.Users.AnyAsync(x => x.Email == email));
        }
        await Drain();
        var failedAttempt = await ReadNoticeAsync(email);
        Assert.Equal(NotificationStatus.PENDING, failedAttempt.Status);
        Assert.Equal(1, failedAttempt.EmailAttempts);
        Assert.DoesNotContain("fixture transport detail", failedAttempt.ErrorMessage);
        await Drain();
        Assert.Equal(1, sender.Attempts);

        await using var fixScope = factory.Services.CreateAsyncScope();
        var fixes = fixScope.ServiceProvider.GetRequiredService<AppDbContext>();
        await fixes.Notifications.Where(x => x.Id == failedAttempt.Id).ExecuteUpdateAsync(set =>
            set.SetProperty(x => x.NextEmailAttemptAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
        await Drain();
        await Drain();
        Assert.Equal(2, sender.Attempts);
        Assert.Equal(1, sender.Accepted);
        Assert.Equal(NotificationStatus.SENT, (await ReadNoticeAsync(email)).Status);

        var interrupted = await CreateAsync(admin);
        var abandoned = await ReadNoticeAsync(interrupted);
        await fixes.Notifications.Where(x => x.Id == abandoned.Id).ExecuteUpdateAsync(set =>
            set.SetProperty(x => x.Status, NotificationStatus.SENDING)
                .SetProperty(x => x.NextEmailAttemptAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
        var mailbox = await factory.DeliverPendingEmailAsync();
        Assert.DoesNotContain(mailbox.Messages, x => x.Recipient == interrupted);
        Assert.Equal(NotificationStatus.FAILED, (await ReadNoticeAsync(interrupted)).Status);
    }

    internal static string SetupToken(EmailMessage message)
    {
        var match = Regex.Match(message.Body, @"https?://\S+/dat-lai-mat-khau#setup=([A-F0-9]{64})");
        Assert.True(match.Success, "The setup email must contain a one-time link.");
        return match.Groups[1].Value;
    }

    private async Task<HttpClient> AdminAsync()
    {
        var client = factory.CreateApiClient();
        using var login = await client.PostAsJsonAsync("/api/auth/login", new { email = "admin@example.com", password = "Test-password-123!" });
        login.EnsureSuccessStatusCode();
        var payload = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", payload.GetProperty("accessToken").GetString());
        return client;
    }

    private static async Task<string> CreateAsync(HttpClient admin)
    {
        var email = $"account-{Guid.NewGuid():N}@example.test";
        using var created = await admin.PostAsJsonAsync("/api/users", new { email, fullName = "Setup fixture", roles = new[] { "FarmOwner" } });
        created.EnsureSuccessStatusCode();
        return email;
    }

    private async Task<Notification> ReadNoticeAsync(string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Notifications.AsNoTracking().SingleAsync(x => x.User.Email == email && x.EmailKind == NotificationEmailKind.ACCOUNT_SETUP);
    }

    private static async Task<HttpStatusCode> ResetAsync(HttpClient client, string token, string? email = null)
    {
        using var reset = await client.PostAsJsonAsync("/api/auth/reset-password", new { token, email, newPassword = FixturePassword });
        return reset.StatusCode;
    }

    private sealed class RejectOnceSender : IEmailSender
    {
        public string? Target { get; set; }
        public int Attempts { get; private set; }
        public int Accepted { get; private set; }

        public Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            if (message.Recipient != Target) return Task.CompletedTask;
            if (++Attempts == 1) throw new SmtpException((SmtpStatusCode)450, "fixture transport detail");
            Accepted++;
            return Task.CompletedTask;
        }
    }
}
