using FarmMonitoring.Application.Features.Alerts;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Concurrent;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public class EmailTests(ApiFactory factory)
{
    [Fact]
    public async Task Maintenance_email_uses_fixture_mailbox_even_with_external_smtp_configured()
    {
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Email:Enabled"] = "true", ["Email:WorkerEnabled"] = "false",
                ["Email:Host"] = "smtp.gmail.com", ["Email:FromAddress"] = "sender@example.test"
            })));
        await using var scope = host.Services.CreateAsyncScope();
        var sender = Assert.IsType<TestMailbox>(scope.ServiceProvider.GetRequiredService<IEmailSender>());
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.FirstAsync(x => x.IsActive);
        var notice = new Notification
        {
            UserId = user.Id, Channel = NotificationChannel.EMAIL, Subject = "Đến hạn bảo trì",
            Message = "Inspect fixture gateway.", Status = NotificationStatus.PENDING, CreatedAt = DateTimeOffset.UtcNow
        };
        db.Notifications.Add(notice);
        await db.SaveChangesAsync();

        await using var delivery = host.Services.CreateAsyncScope();
        var service = delivery.ServiceProvider.GetRequiredService<EmailDeliveryService>();
        await service.RunOnceAsync(default);
        await service.RunOnceAsync(default);

        var message = Assert.Single(sender.Messages, x => x.NotificationId == notice.Id);
        Assert.Equal(user.Email, message.Recipient);
        Assert.Equal(notice.Subject, message.Subject);
        Assert.Equal(notice.Message, message.Body);
        Assert.Equal(NotificationStatus.SENT, (await db.Notifications.AsNoTracking().SingleAsync(x => x.Id == notice.Id)).Status);
    }

    [Theory]
    [InlineData("/app/rental-contracts/electronic/42")]
    [InlineData("/app/payments/rental-deposits/18/52")]
    public async Task PaymentNotificationEmailUsesConfiguredPublicHost(string path)
    {
        const string appUrl = "https://current-farm.example.test";
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.FirstAsync(x => x.IsActive);
        var notice = new Notification
        {
            UserId = user.Id, Channel = NotificationChannel.EMAIL, Subject = "Payment is available",
            Message = $"Payment is available. {path}", Status = NotificationStatus.PENDING,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Notifications.Add(notice);
        await db.SaveChangesAsync();

        await using var delivery = factory.Services.CreateAsyncScope();
        var settings = new EmailDeliverySettings { Enabled = true, ConsultationAppUrl = appUrl };
        var mailbox = new TestMailbox(settings);
        var service = new EmailDeliveryService(delivery.ServiceProvider.GetRequiredService<IEmailDeliveryRepository>(),
            mailbox, settings, TimeProvider.System);
        await service.RunOnceAsync(default);

        var message = Assert.Single(mailbox.Messages, item => item.NotificationId == notice.Id);
        Assert.Equal($"Payment is available.\n\nMở hồ sơ: {appUrl}{path}", message.Body);
    }

    [Fact]
    public async Task SurveyReportEmailIncludesDetailsAndAnEscapedApprovalLink()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.FirstAsync(x => x.IsActive);
        const string path = "/app/consultations/42?section=visit&openReport=1";
        var notice = new Notification
        {
            UserId = user.Id, Channel = NotificationChannel.EMAIL, Status = NotificationStatus.PENDING,
            Subject = "Báo cáo khảo sát chờ phê duyệt", NavigationPath = path,
            Message = "Mã yêu cầu: #42\nNhân viên tư vấn: AE <test>\nKhách hàng: Khách A\nĐịa điểm khảo sát: Đồng Nai\nThời gian hẹn: 10/01/2027 09:00\nPhí khảo sát: 250.000 VNĐ",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Notifications.Add(notice);
        await db.SaveChangesAsync();
        var settings = new EmailDeliverySettings { Enabled = true, ConsultationAppUrl = "https://farm.example.test" };
        var mailbox = new TestMailbox(settings);
        var service = new EmailDeliveryService(scope.ServiceProvider.GetRequiredService<IEmailDeliveryRepository>(),
            mailbox, settings, TimeProvider.System);
        await service.RunOnceAsync(default);
        var email = Assert.Single(mailbox.Messages, item => item.NotificationId == notice.Id);
        Assert.Contains("https://farm.example.test" + path, email.Body);
        Assert.Contains("AE &lt;test&gt;", email.HtmlBody);
        Assert.Contains("250.000 VNĐ", email.HtmlBody);
        Assert.Contains("Xem báo cáo và phê duyệt", email.HtmlBody);
        Assert.DoesNotContain("AE <test>", email.HtmlBody);
    }

    private sealed class FakeSender : IEmailSender
    {
        public ConcurrentBag<int> Sent { get; } = [];
        public bool Fail { get; set; }
        public Func<EmailMessage, Task>? AfterSend { get; set; }
        public async Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            await Task.Delay(10, ct);
            if (Fail) throw new InvalidOperationException("Secret transport detail must not be persisted");
            Sent.Add(message.NotificationId);
            if (AfterSend is not null) await AfterSend(message);
        }
    }

    [Fact]
    public async Task Delivery_rechecks_recipient_between_messages()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = new User { Email = Guid.NewGuid().ToString("N") + "@example.com", FullName = "Email recipient", PasswordHash = "unused", CreatedAt = DateTimeOffset.UtcNow };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var first = new Notification { UserId = user.Id, Channel = NotificationChannel.EMAIL, Message = "First", Status = NotificationStatus.PENDING, CreatedAt = DateTimeOffset.UtcNow };
        var second = new Notification { UserId = user.Id, Channel = NotificationChannel.EMAIL, Message = "Second", Status = NotificationStatus.PENDING, CreatedAt = DateTimeOffset.UtcNow };
        db.Notifications.Add(first); await db.SaveChangesAsync();
        db.Notifications.Add(second); await db.SaveChangesAsync();
        var sender = new FakeSender { AfterSend = async message =>
        {
            if (message.NotificationId != first.Id) return;
            await using var editScope = factory.Services.CreateAsyncScope();
            await editScope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Where(x => x.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false));
        } };
        await using var workerScope = factory.Services.CreateAsyncScope();
        var service = new EmailDeliveryService(workerScope.ServiceProvider.GetRequiredService<IEmailDeliveryRepository>(), sender,
            new EmailDeliverySettings { Enabled = true, BatchSize = 1000 }, TimeProvider.System);
        await service.RunOnceAsync(default);
        Assert.Contains(first.Id, sender.Sent);
        Assert.DoesNotContain(second.Id, sender.Sent);
        Assert.Equal(NotificationStatus.FAILED, (await db.Notifications.AsNoTracking().SingleAsync(x => x.Id == second.Id)).Status);
    }

    [Fact]
    public async Task Retryable_email_waits_then_sends_once()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.FirstAsync(x => x.IsActive);
        var notification = new Notification
        {
            UserId = user.Id, Channel = NotificationChannel.EMAIL, Message = "Assignment reminder",
            Status = NotificationStatus.PENDING, CreatedAt = DateTimeOffset.UtcNow, EmailAttempts = 0
        };
        db.Notifications.Add(notification);
        await db.SaveChangesAsync();
        var sender = new FakeSender { Fail = true };
        async Task Deliver()
        {
            await using var workerScope = factory.Services.CreateAsyncScope();
            var worker = new EmailDeliveryService(workerScope.ServiceProvider.GetRequiredService<IEmailDeliveryRepository>(), sender,
                new EmailDeliverySettings { Enabled = true, BatchSize = 1000 }, TimeProvider.System);
            await worker.RunOnceAsync(default);
        }
        Task<Notification> Read() => db.Notifications.AsNoTracking().SingleAsync(x => x.Id == notification.Id);

        await Deliver();
        var failed = await Read();
        Assert.Equal(NotificationStatus.PENDING, failed.Status);
        Assert.Equal(1, failed.EmailAttempts);
        Assert.True(failed.NextEmailAttemptAt > DateTimeOffset.UtcNow);
        sender.Fail = false;
        await Deliver();
        Assert.DoesNotContain(notification.Id, sender.Sent);
        await db.Notifications.Where(x => x.Id == notification.Id).ExecuteUpdateAsync(s =>
            s.SetProperty(x => x.NextEmailAttemptAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
        await Task.WhenAll(Deliver(), Deliver());
        Assert.Single(sender.Sent, id => id == notification.Id);
        Assert.Equal(NotificationStatus.SENT, (await Read()).Status);
    }

    [Fact]
    public async Task Background_worker_delivers_pending_email()
    {
        var sender = new FakeSender();
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton<IEmailSender>(sender);
            services.AddSingleton(new EmailDeliverySettings { Enabled = true, WorkerEnabled = true, IntervalSeconds = 1, BatchSize = 1000 });
        })
            .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Email:Enabled"] = "true", ["Email:WorkerEnabled"] = "true", ["Email:IntervalSeconds"] = "1",
                ["Email:Host"] = "localhost", ["Email:FromAddress"] = "alerts@example.com"
            })));
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = await db.Users.Where(x => x.IsActive).Select(x => x.Id).FirstAsync();
        var notification = new Notification { UserId = userId, Channel = NotificationChannel.EMAIL, Message = "Background delivery",
            Status = NotificationStatus.PENDING, CreatedAt = DateTimeOffset.UtcNow };
        db.Notifications.Add(notification);
        await db.SaveChangesAsync();
        var sent = false;
        for (var i = 0; i < 30 && !sent; i++)
        {
            await Task.Delay(200);
            sent = await db.Notifications.AsNoTracking().AnyAsync(x => x.Id == notification.Id && x.Status == NotificationStatus.SENT);
        }
        Assert.True(sent);
        Assert.Contains(notification.Id, sender.Sent);
    }

    [Fact]
    public async Task Configured_email_is_queued_with_committed_alert()
    {
        var sender = new FakeSender();
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton<IEmailSender>(sender);
            services.AddSingleton(new EmailDeliverySettings { Enabled = true, WorkerEnabled = false, BatchSize = 1000 });
        }).ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Email:Enabled"] = "true", ["Email:WorkerEnabled"] = "false",
                ["Email:Host"] = "localhost", ["Email:FromAddress"] = "alerts@example.com"
            })));
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var gateway = new Gateway { Code = Guid.NewGuid().ToString("N"), Name = "Email gateway", GatewayType = "ESP32", CreatedAt = DateTimeOffset.UtcNow };
        db.Gateways.Add(gateway);
        await db.SaveChangesAsync();
        var repo = scope.ServiceProvider.GetRequiredService<IAlertRepository>();
        await repo.InTransactionAsync(async () =>
        {
            await scope.ServiceProvider.GetRequiredService<AlertService>().RaiseAsync(new(AlertType.GATEWAY_ERROR,
                AlertSeverity.CRITICAL, null, null, gateway.Id, null, null, "Gateway failed", null), default);
            await repo.SaveAsync(default);
            return true;
        }, default);
        var alert = await db.Alerts.SingleAsync(x => x.GatewayId == gateway.Id);
        var web = await db.Notifications.CountAsync(x => x.AlertId == alert.Id && x.Channel == NotificationChannel.WEB);
        var email = await db.Notifications.Where(x => x.AlertId == alert.Id && x.Channel == NotificationChannel.EMAIL).ToArrayAsync();
        Assert.True(web > 0);
        Assert.Equal(web, email.Length);
        Assert.All(email, x => Assert.Equal(NotificationStatus.PENDING, x.Status));

        async Task Drain()
        {
            await using var workerScope = host.Services.CreateAsyncScope();
            await workerScope.ServiceProvider.GetRequiredService<EmailDeliveryService>().RunOnceAsync(default);
        }
        await Task.WhenAll(Drain(), Drain());
        var emailIds = email.Select(x => x.Id).ToHashSet();
        Assert.Equal(email.Length, sender.Sent.Count(emailIds.Contains));
        Assert.Equal(sender.Sent.Count, sender.Sent.Distinct().Count());
        var sentCount = sender.Sent.Count;
        var delivered = await db.Notifications.AsNoTracking().Where(x => x.AlertId == alert.Id && x.Channel == NotificationChannel.EMAIL).ToArrayAsync();
        Assert.All(delivered, x => { Assert.Equal(NotificationStatus.SENT, x.Status); Assert.NotNull(x.SentAt); Assert.Null(x.ErrorMessage); });

        var failure = new Notification { AlertId = alert.Id, UserId = email[0].UserId, Channel = NotificationChannel.EMAIL,
            Subject = "Failure test", Message = "Failure test", Status = NotificationStatus.PENDING, CreatedAt = DateTimeOffset.UtcNow };
        // A separate alert avoids violating the per-alert recipient uniqueness constraint.
        failure.AlertId = null;
        db.Notifications.Add(failure);
        await db.SaveChangesAsync();
        sender.Fail = true;
        await Drain();
        var failed = await db.Notifications.AsNoTracking().SingleAsync(x => x.Id == failure.Id);
        Assert.Equal(NotificationStatus.FAILED, failed.Status);
        Assert.Null(failed.SentAt);
        Assert.DoesNotContain("Secret", failed.ErrorMessage!);
        Assert.True(await db.Alerts.AnyAsync(x => x.Id == alert.Id));
        await Drain();
        Assert.Equal(sentCount, sender.Sent.Count);
    }
}
