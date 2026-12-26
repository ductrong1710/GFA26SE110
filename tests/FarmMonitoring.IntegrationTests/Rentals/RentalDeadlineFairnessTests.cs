using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.BackgroundJobs;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public sealed class RentalDeadlineFairnessTests
{
    [Fact]
    public async Task Missing_membership_does_not_keep_the_next_admin_reminder_out_of_the_batch()
    {
        await using var factory = new ApiFactory { SeedAccountDomain = "example.test", PaymentProvider = new UnavailableProvider() };
        await factory.InitializeAsync();
        var fixture = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rental = await db.Set<ElectronicRental>().Include(x => x.Zones).SingleAsync(x => x.Id == fixture.ElectronicRentalId);
        var now = DateTimeOffset.UtcNow;
        rental.ActivatedAt = now.AddMonths(-1);
        var later = rental.Zones.Single(x => x.ZoneId == fixture.ZoneBId);
        later.EndsAt = now.AddDays(3);
        await db.UserFarms.Where(x => x.UserId == fixture.OwnerId && x.FarmId == fixture.FarmId).ExecuteDeleteAsync();
        var zones = Enumerable.Range(1, 100).Select(i => new Zone
        {
            FarmId = fixture.FarmId, Name = $"Earlier zone {i}", CreatedAt = now
        }).ToArray();
        db.AddRange(zones);
        await db.SaveChangesAsync();
        var terms = zones.Select(zone => new ElectronicRentalZone
        {
            Rental = rental, ZoneId = zone.Id, SurveyZoneId = later.SurveyZoneId, Months = 1,
            StartsAt = now.AddDays(-28), EndsAt = now.AddDays(2)
        }).ToArray();
        db.AddRange(terms);
        await db.SaveChangesAsync();
        db.AddRange(terms.Select(term => new RentalRenewalReminder
        {
            RentalZoneId = term.Id, EndsAt = term.EndsAt, RecipientId = fixture.AdminId
        }));
        await db.SaveChangesAsync();

        var repository = scope.ServiceProvider.GetRequiredService<RentalRenewalRepository>();
        await repository.ProcessDeadlinesAsync(default);
        await repository.ProcessDeadlinesAsync(default);
        var reminders = await db.Set<RentalRenewalReminder>().ToArrayAsync();
        Assert.Equal(101, reminders.Length);
        Assert.All(reminders, row => Assert.Equal(fixture.AdminId, row.RecipientId));
        Assert.Contains(reminders, row => row.RentalZoneId == later.Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Unavailable_orders_rotate_across_scopes_without_changing_payment_evidence(bool deposit)
    {
        var provider = new UnavailableProvider();
        await using var factory = new ApiFactory { SeedAccountDomain = "example.test", PaymentProvider = provider };
        await factory.InitializeAsync();
        var fixture = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        var now = DateTimeOffset.UtcNow;
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var seed = await db.Set<ElectronicRental>().Include(x => x.Proposal).SingleAsync(x => x.Id == fixture.ElectronicRentalId);
        var proposals = Enumerable.Range(2, 21).Select(i => new DeviceProposal
        {
            ConsultationId = seed.Proposal.ConsultationId, SurveyId = seed.Proposal.SurveyId,
            Revision = i, CreatedByUserId = seed.Proposal.CreatedByUserId, RentalMonths = 1, CreatedAt = now
        }).ToArray();
        db.AddRange(proposals);
        await db.SaveChangesAsync();
        var holds = proposals.Select(p => new RentalStockHold { DeviceProposalId = p.Id, CreatedAt = now }).ToArray();
        if (deposit)
        {
            db.AddRange(holds);
            await db.SaveChangesAsync();
        }
        var attempts = proposals.Select((p, i) => new PayOsTransaction
        {
            OrderCode = 9000 + i, PaymentType = deposit ? "RENTAL_DEPOSIT" : "RENTAL_BALANCE",
            RentalProposalId = deposit ? p.Id : null, RentalStockHoldId = deposit ? holds[i].Id : null,
            ElectronicRental = deposit ? null : new ElectronicRental
            {
                ProposalId = p.Id, DepositTransactionId = seed.DepositTransactionId, BalanceVnd = 1000,
                SnapshotJson = "{}", CreatedAt = now
            },
            AmountVnd = 1000, CreatedBy = fixture.AdminId, CreatedAt = now.AddMinutes(-5), ExpiresAt = now.AddDays(1)
        }).ToArray();
        db.AddRange(attempts);
        await db.SaveChangesAsync();
        var orders = attempts.OrderBy(x => x.Id).Select(x => x.OrderCode).ToArray();
        var scan = new InterruptedCheckoutScan();
        await RunAsync();
        Assert.Equal(orders[..20], provider.Orders);
        await RunAsync();
        Assert.Equal(orders, provider.Orders);
        await RunAsync();
        Assert.Equal(orders[..20], provider.Orders.Skip(21));
        var rows = await db.Set<PayOsTransaction>().AsNoTracking().Where(x => orders.Contains(x.OrderCode)).ToArrayAsync();
        Assert.Equal(21, rows.Length);
        Assert.All(rows, row =>
        {
            Assert.Equal("CREATING", row.Status);
            Assert.Null(row.VerifiedAt);
            Assert.Null(row.PaymentLinkId);
        });

        async Task RunAsync()
        {
            await using var next = factory.Services.CreateAsyncScope();
            var services = next.ServiceProvider;
            if (deposit)
                await services.GetRequiredService<ConsultationRepository>()
                    .RecoverRentalDepositsAsync(services.GetRequiredService<PayOsService>(), provider, now, scan, default);
            else
                await services.GetRequiredService<ElectronicRentalRepository>().ProcessDeadlinesAsync(provider, scan, default);
        }
    }

    private sealed class UnavailableProvider : IPayOsClient
    {
        public bool IsConfigured => true;
        public List<long> Orders { get; } = [];
        public Task<PayOsProviderStatus> GetPaymentStatusAsync(long orderCode, CancellationToken ct)
        {
            Orders.Add(orderCode);
            throw new TimeoutException();
        }

        public Task<PayOsLinkResult> CreatePaymentLinkAsync(long orderCode, long amountVnd, string description,
            string publicStatusToken, DateTimeOffset expiresAt, CancellationToken ct) => throw new NotSupportedException();
        public Task<PayOsVerifiedWebhook> VerifyWebhookAsync(string rawJson, CancellationToken ct) => throw new NotSupportedException();
    }
}
