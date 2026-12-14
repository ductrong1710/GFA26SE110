using System.Globalization;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class PayOsPaymentTests(ApiFactory factory)
{
    [Fact]
    public async Task Concurrent_webhooks_and_reconciliation_create_one_receipt_and_preserve_success()
    {
        int proposalId;
        int consultationId;
        long orderCode;
        var now = DateTimeOffset.UtcNow;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var engineerId = await db.Users.Where(x => x.Email == "engineer@example.com").Select(x => x.Id).SingleAsync();
            var adminId = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
            var lead = new Consultation
            {
                CustomerName = "PayOS integration fixture", Phone = "0901234567", FarmLocation = "Test farm",
                ServiceNeed = "Monitoring", Content = "On-site consultation", Channel = "ON_SITE",
                Status = ConsultationStatus.IN_PROGRESS, EngineerId = engineerId, CreatedAt = now
            };
            db.Consultations.Add(lead);
            await db.SaveChangesAsync();

            var proposal = new SiteVisitProposal
            {
                ConsultationId = lead.Id, Revision = 1, Channel = "ON_SITE", AmountVnd = 245000,
                PricingMethod = "CALCULATED", CreatedBy = engineerId, CreatedAt = now.AddMinutes(-2),
                ReviewStatus = "APPROVED", ReviewedBy = adminId, ReviewedAt = now.AddMinutes(-1),
                ProposedAt = now.AddDays(3)
            };
            db.Set<SiteVisitProposal>().Add(proposal);
            await db.SaveChangesAsync();
            proposalId = proposal.Id;
            consultationId = lead.Id;

            orderCode = now.ToUnixTimeMilliseconds() * 1000 + Random.Shared.Next(1000);
            db.Set<PayOsTransaction>().Add(new PayOsTransaction
            {
                OrderCode = orderCode, ProposalId = proposal.Id, AmountVnd = proposal.AmountVnd,
                PaymentLinkId = "payos-link-" + Guid.NewGuid().ToString("N"), CheckoutUrl = "https://payos.invalid/checkout",
                CreatedBy = adminId, CreatedAt = now.AddMinutes(-1), ExpiresAt = now.AddMinutes(20), Status = "PENDING"
            });
            await db.SaveChangesAsync();
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var lead = await db.Consultations.AsNoTracking().SingleAsync(x =>
                db.Set<SiteVisitProposal>().Any(p => p.Id == proposalId && p.ConsultationId == x.Id));
            var adminId = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
            var assignments = scope.ServiceProvider.GetRequiredService<IConsultationRepository>();
            var conflict = await Assert.ThrowsAsync<ConflictException>(() => assignments.AssignAsync(lead.Id, adminId,
                new AssignConsultationRequest(lead.EngineerId!.Value, lead.EngineerId), default));
            Assert.Contains("đối soát", conflict.Message);
            Assert.Equal(ConsultationStatus.IN_PROGRESS, (await assignments.GetAsync(lead.Id, default))!.Status);
        }

        var providerReference = "payos-ref-" + Guid.NewGuid().ToString("N");
        string linkId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            linkId = await db.Set<PayOsTransaction>().Where(x => x.OrderCode == orderCode).Select(x => x.PaymentLinkId!).SingleAsync();
        }
        var webhook = new PayOsVerifiedWebhook(true, "00", orderCode, 245000, linkId, providerReference,
            now.AddHours(7).AddSeconds(-5).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        await using var staleScope = factory.Services.CreateAsyncScope();
        var staleReconcile = staleScope.ServiceProvider.GetRequiredService<IPayOsRepository>();
        var unmatched = webhook with { OrderCode = long.MaxValue };
        Assert.False(await Apply(factory, unmatched, now));
        Assert.Equal("PENDING", (await staleReconcile.FindAsync(orderCode, 0, true, default))!.Status);

        Assert.True(await Apply(factory, webhook with { PaymentLinkId = "another-checkout" }, now));
        Assert.True(await Apply(factory, webhook with { Amount = webhook.Amount - 1 }, now));
        Assert.Equal("RECONCILIATION_REQUIRED", (await staleReconcile.FindAsync(orderCode, 0, true, default))!.Status);
        var beforeMatch = staleScope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await beforeMatch.Set<SiteVisitPayment>().AnyAsync(x => x.ProposalId == proposalId));

        var faultOptions = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(factory.ConnectionString)
            .AddInterceptors(new InterruptBeforeCommit()).Options;
        await using (var interruptedDb = new AppDbContext(faultOptions))
        {
            var interrupted = new ConsultationRepository(interruptedDb, TimeProvider.System, factory.Services.GetRequiredService<IServiceScopeFactory>());
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => interrupted.ApplyVerifiedAsync(webhook, now, default));
            Assert.Equal("Simulated payment commit interruption.", error.Message);
        }
        Assert.Equal("RECONCILIATION_REQUIRED", (await staleReconcile.FindAsync(orderCode, 0, true, default))!.Status);
        Assert.False(await beforeMatch.Set<SiteVisitPayment>().AnyAsync(x => x.ProposalId == proposalId));

        await using var reconcileScope = factory.Services.CreateAsyncScope();
        var reconcile = reconcileScope.ServiceProvider.GetRequiredService<IPayOsRepository>();
        var paid = new PayOsProviderStatus("Paid", webhook.Amount, linkId, providerReference, webhook.TransactionDateTime);
        await Task.WhenAll(Apply(factory, webhook, now), Apply(factory, webhook, now),
            reconcile.ApplyReconciliationAsync(orderCode, paid, now, default));

        foreach (var providerStatus in new[] { "Expired", "Failed", "Pending" })
        {
            await staleReconcile.ApplyReconciliationAsync(orderCode, paid with { Status = providerStatus, AmountPaid = 0 }, now, default);
            Assert.Equal("SUCCEEDED", (await staleReconcile.FindAsync(orderCode, 0, true, default))!.Status);
        }

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var receipt = await verifyDb.Set<SiteVisitPayment>().SingleAsync(x => x.ProposalId == proposalId);
        Assert.Equal("PAYOS", receipt.Source);
        Assert.Equal(245000, receipt.PaidAmountVnd);
        Assert.NotNull(receipt.PayOsTransactionId);
        var scheduled = await verifyDb.Set<SiteVisitProposal>().SingleAsync(x => x.Id == proposalId);
        Assert.NotNull(scheduled.ScheduledAt);
        Assert.Null(scheduled.ScheduledBy);
        Assert.Equal("WAITING_DEPARTURE", scheduled.WorkStatus);
        Assert.Equal(1, await verifyDb.Notifications.CountAsync(x => x.Channel == NotificationChannel.WEB &&
            x.Subject == "Đã chốt lịch tư vấn tại vườn" && x.Message.StartsWith("Yêu cầu #" + consultationId + ":")));
        var activeAdmins = await verifyDb.Users.CountAsync(x => x.IsActive && x.UserRoles.Any(r => r.Role.Name == RoleNames.FarmAdministrator));
        Assert.Equal(activeAdmins, await verifyDb.Notifications.CountAsync(x => x.Subject == "Đã nhận thanh toán tư vấn tại vườn" && x.Channel == NotificationChannel.WEB &&
            x.Message.StartsWith("Yêu cầu tư vấn #" + consultationId + ":") && x.Message.Contains("phí tư vấn tại vườn")));
        Assert.Equal("SUCCEEDED", await verifyDb.Set<PayOsTransaction>().Where(x => x.OrderCode == orderCode).Select(x => x.Status).SingleAsync());
        var list = await verifyScope.ServiceProvider.GetRequiredService<IPayOsRepository>()
            .ListPaymentsAsync(new PaymentListQuery { PaymentType = "SITE_VISIT", Search = consultationId.ToString(), Status = "SUCCEEDED", PageSize = 1 }, default);
        Assert.Equal(orderCode, Assert.Single(list.Items).OrderCode);
        var leads = await verifyScope.ServiceProvider.GetRequiredService<IConsultationRepository>()
            .ListAsync(0, true, new ConsultationQuery { Payment = "VISIT_PAID", PageSize = 100 }, default);
        Assert.Equal("SUCCEEDED", Assert.Single(leads.Items, x => x.Id == consultationId).SiteVisitPaymentStatus);
    }

    [Fact]
    public async Task ReservesOneOrderWithSnapshotExpiryAndRetainsAttemptHistory()
    {
        var now = new DateTimeOffset(2026, 11, 26, 1, 30, 0, TimeSpan.Zero);
        var deadline = now.AddMinutes(172);
        int leadId;
        int adminId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var engineerId = await db.Users.Where(x => x.Email == "engineer@example.com").Select(x => x.Id).SingleAsync();
            adminId = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
            var lead = new Consultation
            {
                CustomerName = "PayOS timing fixture", Phone = "0901234567", FarmLocation = "Test farm",
                ServiceNeed = "Monitoring", Content = "On-site consultation", Channel = "ON_SITE",
                Status = ConsultationStatus.IN_PROGRESS, EngineerId = engineerId, CreatedAt = now
            };
            db.Consultations.Add(lead);
            await db.SaveChangesAsync();
            leadId = lead.Id;
            db.Set<SiteVisitProposal>().Add(new SiteVisitProposal
            {
                ConsultationId = leadId, Revision = 1, Channel = "ON_SITE", AmountVnd = 398000,
                PricingMethod = "CALCULATED", CreatedBy = engineerId, CreatedAt = now,
                ReviewStatus = "APPROVED", ReviewedBy = adminId, ReviewedAt = now,
                ProposedAt = now.AddHours(5.5), WorkStartAt = deadline.AddMinutes(30),
                PaymentDeadlineAt = deadline, PaymentLinkValidityMinutes = 120
            });
            await db.SaveChangesAsync();
        }

        async Task<PayOsTransaction?> Reserve(DateTimeOffset at)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IPayOsRepository>();
            try
            {
                var result = await repository.ReserveAsync(leadId, 1, adminId, at, default);
                return result.Transaction;
            }
            catch (ConflictException)
            {
                return null;
            }
        }

        var first = Assert.Single((await Task.WhenAll(Reserve(now), Reserve(now))).OfType<PayOsTransaction>());
        Assert.Equal(now.AddHours(2), first.ExpiresAt);
        Assert.Null(await Reserve(now.AddHours(2)));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IPayOsRepository>();
            await repository.ApplyReconciliationAsync(first.OrderCode, new("Expired", 0, "", "", ""), now.AddHours(2), default);
        }

        Assert.Null(await Reserve(deadline));
        var replacement = await Reserve(now.AddHours(2));
        Assert.NotNull(replacement);
        Assert.Equal(deadline, replacement.ExpiresAt);
        Assert.NotEqual(first.OrderCode, replacement.OrderCode);
        await using var verifyScope = factory.Services.CreateAsyncScope();
        var dbForVerification = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(2, await dbForVerification.Set<PayOsTransaction>().CountAsync(x => x.ProposalId == first.ProposalId));
    }

    private sealed class InterruptBeforeCommit : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("Simulated payment commit interruption.");
    }

    private static async Task<bool> Apply(ApiFactory factory, PayOsVerifiedWebhook webhook, DateTimeOffset now)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IPayOsRepository>().ApplyVerifiedAsync(webhook, now, default);
    }
}
