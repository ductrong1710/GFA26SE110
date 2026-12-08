using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using ClosedXML.Excel;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Auth;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure;
using FarmMonitoring.Infrastructure.Authentication;
using FarmMonitoring.IntegrationTests;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

if (args.Length != 2) throw new ArgumentException("Expected the frontend directory and Playwright configuration.");
if (Path.GetFullPath(args[1]) != Path.Combine(Path.GetFullPath(args[0]), "playwright.config.js"))
    throw new ArgumentException("Use the repository Playwright configuration for the isolated fixture.");
var source = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION"));
if (source.Host != "127.0.0.1" || source.Port == 5432 || source.Database != "postgres" || source.Username != "auth_test")
    throw new InvalidOperationException("Expected an isolated PostgreSQL cluster.");
Environment.SetEnvironmentVariable("SMARTFARM_TEST_RUN_ID", Guid.NewGuid().ToString("N"));
var mailbox = Environment.GetEnvironmentVariable("E2E_MAILBOX");
if (!Directory.Exists(mailbox)) throw new InvalidOperationException("Run through the disposable PostgreSQL browser harness.");
var serviceClosure = Environment.GetEnvironmentVariable("E2E_SERVICE_CLOSURE_FIXTURE") == "1";
var upgradeBaseline = Environment.GetEnvironmentVariable("E2E_UPGRADE_BASELINE");
var incidents = upgradeBaseline is not null || serviceClosure || Environment.GetEnvironmentVariable("E2E_INCIDENT_FIXTURE") == "1";
var monitoring = Environment.GetEnvironmentVariable("E2E_MONITORING_FIXTURE") == "1";
var returnVisit = Environment.GetEnvironmentVariable("MF03_RETURN_VISIT_FIXTURE") == "1";
var publicConsultation = Environment.GetEnvironmentVariable("E2E_PUBLIC_CONSULTATION_FIXTURE") == "1";
var siteVisitUi = Environment.GetEnvironmentVariable("E2E_SITE_VISIT_UI_FIXTURE") == "1";
var balance = Environment.GetEnvironmentVariable("B942_BALANCE_FIXTURE") == "1";
var deposit = Environment.GetEnvironmentVariable("B942_DEPOSIT_FIXTURE") == "1";
var farmScenario = Environment.GetEnvironmentVariable("B942_FARM_FIXTURE") == "1"
    ? new OnlineConsultationReportTests() : null;
await using var factory = farmScenario?.BrowserFixtureFactory ?? new ApiFactory
{
    InitialMigration = upgradeBaseline is null ? null : UpgradeRehearsal.PreviousMigration,
    EnableFarmRentalTesting = publicConsultation,
    SeedAccountDomain = incidents ? "example.test" : "example.com",
    SeedAccounts = incidents || monitoring || balance || deposit || returnVisit, EmailObserver = message =>
    {
        if (message.MessageIdPrefix != "account-setup") return;
        var file = Path.Combine(mailbox!, $"setup-{message.NotificationId:D8}.eml");
        File.WriteAllText(file + ".tmp", $"To: {message.Recipient}\nContent-Type: text/plain; charset=utf-8\n\n{message.Body}");
        File.Move(file + ".tmp", file);
    }
};
await factory.InitializeAsync();
var adminEmail = factory.SeedAccounts ? factory.SeedAdminEmail : "paid-browser-admin@example.test";
var adminPassword = factory.SeedAccounts ? "Test-password-123!" : Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
if (!factory.SeedAccounts)
{
    await using var seedScope = factory.Services.CreateAsyncScope();
    await seedScope.ServiceProvider.GetRequiredService<DevelopmentAdminSeeder>().SeedAsync(adminEmail, adminPassword, default);
}
var database = new NpgsqlConnectionStringBuilder(factory.ConnectionString).Database!;
var reprice = Environment.GetEnvironmentVariable("E2E_REPRICE_FIXTURE") == "1";
var rejectFirstCheckout = reprice && Environment.GetEnvironmentVariable("E2E_ADJUST_FIXTURE") == "1";
var clockFile = Path.Combine(mailbox!, "workflow-clock.txt");
File.WriteAllText(clockFile, "");
var clock = new BrowserWorkflowClock(clockFile);
var payOs = new BrowserPayOsMock(rejectFirstCheckout, clock);
var online = Environment.GetEnvironmentVariable("E2E_ONLINE_FIXTURE") == "1";
var freeVisit = Environment.GetEnvironmentVariable("E2E_FREE_VISIT_FIXTURE") == "1";
var notificationScroll = Environment.GetEnvironmentVariable("B942_SCROLL_VERIFY") == "1";
var staffNotices = Environment.GetEnvironmentVariable("B942_STAFF_NOTICES") == "1";
if (notificationScroll || staffNotices) await SeedNotificationInboxAsync(factory.Services, staffNotices);
var incidentSetup = incidents ? await IncidentBrowserFixture.CreateAsync(factory) : null;
var monitoringSetup = monitoring ? await CreateMonitoringFixtureAsync(factory) : null;
var returnSetup = returnVisit ? await new PaidInstallationWorkflowTests(factory).PrepareBrowserReturnVisitAsync() : ((int JobId, string TechnicianEmail)?)null;
var balanceSetup = balance ? await new PaidInstallationWorkflowTests(factory).PrepareBrowserAcceptanceAsync() : ((int JobId, int ContractId)?)null;
IPayOsClient browserProvider = publicConsultation ? PayOsRentalDepositTests.CreateBrowserCheckoutProvider()
    : balance || deposit ? new ExpiringBrowserPayOs(deposit, clock) : payOs;
int? farmContract = null;
string? farmTechnician = null;
if (farmScenario is not null)
{
    await farmScenario.AssignedEngineerCanResubmitAndAdminApprovesWithoutOperationalSideEffects(false, true, "BALANCE");
    await using var farmScope = factory.Services.CreateAsyncScope();
    var farmDb = farmScope.ServiceProvider.GetRequiredService<AppDbContext>();
    var lease = await farmDb.Set<ElectronicRental>().Where(contract => contract.ActivatedAt != null)
        .Select(contract => new { contract.Id, contract.RentalContract!.StartAt }).SingleAsync();
    farmContract = lease.Id;
    if (Environment.GetEnvironmentVariable("E2E_PUBLIC_REPAIR_AUDIT") == "1")
    {
        farmTechnician = await farmDb.Users.Where(user => user.Email.StartsWith("farm-repair-"))
            .Select(user => user.Email).SingleAsync();
        File.WriteAllText(clockFile, lease.StartAt.AddMinutes(1).ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture));
    }
}
var expectedAmount = reprice ? 150_000 : 100_000;
var expectedTariff = reprice ? "TRAVEL-2" : "ROAD-40-65-100-v3";
using var app = factory.WithWebHostBuilder(builder =>
{
    builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["SiteVisitLeadTime:Enabled"] = "true", ["Logging:LogLevel:Default"] = "Warning",
        ["Email:Enabled"] = "true", ["Email:WorkerEnabled"] = "true", ["Email:IntervalSeconds"] = "1",
        ["Email:Host"] = "127.0.0.1", ["Email:FromAddress"] = "farm@example.test",
        ["Email:AllowLoopbackAccountSetup"] = "true", ["Email:ConsultationAppUrl"] = "http://127.0.0.1:5192",
        ["RentalExpiration:Enabled"] = (balance || deposit).ToString(), ["RentalExpiration:IntervalSeconds"] = "1",
        ["MaintenanceScheduler:Enabled"] = "false",
        ["HttpsRedirection:Enabled"] = "false", ["Cors:AllowedOrigins:0"] = "http://127.0.0.1:5192"
    }));
    builder.ConfigureServices(services =>
    {
        services.AddSingleton(browserProvider);
        services.AddSingleton<ISiteVisitRoutingClient>(new BrowserSiteVisitRoute(freeVisit ? 30_000m : 50_000m, reprice));
        services.AddSingleton<TimeProvider>(clock);
        services.AddScoped<ITokenService, BrowserTokenService>();
    });
});
app.UseKestrel(options => options.Listen(IPAddress.Loopback, 5191));
Console.WriteLine($"Paid E2E PostgreSQL 127.0.0.1:{source.Port}/{database}, migration {factory.InitialMigration}");
var runner = new ProcessStartInfo("node") { WorkingDirectory = args[0] };
foreach (var arg in new[] { "node_modules/@playwright/test/cli.js", "test", "--config", args[1], "--reporter", "list",
    "--output", Path.Combine(args[0], ".local", "paid-browser-" + database),
    upgradeBaseline is not null ? "mf03-upgrade.spec.js" : serviceClosure ? "service-closure.spec.js" : incidents ? "incident-sources.spec.js" : farmScenario is not null ? "b942-farm-live.spec.js" :
        returnVisit ? "return-visit-scheduling.spec.js" : publicConsultation ? "public-consultation.spec.js" :
        siteVisitUi ? "site-visit-docker.spec.js" :
        balance ? "b942-balance-live.spec.js" :
        deposit ? "b942-deposit-live.spec.js" :
        monitoring ? "monitoring.spec.js" :
        staffNotices ? "b942-deposit-live.spec.js" :
        notificationScroll ? "b942-notification-scroll-live.spec.js" :
        online ? "online-consultation-postgres.spec.js" : "onsite-rental-report.spec.js" })
    runner.ArgumentList.Add(arg);
runner.Environment["E2E_PAID_FIXTURE"] = "1";
runner.Environment["CONSULTATION_DEV_URL"] = "";
runner.Environment["E2E_TEST_DATABASE"] = database;
runner.Environment["E2E_PAID_CLOCK_FILE"] = clockFile;
runner.Environment["SEED_ADMIN_EMAIL"] = adminEmail;
runner.Environment["SEED_ADMIN_PASSWORD"] = adminPassword;
runner.Environment["E2E_API_URL"] = "http://127.0.0.1:5191";
runner.Environment.Remove("VITE_API_BASE_URL");
runner.Environment["VITE_API_PROXY_TARGET"] = runner.Environment["E2E_API_URL"];
runner.Environment["VITE_LOCAL_HTTPS"] = "false";
if (returnSetup is { } visit)
{
    runner.Environment["MF03_RETURN_JOB"] = visit.JobId.ToString(CultureInfo.InvariantCulture);
    runner.Environment["MF03_RETURN_TECHNICIAN"] = visit.TechnicianEmail;
}
if (publicConsultation)
    runner.Environment["E2E_PUBLIC_INVENTORY_WORKBOOK"] = await PreparePublicInventoryWorkbookAsync(mailbox!, adminEmail, adminPassword);
if (farmContract is int activatedId)
    runner.Environment["B942_FARM_CONTRACT"] = activatedId.ToString(CultureInfo.InvariantCulture);
if (farmTechnician is not null)
    runner.Environment["B943_FARM_TECHNICIAN"] = farmTechnician;
if (balanceSetup is { } acceptance)
{
    runner.Environment["B942_BALANCE_CONTRACT"] = acceptance.ContractId.ToString(CultureInfo.InvariantCulture);
    runner.Environment["B942_ACCEPTANCE_JOB"] = acceptance.JobId.ToString(CultureInfo.InvariantCulture);
}
if (incidentSetup is not null)
{
    var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    runner.Environment["E2E_INCIDENT_CONTEXT"] = JsonSerializer.Serialize(incidentSetup, json);
    if (!serviceClosure && upgradeBaseline is null)
        runner.Environment["E2E_INCIDENT_MAINTENANCE"] = JsonSerializer.Serialize(await incidentSetup.PrepareMaintenanceAsync(factory), json);
}
if (monitoringSetup is not null)
{
    runner.Environment["E2E_MONITORING_TOPOLOGY"] = monitoringSetup;
    runner.Environment["E2E_MONITORING_OWNER"] = "owner@example.com";
    runner.Environment["E2E_MONITORING_OWNER_PASSWORD"] = "Test-password-123!";
}
if (upgradeBaseline is not null)
    return await UpgradeRehearsal.RunAsync(factory, runner, upgradeBaseline, () => app.StartServer());
app.StartServer();
using var browser = Process.Start(runner)!;
await browser.WaitForExitAsync();
if (browser.ExitCode != 0 || serviceClosure || returnVisit || notificationScroll || staffNotices || monitoring || balance || deposit || siteVisitUi || farmScenario is not null)
    return browser.ExitCode;
await using var scope = app.Services.CreateAsyncScope();
var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
if (incidentSetup is not null)
{
    await incidentSetup.VerifyReceiptsAsync(db);
    return 0;
}
if (publicConsultation)
{
    var checkout = await db.Set<PayOsTransaction>().AsNoTracking().SingleAsync(x => x.PaymentType == "RENTAL_DEPOSIT");
    var request = await db.Set<InstallationRequest>().AsNoTracking().SingleAsync(x => x.ProposalId != null);
    if (checkout.PaymentType != "RENTAL_DEPOSIT" || checkout.Status != "SUCCEEDED" ||
        checkout.VerifiedAt is null || checkout.RentalProposalId != request.ProposalId ||
        await db.Set<SiteVisitProposal>().AnyAsync() ||
        !await db.Set<InstallationStockSerial>().AnyAsync(x => x.Report.Job.InstallationRequestId == request.Id &&
            x.Device.DeviceCode == "REPORT-PUBLIC-MF01-01" && x.Report.Status == InstallationStockReportStatus.Approved) ||
        !await db.Set<ElectronicRental>().AnyAsync(x => x.RequestId == request.Id && x.ActivatedAt != null &&
            x.Documents.Any(d => d.AcceptedAt != null && d.RevokedAt == null) &&
            db.Set<PayOsTransaction>().Any(payment => payment.ElectronicRentalId == x.Id &&
                payment.PaymentType == "RENTAL_BALANCE" && payment.Status == "SUCCEEDED" && payment.VerifiedAt != null)))
        throw new InvalidOperationException("Expected verified mock payments and activation on the same public installation request.");
    return 0;
}
if (freeVisit)
{
    var free = await db.Set<SiteVisitProposal>().AsNoTracking().SingleAsync();
    if (free.AmountVnd != 0 || free.ReviewStatus != "APPROVED" || free.ScheduledAt is null ||
        await db.Set<SiteVisitPayment>().AnyAsync() ||
        await db.Set<PayOsTransaction>().AnyAsync(x => x.PaymentType == "SITE_VISIT"))
        throw new InvalidOperationException("The free visit must be approved and scheduled without a PayOS visit payment.");
    return 0;
}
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
var rentalDeposit = await db.Set<RentalDeposit>().AsNoTracking().SingleAsync(d => d.HoldId == hold.Id);
if (rentalOrder.Status != "PENDING" || rentalProposal.Status != ProposalStatus.WAITING_DEPOSIT ||
    hold.Status != RentalStockHoldStatus.Temporary || hold.DeviceProposalId != rentalProposal.Id ||
    rentalOrder.AmountVnd != rentalDeposit.InitialPaymentVnd || payOs.Amounts[rentalOrder.OrderCode] != rentalDeposit.InitialPaymentVnd)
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

static async Task<string> PreparePublicInventoryWorkbookAsync(string directory, string adminEmail, string adminPassword)
{
    using var client = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:5191") };
    using var login = await client.PostAsJsonAsync("/api/auth/login", new { email = adminEmail, password = adminPassword });
    login.EnsureSuccessStatusCode();
    var account = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", account.GetProperty("accessToken").GetString());
    using var template = new MemoryStream(await client.GetByteArrayAsync("/api/admin/inventory/imports/template"));
    using var workbook = new XLWorkbook(template);
    var category = workbook.Worksheet("Danh_Muc");
    category.Cell("A2").Value = "PUBLIC-SENSORS";
    category.Cell("B2").Value = "Cảm biến lắp đặt kiểm thử";
    var products = workbook.Worksheet("San_Pham");
    var serials = workbook.Worksheet("Nhap_Kho_Serial");
    const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=";
    var serialRow = 2;
    var fixtures = new (string Suffix, string Title, string Role, string? Driver, string? Board)[]
    {
        ("PUBLIC-MF01", "DHT11 kiểm thử PUBLIC-MF01", "SENSOR", "DHT11", null),
        ("PUBLIC-MF01-SECOND", "DHT11 kiểm thử PUBLIC-MF01-SECOND", "SENSOR", "DHT11", null),
        ("PUBLIC-MF01-GATEWAY", "Sensor Gateway kiểm thử PUBLIC-MF01-GATEWAY", "SENSOR_GATEWAY", null, "NODEMCU_V2_ESP12E"),
        ("PUBLIC-MF01-UAV", "UAV kiểm thử PUBLIC-MF01", "UAV", null, null),
        ("PUBLIC-MF01-UAV-GATEWAY", "UAV Gateway kiểm thử PUBLIC-MF01", "UAV_GATEWAY", null, null)
    };
    for (var index = 0; index < fixtures.Length; index++)
    {
        var fixture = fixtures[index];
        var row = index + 2;
        var sku = "REPORT-" + fixture.Suffix;
        products.Cell(row, 1).Value = sku;
        products.Cell(row, 2).Value = "PUBLIC-SENSORS";
        products.Cell(row, 3).Value = fixture.Title;
        using var image = new MemoryStream(Convert.FromBase64String(png));
        products.AddPicture(image).MoveTo(products.Cell(row, 4));
        products.Cell(row, 8).Value = "Fixture " + fixture.Role;
        products.Cell(row, 9).Value = fixture.Role;
        if (fixture.Driver is not null) products.Cell(row, 6).Value = fixture.Driver;
        if (fixture.Board is not null) products.Cell(row, 10).Value = fixture.Board;
        for (var unit = 1; unit <= 2; unit++, serialRow++)
        {
            serials.Cell(serialRow, 1).Value = "PUBLIC-RENTAL-XLSX";
            serials.Cell(serialRow, 2).Value = "2026-01-01";
            serials.Cell(serialRow, 3).Value = sku;
            serials.Cell(serialRow, 4).Value = sku + $"-{unit:D2}";
            serials.Cell(serialRow, 5).Value = 25_000;
        }
    }
    var file = Path.Combine(directory, "public-rental-inventory.xlsx");
    workbook.SaveAs(file);
    return file;
}

static async Task<string> CreateMonitoringFixtureAsync(ApiFactory factory)
{
    await using var scope = factory.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var now = DateTimeOffset.UtcNow;
    var farm = new Farm { Name = "Sensor comparison farm", CreatedAt = now };
    var type = new SensorType { Code = "BROWSER-TEMP", Name = "Orchard temperature", Unit = "C" };
    var gateway = new Gateway { Code = "MONITOR-GATEWAY", Name = "Monitoring gateway",
        GatewayType = GatewayTypes.Uav, Status = "ONLINE", CreatedAt = now };
    var devices = new[] { (Code: "SOUTH-1", Value: 21, ZoneName: "South orchard"),
        (Code: "NORTH-1", Value: 27, ZoneName: "North orchard") }
        .Select(sample => new { sample.Value, Node = new SensorNode
        {
            DeviceCode = sample.Code, Name = sample.Code + " thermometer", Status = "ONLINE", CreatedAt = now,
            Zone = new Zone { Name = sample.ZoneName, Farm = farm, CreatedAt = now }
        }}).ToArray();
    db.Gateways.Add(gateway);
    db.SensorChannels.AddRange(devices.Select(device => new SensorChannel
    {
        SensorNode = device.Node, SensorType = type, ChannelCode = "temperature", Name = "Temperature", CreatedAt = now
    }));
    await db.SaveChangesAsync();
    await factory.AssignFarmAsync(farm.Id, "owner@example.com");
    await factory.SeedRentalAsync(farm.Id, null, gateway.Id);
    foreach (var device in devices)
        await factory.SeedSensorGatewayRegistrationAsync(farm.Id, device.Node.Id, gateway.Id);
    return JsonSerializer.Serialize(new
    {
        farm = new { id = farm.Id }, type = new { id = type.Id },
        gateway = new { id = gateway.Id, code = gateway.Code },
        devices = devices.Select(device => new
        {
            id = device.Node.Id, code = device.Node.DeviceCode, value = device.Value, zoneName = device.Node.Zone.Name
        })
    });
}

static async Task SeedNotificationInboxAsync(IServiceProvider services, bool staffNotices)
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
        if (staffNotices && alias is not ("engineer" or "technician")) continue;
        var role = await db.Roles.SingleAsync(x => x.Name == roleName);
        var account = new User { Email = $"{(staffNotices ? "staff" : "scroll")}-{alias}@example.test", FullName = "Tài khoản kiểm thử",
            IsActive = true, CreatedAt = now };
        account.PasswordHash = passwords.Hash(account, "Test-password-123!");
        account.UserRoles.Add(new UserRole { RoleId = role.Id });
        for (var i = 1; i <= (staffNotices ? 1 : 35); i++)
            db.Notifications.Add(new Notification { User = account, Channel = NotificationChannel.WEB,
                Status = i % 5 == 0 ? NotificationStatus.READ : NotificationStatus.UNREAD,
                CreatedAt = now.AddHours(i > 27 ? -3 : -36).AddMinutes(i * 2),
                Subject = staffNotices ? "Nhắc kiểm tra hồ sơ" : $"{kinds[(i - 1) % kinds.Length]} #{i}",
                Message = "Hồ sơ HĐ-42 · 115,500 VNĐ · hạn 2026-12-05 15:31:54Z. Mở hồ sơ: /api/internal" });
    }
    await db.SaveChangesAsync();
}

sealed class BrowserSiteVisitRoute(decimal distance, bool asymmetric) : ISiteVisitRoutingClient
{
    public Task<SiteVisitRoute> FindAsync(SiteVisitCoordinates origin, SiteVisitCoordinates destination, CancellationToken ct) =>
        origin.Latitude == 13m
            ? throw new FarmMonitoring.Application.Common.BusinessRuleException("Test return route unavailable.")
            : Task.FromResult(new SiteVisitRoute(asymmetric && origin.Latitude == 10.25m ? 55_000m : distance,
                3600m, [[origin.Longitude, origin.Latitude], [destination.Longitude, destination.Latitude]]));
}

sealed class BrowserWorkflowClock(string path) : TimeProvider
{
    public override DateTimeOffset GetUtcNow()
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(file);
        return long.TryParse(reader.ReadToEnd(), NumberStyles.None, CultureInfo.InvariantCulture, out var timestamp)
            ? DateTimeOffset.FromUnixTimeMilliseconds(timestamp)
            : DateTimeOffset.UtcNow;
    }
}

// Keep signed session lifetimes on the real clock while the workflow advances through scheduled events.
sealed class BrowserTokenService(IOptions<JwtOptions> options) : ITokenService
{
    private readonly JwtTokenService tokens = new(options);
    public AccessTokenResult CreateAccessToken(User user, DateTimeOffset now) => tokens.CreateAccessToken(user, DateTimeOffset.UtcNow);
    public RefreshTokenMaterial CreateRefreshToken(DateTimeOffset now) => tokens.CreateRefreshToken(now);
    public string HashRefreshToken(string token) => tokens.HashRefreshToken(token);
}

sealed class BrowserPayOsMock(bool rejectFirstCheckout, TimeProvider clock) : IPayOsClient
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
            clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
    public Task CancelPaymentLinkAsync(long orderCode, CancellationToken ct)
    {
        if (!rentalStatuses.TryUpdate(orderCode, "Cancelled", "Pending"))
            throw new InvalidOperationException("Expected a pending rental checkout.");
        return Task.CompletedTask;
    }

    public Task<PayOsVerifiedWebhook> VerifyWebhookAsync(string rawJson, CancellationToken ct) =>
        throw new InvalidOperationException("This browser fixture uses reconciliation.");
}

sealed class ExpiringBrowserPayOs(bool deposit, TimeProvider clock) : IPayOsClient
{
    private sealed record Order(long Amount, DateTimeOffset ExpiresAt, bool CreationFailed);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, Order> orders = new();
    private int created;
    private int expiryTimeout;
    public bool IsConfigured => true;
    private static string Link(long order) => $"browser-link-{order}";
    private static string Url(long order) => $"https://checkout.invalid/{Link(order)}";

    public Task<PayOsLinkResult> CreatePaymentLinkAsync(long orderCode, long amountVnd, string description,
        string token, DateTimeOffset deadline, CancellationToken ct)
    {
        var sequence = Interlocked.Increment(ref created);
        var expiration = clock.GetUtcNow().AddSeconds(sequence == 1 ? 32 : deposit ? 27 : 16);
        var order = new Order(amountVnd, expiration < deadline ? expiration : deadline, deposit && sequence == 3);
        if (!orders.TryAdd(orderCode, order)) throw new InvalidOperationException("Duplicate mock checkout order.");
        if (order.CreationFailed) throw new TimeoutException("The deposit mock lost the checkout response.");
        return Task.FromResult(new PayOsLinkResult(Link(orderCode), Url(orderCode), "mock-pay-" + orderCode, order.ExpiresAt));
    }

    public Task<PayOsProviderStatus> GetPaymentStatusAsync(long orderCode, CancellationToken ct)
    {
        var order = orders[orderCode];
        var expired = order.ExpiresAt <= clock.GetUtcNow();
        if (deposit && expired && !order.CreationFailed && Interlocked.CompareExchange(ref expiryTimeout, 1, 0) == 0)
            throw new TimeoutException("The deposit mock delayed the first expiry reconciliation.");
        return Task.FromResult(new PayOsProviderStatus(order.CreationFailed ? "Failed" : expired ? "Expired" : "Pending",
            0, order.CreationFailed ? "" : Link(orderCode), "", "", orderCode, order.Amount, order.CreationFailed ? "" : Url(orderCode)));
    }

    public Task CancelPaymentLinkAsync(long orderCode, CancellationToken ct)
    {
        orders[orderCode] = orders[orderCode] with { ExpiresAt = clock.GetUtcNow() };
        return Task.CompletedTask;
    }

    public Task<PayOsVerifiedWebhook> VerifyWebhookAsync(string json, CancellationToken ct) =>
        throw new InvalidOperationException("These browser scenarios use provider reconciliation.");
}
