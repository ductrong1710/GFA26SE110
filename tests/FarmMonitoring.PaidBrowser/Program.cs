using System.Diagnostics;
using System.Globalization;
using System.Net;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.IntegrationTests;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

if (args.Length != 2) throw new ArgumentException("Expected the frontend directory and Playwright configuration.");
var source = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION"));
if (source.Host != "127.0.0.1" || source.Port == 5432 || source.Database != "postgres" || source.Username != "auth_test")
    throw new InvalidOperationException("Expected an isolated PostgreSQL cluster.");
await using var factory = new ApiFactory { SeedAccounts = false };
await factory.InitializeAsync();
var database = new NpgsqlConnectionStringBuilder(factory.ConnectionString).Database!;
var reprice = Environment.GetEnvironmentVariable("E2E_REPRICE_FIXTURE") == "1";
var rejectFirstCheckout = reprice && Environment.GetEnvironmentVariable("E2E_ADJUST_FIXTURE") == "1";
var payOs = new BrowserPayOsMock(rejectFirstCheckout);
var online = Environment.GetEnvironmentVariable("E2E_ONLINE_FIXTURE") == "1";
var notificationScroll = Environment.GetEnvironmentVariable("B942_SCROLL_VERIFY") == "1";
if (notificationScroll) await SeedNotificationInboxAsync(factory.Services);
var expectedAmount = reprice ? 150_000 : 100_000;
var expectedTariff = reprice ? "TRAVEL-2" : "ROAD-40-65-100-v3";
using var app = factory.WithWebHostBuilder(builder =>
{
    builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["SiteVisitLeadTime:Enabled"] = "true", ["Logging:LogLevel:Default"] = "Warning",
        ["Email:Enabled"] = "false", ["MaintenanceScheduler:Enabled"] = "false"
    }));
    builder.ConfigureServices(services =>
    {
        services.AddSingleton<IPayOsClient>(payOs);
        services.AddSingleton<ISiteVisitRoutingClient>(new FiftyKmRoute(reprice));
    });
});
app.UseKestrel(options => options.Listen(IPAddress.Loopback, 5191));
app.StartServer();
Console.WriteLine($"Paid E2E PostgreSQL 127.0.0.1:{source.Port}/{database}, migration {factory.InitialMigration}");
var runner = new ProcessStartInfo("node") { WorkingDirectory = args[0] };
foreach (var arg in new[] { "node_modules/@playwright/test/cli.js", "test", "--config", args[1], "--reporter", "list",
    "--output", Path.Combine(args[0], ".local", "paid-browser-" + database),
    notificationScroll ? "b942-notification-scroll-live.spec.js" : online ? "online-consultation-postgres.spec.js" : "onsite-rental-report.spec.js" })
    runner.ArgumentList.Add(arg);
runner.Environment["E2E_PAID_FIXTURE"] = "1";
runner.Environment["E2E_TEST_DATABASE"] = database;
using var browser = Process.Start(runner)!;
await browser.WaitForExitAsync();
if (browser.ExitCode != 0 || notificationScroll) return browser.ExitCode;
await using var scope = app.Services.CreateAsyncScope();
var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
if (online)
{
    var checkout = await db.Set<PayOsTransaction>().SingleAsync();
    if (checkout.PaymentType != "RENTAL_DEPOSIT" || checkout.Status != "PENDING" ||
        !payOs.Amounts.TryGetValue(checkout.OrderCode, out var amount) || amount != checkout.AmountVnd)
        throw new InvalidOperationException("Expected one pending rental checkout from the PayOS mock.");
    return 0;
}
var proposals = await db.Set<SiteVisitProposal>().AsNoTracking().OrderBy(p => p.Revision).ToArrayAsync();
if (proposals.Length != 2) throw new InvalidOperationException("Expected one submitted proposal and one reschedule.");
var previous = proposals[0];
var proposal = proposals[1];
var transactions = await db.Set<PayOsTransaction>().AsNoTracking().OrderBy(p => p.Id).ToArrayAsync();
var orders = transactions.Where(x => x.PaymentType == "SITE_VISIT").ToArray();
var rentalOrders = transactions.Where(x => x.PaymentType == "RENTAL_DEPOSIT").ToArray();
var adjustmentExpected = Environment.GetEnvironmentVariable("B0671_ONSITE_ADJUSTMENT") == "1";
if (adjustmentExpected)
{
    if (rentalOrders.Length != 2 || rentalOrders[0].Status != "CANCELLED" ||
        !await db.DeviceProposals.AnyAsync(p => p.Id == rentalOrders[0].RentalProposalId && p.Status == ProposalStatus.SUPERSEDED))
        throw new InvalidOperationException("Expected one superseded rental checkout and one new checkout.");
}
else if (rentalOrders.Length != 1)
    throw new InvalidOperationException("Expected one rental checkout.");
var rentalOrder = rentalOrders[^1];
var rentalProposal = await db.Set<DeviceProposal>().AsNoTracking().SingleAsync(p => p.Id == rentalOrder.RentalProposalId);
var hold = await db.Set<RentalStockHold>().AsNoTracking().SingleAsync(h => h.Id == rentalOrder.RentalStockHoldId);
var deposit = await db.Set<RentalDeposit>().AsNoTracking().SingleAsync(d => d.HoldId == hold.Id);
if (rentalOrder.Status != "PENDING" || rentalProposal.Status != ProposalStatus.WAITING_DEPOSIT ||
    hold.Status != RentalStockHoldStatus.Temporary || hold.DeviceProposalId != rentalProposal.Id ||
    rentalOrder.AmountVnd != deposit.InitialPaymentVnd || payOs.Amounts[rentalOrder.OrderCode] != deposit.InitialPaymentVnd)
    throw new InvalidOperationException("The rental deposit must have its own checkout and stock hold.");
if (orders.Length != (rejectFirstCheckout ? 3 : 2)) throw new InvalidOperationException("Unexpected payment order count.");
if (rejectFirstCheckout && (orders[0].Status != "FAILED" || orders[0].AmountVnd != expectedAmount || orders[0].ProposalId != previous.Id))
    throw new InvalidOperationException("Rejected order did not preserve its original amount and proposal.");
var first = orders[^2];
var order = orders[^1];
var receipt = await db.Set<SiteVisitPayment>().AsNoTracking().SingleAsync();
if (proposal.AmountVnd != expectedAmount || proposal.Revision != 2 || previous.Revision != 1 || previous.AmountVnd != expectedAmount ||
    previous.RouteSnapshotJson != proposal.RouteSnapshotJson || previous.PricingSnapshotJson != proposal.PricingSnapshotJson ||
    first.ProposalId != previous.Id || first.Status != "EXPIRED" || proposal.WorkStatus != "COMPLETED" ||
    proposal.TariffVersion != expectedTariff || order.AmountVnd != expectedAmount || order.Status != "SUCCEEDED" ||
    order.ProposalId != proposal.Id || receipt.PaidAmountVnd != expectedAmount || receipt.ProposalId != proposal.Id ||
    receipt.PayOsTransactionId != order.Id || payOs.Amounts.Count != transactions.Length || orders.Any(attempt => payOs.Amounts[attempt.OrderCode] != expectedAmount))
    throw new InvalidOperationException("The paid snapshot, checkout amount, or receipt links did not match.");
Console.WriteLine($"PASS: expired order retained, one {expectedAmount} VND receipt linked to revision 2, trip completed.");
return 0;

static async Task SeedNotificationInboxAsync(IServiceProvider services)
{
    await using var scope = services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var passwords = scope.ServiceProvider.GetRequiredService<IPasswordService>();
    var now = DateTimeOffset.UtcNow;
    var kinds = new[] { "Nhắc hạn thanh toán", "Đặt cọc hết hạn", "Cần đối soát",
        "Đã thanh toán", "Phân công nhiệm vụ", "Nghiệm thu hồ sơ", "Nhắc kiểm tra hồ sơ" };
    foreach (var (alias, roleName) in new[] { ("admin", RoleNames.FarmAdministrator), ("engineer", RoleNames.FarmEngineer),
        ("technician", RoleNames.Technician), ("owner", RoleNames.FarmOwner) })
    {
        var role = await db.Roles.SingleAsync(x => x.Name == roleName);
        var account = new User { Email = $"scroll-{alias}@example.test", FullName = "Tài khoản kiểm thử",
            IsActive = true, CreatedAt = now };
        account.PasswordHash = passwords.Hash(account, "Test-password-123!");
        account.UserRoles.Add(new UserRole { RoleId = role.Id });
        for (var i = 1; i <= 35; i++)
            db.Notifications.Add(new Notification { User = account, Channel = NotificationChannel.WEB,
                Status = i % 5 == 0 ? NotificationStatus.READ : NotificationStatus.UNREAD,
                CreatedAt = now.AddHours(i > 27 ? -3 : -36).AddMinutes(i * 2), Subject = $"{kinds[(i - 1) % kinds.Length]} #{i}",
                Message = "Hồ sơ HĐ-42 · 115,500 VNĐ · hạn 2026-12-05 15:31:54Z. Mở hồ sơ: /api/internal" });
    }
    await db.SaveChangesAsync();
}

sealed class FiftyKmRoute(bool asymmetric) : ISiteVisitRoutingClient
{
    public Task<SiteVisitRoute> FindAsync(SiteVisitCoordinates origin, SiteVisitCoordinates destination, CancellationToken ct) =>
        origin.Latitude == 13m
            ? throw new FarmMonitoring.Application.Common.BusinessRuleException("Test return route unavailable.")
            : Task.FromResult(new SiteVisitRoute(asymmetric && origin.Latitude == 10.25m ? 55_000m : 50_000m,
                3600m, [[origin.Longitude, origin.Latitude], [destination.Longitude, destination.Latitude]]));
}

sealed class BrowserPayOsMock(bool rejectFirstCheckout) : IPayOsClient
{
    public bool IsConfigured => true;
    public System.Collections.Concurrent.ConcurrentDictionary<long,long> Amounts { get; } = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, string> rentalStatuses = new();
    private int reconciliations;
    private long rejectedOrder;
    private static string Link(long order) => $"test-paid-{order}";
    public Task<PayOsLinkResult> CreatePaymentLinkAsync(long orderCode, long amountVnd, string description,
        string publicStatusToken, DateTimeOffset expiresAt, CancellationToken ct)
    {
        if (description.StartsWith("TCDT-", StringComparison.Ordinal)) rentalStatuses[orderCode] = "Pending";
        if (!Amounts.TryAdd(orderCode, amountVnd)) throw new InvalidOperationException("Duplicate provider call.");
        if (rejectFirstCheckout && Interlocked.CompareExchange(ref rejectedOrder, orderCode, 0) == 0)
            throw new PayOS.Exceptions.ApiException(400, "FIXTURE", "Amount exceeds the test channel limit.",
                new Dictionary<string, object>());
        return Task.FromResult(new PayOsLinkResult(Link(orderCode), "https://checkout.invalid/test", "test-qr", expiresAt));
    }
    public Task<PayOsProviderStatus> GetPaymentStatusAsync(long orderCode, CancellationToken ct) =>
        rentalStatuses.TryGetValue(orderCode, out var status)
            ? Task.FromResult(new PayOsProviderStatus(status, 0, Link(orderCode), "", "", orderCode, Amounts[orderCode], "https://checkout.invalid/test"))
            : orderCode == Interlocked.Read(ref rejectedOrder)
            ? Task.FromResult(new PayOsProviderStatus("Failed", 0, Link(orderCode), "", ""))
            : Interlocked.Increment(ref reconciliations) == 1
            ? Task.FromResult(new PayOsProviderStatus("Expired", 0, Link(orderCode), "", ""))
            : Task.FromResult(new PayOsProviderStatus("Paid", Amounts[orderCode], Link(orderCode), "TEST-PAID",
            DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
    public Task CancelPaymentLinkAsync(long orderCode, CancellationToken ct)
    {
        if (!rentalStatuses.TryUpdate(orderCode, "Cancelled", "Pending"))
            throw new InvalidOperationException("Expected a pending rental checkout.");
        return Task.CompletedTask;
    }

    public Task<PayOsVerifiedWebhook> VerifyWebhookAsync(string rawJson, CancellationToken ct) =>
        throw new InvalidOperationException("This browser fixture uses reconciliation.");
}
