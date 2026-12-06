using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public sealed class RentalRenewalTests
{
    [Fact]
    public async Task Owner_renews_one_zone_after_verified_payment_and_reminders_are_per_term()
    {
        var provider = new PaymentMock();
        await using var factory = new ApiFactory { PaymentProvider = provider };
        await factory.InitializeAsync();
        var fixture = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        var clock = new RenewalClock(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        await PrepareAsync(factory, fixture, clock.Now, expiredA: false);
        var rental = fixture.ElectronicRentalId;
        var oldEnd = clock.Now.AddDays(7);
        var otherEnd = clock.Now.AddDays(14);
        await InScope(repo => repo.ProcessDeadlinesAsync(default));
        await InScope(repo => repo.ProcessDeadlinesAsync(default));
        await InDb(async db =>
        {
            var notices = await db.Set<RentalRenewalReminder>().ToArrayAsync();
            Assert.Equal(2, notices.Length);
            Assert.All(notices, n => Assert.Equal(oldEnd, n.EndsAt));
            Assert.Contains(notices, n => n.RecipientId == fixture.OwnerId);
            Assert.Contains(notices, n => n.RecipientId == fixture.AdminId);
            var paths = await db.Notifications.Where(n => n.Subject != null && n.Subject.Contains("Zone sắp hết hạn")).Select(n => n.NavigationPath).ToArrayAsync();
            Assert.All(paths, path => Assert.EndsWith("?renewZone=" + fixture.ZoneAId, path));
        });
        var id = 0;
        await InScope(async repo => id = await repo.CreateAsync(fixture.OwnerId, rental, new(fixture.ZoneAId, 1, 0, null), default));
        await Assert.ThrowsAsync<ConflictException>(() => InScope(async repo =>
            await repo.CreateAsync(fixture.OwnerId, rental, new(fixture.ZoneAId, 0, 4, null), default)));
        var view = await ReadAsync();
        var request = Assert.Single(view.Requests);
        Assert.Equal("PendingAdminApproval", request.Status);
        Assert.Equal(300_000, request.Quote.ZoneVnd);
        Assert.True(request.Quote.FarmVnd > 0);
        await InScope(repo => repo.ReviewAsync(fixture.AdminId, rental, id, new(request.Version, request.Hash, true, null), default));
        await Assert.ThrowsAsync<ConflictException>(() => InScope(repo =>
            repo.ConfirmAsync(fixture.OwnerId, rental, id, new(request.Version, "stale", true), default)));
        await InScope(repo => repo.ConfirmAsync(fixture.OwnerId, rental, id, new(request.Version, request.Hash, true), default));
        await InScope(repo => repo.CheckoutAsync(fixture.OwnerId, rental, id, default));
        await InScope(repo => repo.CheckoutAsync(fixture.OwnerId, rental, id, default));
        Assert.Equal(1, provider.Created);
        Assert.Equal(oldEnd, provider.Deadline);
        Assert.Equal(oldEnd, (await ReadAsync()).Zones.Single(z => z.ZoneId == fixture.ZoneAId).EndsAt);

        provider.Pay(oldEnd.AddSeconds(-1));
        clock.Now = oldEnd.AddMinutes(1);
        await InScope(repo => repo.ProcessDeadlinesAsync(default));
        await InScope(repo => repo.ReconcileAsync(fixture.OwnerId, rental, id, default));
        var after = await ReadAsync();
        var final = Assert.Single(after.Requests);
        Assert.Equal("Completed", final.Status);
        Assert.Equal(oldEnd, final.EffectiveFrom);
        Assert.Equal(oldEnd.AddMonths(1), final.EffectiveUntil);
        Assert.Equal(otherEnd, after.Zones.Single(z => z.ZoneId == fixture.ZoneBId).EndsAt);
        Assert.True(final.HasAppendix);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var entitlements = scope.ServiceProvider.GetRequiredService<IRentalEntitlementService>();
            var afterOtherExpires = otherEnd.AddSeconds(1);
            var zoneA = new RentalEntitlementRequest(fixture.FarmId, fixture.OwnerId, RentalEntitlementResource.SensorNode,
                fixture.ZoneANodeId, fixture.ZoneAId, afterOtherExpires);
            Assert.True((await entitlements.AuthorizeAsync(zoneA)).Allowed);
            Assert.False((await entitlements.AuthorizeAsync(zoneA with
                { ResourceId = fixture.ZoneBNodeId, ZoneId = fixture.ZoneBId })).Allowed);
            Assert.True((await entitlements.AuthorizeAsync(zoneA with
                { Resource = RentalEntitlementResource.UavGateway, ResourceId = fixture.GatewayId, ZoneId = null })).Allowed);
        }
        await InScope(async repo => await repo.CreateAsync(fixture.OwnerId, rental, new(fixture.ZoneBId, 0, 1, null), default));
        var covered = (await ReadAsync()).Requests.Single(row => row.ZoneId == fixture.ZoneBId);
        Assert.Equal(0, covered.Quote.FarmVnd);
        await InDb(async db =>
        {
            var paper = await db.Set<RentalDocument>().SingleAsync();
            Assert.Equal(new byte[] { 4, 2 }, paper.Pdf);
            Assert.Equal(1000, (await db.Set<ElectronicRental>().SingleAsync()).DepositVnd);
            Assert.Equal(23_000, (await db.Set<ElectronicRentalZone>().SingleAsync(z => z.ZoneId == fixture.ZoneAId)).CropFlexLimitVnd);
            Assert.Equal(final.EffectiveUntil, (await db.RentalContracts.SingleAsync()).EndAt);
            Assert.Single(await db.Set<PayOsTransaction>().Where(p => p.PaymentType == "RENTAL_RENEWAL").ToArrayAsync());
        });
        async Task<RentalRenewalRepository.View> ReadAsync()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            return await new RentalRenewalRepository(scope.ServiceProvider.GetRequiredService<AppDbContext>(), provider, clock)
                .ViewAsync(fixture.OwnerId, rental, default);
        }
        async Task InScope(Func<RentalRenewalRepository, Task> action) =>
            await InDb(db => action(new RentalRenewalRepository(db, provider, clock)));
        async Task InDb(Func<AppDbContext, Task> action)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
        }
    }

    [Fact]
    public async Task Assisted_expiry_reconciles_before_closing_and_new_rights_do_not_cover_the_gap()
    {
        var provider = new PaymentMock();
        await using var factory = new ApiFactory { PaymentProvider = provider };
        await factory.InitializeAsync();
        var fixture = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        var clock = new RenewalClock(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        await PrepareAsync(factory, fixture, clock.Now, expiredA: true);
        var rental = fixture.ElectronicRentalId;
        var gapAt = clock.Now.AddHours(-1);
        await Assert.ThrowsAsync<ConflictException>(() => WithRepo(async repo =>
            await repo.CreateAsync(fixture.OwnerId, rental, new(fixture.ZoneAId, 0, 4, null), default)));
        var id = 0;
        await WithRepo(async repo => id = await repo.CreateAsync(fixture.AdminId, rental,
            new(fixture.ZoneAId, 0, 4, "Owner agreed off platform"), default));
        var issued = clock.Now;
        await WithRepo(repo => repo.CheckoutAsync(fixture.AdminId, rental, id, default));
        Assert.Equal(issued.AddHours(24), provider.Deadline);
        clock.Now = provider.Deadline.AddSeconds(1);
        provider.Unavailable = true;
        await WithRepo(repo => repo.ProcessDeadlinesAsync(default));
        await WithRepo(async repo =>
        {
            var state = Assert.Single((await repo.ViewAsync(fixture.AdminId, rental, default)).Requests);
            Assert.Equal("PaymentReconciliation", state.Status);
            Assert.True((await repo.ViewAsync(fixture.AdminId, rental, default)).Zones.Single(z => z.ZoneId == fixture.ZoneAId).RetrievalBlocked);
        });
        provider.Unavailable = false;
        await WithRepo(repo => repo.ReconcileAsync(fixture.AdminId, rental, id, default));
        Assert.Equal(1, provider.Cancelled);
        await WithRepo(async repo => Assert.Equal("Cancelled", Assert.Single((await repo.ViewAsync(fixture.AdminId, rental, default)).Requests).Status));

        await WithRepo(async repo => id = await repo.CreateAsync(fixture.AdminId, rental,
            new(fixture.ZoneAId, 0, 4, "New assisted proposal"), default));
        await WithRepo(repo => repo.CheckoutAsync(fixture.AdminId, rental, id, default));
        clock.Now = clock.Now.AddHours(1);
        provider.Pay(clock.Now);
        await WithRepo(repo => repo.ReconcileAsync(fixture.OwnerId, rental, id, default));
        await WithRepo(async repo =>
        {
            var current = (await repo.ViewAsync(fixture.AdminId, rental, default)).Requests.Single(x => x.Id == id);
            Assert.Equal("Completed", current.Status);
            Assert.Equal(clock.Now, current.EffectiveFrom);
        });
        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IRentalEntitlementService>();
        async Task<bool> Allowed(DateTimeOffset at) => (await service.AuthorizeAsync(new(fixture.FarmId, fixture.OwnerId,
            RentalEntitlementResource.SensorNode, fixture.ZoneANodeId, fixture.ZoneAId, at))).Allowed;
        Assert.False(await Allowed(gapAt));
        Assert.True(await Allowed(clock.Now));

        async Task WithRepo(Func<RentalRenewalRepository, Task> action)
        {
            await using var current = factory.Services.CreateAsyncScope();
            await action(new RentalRenewalRepository(current.ServiceProvider.GetRequiredService<AppDbContext>(), provider, clock));
        }
    }

    [Fact]
    public async Task Concurrent_requests_and_missing_or_late_payment_cannot_bypass_admin_or_return_guards()
    {
        var provider = new PaymentMock();
        await using var factory = new ApiFactory { PaymentProvider = provider };
        await factory.InitializeAsync();
        var fixture = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        var clock = new RenewalClock(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        await PrepareAsync(factory, fixture, clock.Now, expiredA: false);
        var rental = fixture.ElectronicRentalId;
        var oldEnd = clock.Now.AddDays(7);
        var candidates = await Task.WhenAll(TryRequestAsync(), TryRequestAsync());
        var id = Assert.Single(candidates.OfType<int>());
        Assert.Single(candidates, x => x is null);
        var quote = Assert.Single((await Read()).Requests);
        await Assert.ThrowsAsync<AccessDeniedException>(() => WithRepo(repo => repo.ReviewAsync(fixture.OwnerId, rental, id,
            new(quote.Version, quote.Hash, true, null), default)));
        await Assert.ThrowsAsync<ConflictException>(() => WithRepo(repo => repo.CheckoutAsync(fixture.AdminId, rental, id, default)));
        await WithRepo(repo => repo.ReviewAsync(fixture.AdminId, rental, id, new(quote.Version, quote.Hash, true, null), default));
        await WithRepo(repo => repo.ConfirmAsync(fixture.OwnerId, rental, id, new(quote.Version, quote.Hash, true), default));
        await WithRepo(repo => repo.CheckoutAsync(fixture.OwnerId, rental, id, default));
        provider.Pay(clock.Now, quote.AmountVnd - 1);
        await WithRepo(repo => repo.ReconcileAsync(fixture.OwnerId, rental, id, default));
        Assert.Equal("PaymentException", Assert.Single((await Read()).Requests).Status);
        await Assert.ThrowsAsync<ConflictException>(() => WithRepo(repo =>
            repo.ResolveAsync(fixture.AdminId, rental, id, new(true, "Insufficient proof"), default)));
        clock.Now = oldEnd.AddMinutes(1);
        provider.Pay(clock.Now);
        await WithRepo(repo => repo.ReconcileAsync(fixture.OwnerId, rental, id, default));
        Assert.Equal(oldEnd, (await Read()).Zones.Single(z => z.ZoneId == fixture.ZoneAId).EndsAt);
        await Assert.ThrowsAsync<AccessDeniedException>(() => WithRepo(repo =>
            repo.ResolveAsync(fixture.OwnerId, rental, id, new(true, "Cannot grant own exception"), default)));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Set<InstallationStockSerial>().Where(x => x.Id == fixture.ZoneASerialId)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.ReleasedAt, clock.Now));
        }
        await Assert.ThrowsAsync<ConflictException>(() => WithRepo(repo =>
            repo.ResolveAsync(fixture.AdminId, rental, id, new(true, "Device already returned"), default)));
        await WithRepo(repo => repo.ResolveAsync(fixture.AdminId, rental, id, new(false, "Financial follow-up required"), default));
        Assert.Equal("Cancelled", Assert.Single((await Read()).Requests).Status);
        Assert.Equal(oldEnd, (await Read()).Zones.Single(z => z.ZoneId == fixture.ZoneAId).EndsAt);

        async Task<int?> TryRequestAsync()
        {
            int? result = null;
            try
            {
                await WithRepo(async repo => result = await repo.CreateAsync(fixture.OwnerId, rental,
                    new(fixture.ZoneAId, 1, 0, null), default));
            }
            catch (ConflictException) { }
            return result;
        }
        async Task<RentalRenewalRepository.View> Read()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            return await new RentalRenewalRepository(scope.ServiceProvider.GetRequiredService<AppDbContext>(), provider, clock)
                .ViewAsync(fixture.AdminId, rental, default);
        }
        async Task WithRepo(Func<RentalRenewalRepository, Task> action)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await action(new RentalRenewalRepository(scope.ServiceProvider.GetRequiredService<AppDbContext>(), provider, clock));
        }
    }

    private static async Task PrepareAsync(ApiFactory factory, RentalEntitlementTests.Mf01Fixture fixture,
        DateTimeOffset now, bool expiredA)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rental = await db.Set<ElectronicRental>().Include(x => x.Zones).Include(x => x.RentalContract)
            .SingleAsync(x => x.Id == fixture.ElectronicRentalId);
        var terms = new RentalTermsVersion { AuthorId = fixture.AdminId, CreatedAt = now };
        db.Add(terms);
        await db.SaveChangesAsync();
        rental.Documents.Add(new RentalDocument
        {
            AcceptedById = fixture.OwnerId, AcceptedAt = now.AddMonths(-1), PublishedAt = now.AddMonths(-1),
            Version = 1, TermsVersionId = terms.Id, Pdf = [4, 2], Sha256 = new string('a', 64)
        });
        rental.ActivatedAt = now.AddMonths(-1);
        var lineItems = new[] { new ApprovedRentalDevice(new(null, 2, null, MonthlyRentVnd: 150_000), 300_000) };
        rental.SnapshotJson = JsonSerializer.Serialize(new ElectronicRentalRepository.Snapshot("Farm", "", "Owner", null,
            [], [], new ApprovedRentalFarm(1, 300_000, 300_000, lineItems)), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        foreach (var term in rental.Zones)
        {
            term.EndsAt = term.ZoneId == fixture.ZoneAId ? now.AddDays(expiredA ? -1 : 7) : now.AddDays(14);
            term.CropFlexLimitVnd = 23_000;
        }
        rental.RentalContract!.EndAt = now.AddDays(14);
        var typeId = await db.Set<InventoryDevice>().Where(x => x.Id == fixture.ZoneAInventoryDeviceId).Select(x => x.ProductId).SingleAsync();
        await db.Set<InventoryDeviceType>().Where(x => x.Id == typeId).ExecuteUpdateAsync(s => s.SetProperty(x => x.Sku, "RENEW-FIXTURE"));
        await db.Set<ProposalLine>().Where(x => x.ProposalId == rental.ProposalId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.MonthlyRentVnd, 300_000));
        await db.SaveChangesAsync();
    }

    private sealed class RenewalClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class PaymentMock : IPayOsClient
    {
        private PayOsProviderStatus? latest;
        public bool IsConfigured => true;
        public bool Unavailable { get; set; }
        public int Created { get; private set; }
        public int Cancelled { get; private set; }
        public DateTimeOffset Deadline { get; private set; }
        public Task<PayOsLinkResult> CreatePaymentLinkAsync(long orderCode, long amountVnd, string description,
            string token, DateTimeOffset expiresAt, CancellationToken ct)
        {
            Created++;
            Deadline = expiresAt;
            var link = $"renewal-{Created}";
            var url = "https://payos.invalid/" + link;
            latest = new("Pending", 0, link, "", "", orderCode, amountVnd, url);
            return Task.FromResult(new PayOsLinkResult(link, url, "", expiresAt));
        }
        public Task CancelPaymentLinkAsync(long orderCode, CancellationToken ct)
        {
            Cancelled++;
            latest = latest! with { Status = "Cancelled" };
            return Task.CompletedTask;
        }
        public Task<PayOsProviderStatus> GetPaymentStatusAsync(long order, CancellationToken ct) =>
            Unavailable ? throw new TimeoutException() : Task.FromResult(latest!);
        public Task<PayOsVerifiedWebhook> VerifyWebhookAsync(string raw, CancellationToken ct) => throw new NotSupportedException();
        public void Pay(DateTimeOffset paidAt, long? amount = null) => latest = latest! with
        {
            Status = "Paid", AmountPaid = amount ?? latest.AmountVnd, Reference = "verified", TransactionDateTime = paidAt.ToString("O")
        };
    }
}
