using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public static class InstallationBrowserFixture
{
    public static Task RunAsync(Action<IWebHostBuilder, int, HttpClient> configure, Func<int, Task> wait) =>
        OnlineConsultationReportTests.RunInstallationSandboxAsync(configure, wait);
}

public sealed class OnlineConsultationReportTests : IAsyncLifetime
{
    private sealed class ReceiptMailbox : IEmailSender
    {
        public List<EmailMessage> Messages { get; } = [];
        public Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            Messages.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed record LegacyProposal(int Id, int? RentalMonths, int? SourceReportId, string Status);

    private readonly ApiFactory factory = new() { EnableFarmRentalTesting = true };

    public ApiFactory BrowserFixtureFactory => factory;

    // Only the interactive test executable supplies this hook. The xUnit paths run unchanged.
    private Func<int, HttpClient, Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>, Task>? sandbox;

    internal static async Task RunInstallationSandboxAsync(Action<IWebHostBuilder, int, HttpClient> configure, Func<int, Task> wait)
    {
        var scenario = new OnlineConsultationReportTests();
        await using var ownedFactory = scenario.BrowserFixtureFactory;
        await scenario.InitializeAsync();
        scenario.sandbox = async (jobId, device, host) =>
        {
            await using var app = host.WithWebHostBuilder(builder => configure(builder, jobId, device));
            app.UseKestrel(options => options.Listen(IPAddress.Loopback, 5191));
            app.StartServer();
            await wait(jobId);
        };
        await scenario.AssignedEngineerCanResubmitAndAdminApprovesWithoutOperationalSideEffects(false, true, null);
    }

    public async Task InitializeAsync()
    {
        await factory.InitializeAsync();
        await RentalTemplateFixture.SeedAsync(factory);
    }
    public Task DisposeAsync() => factory.DisposeAsync().AsTask();

    internal static OnlineReportContent CompleteFixture(OnlineReportContent content) => content with
    {
        Crop = "Cà phê", Description = "Vườn đang sinh trưởng", MonitoringNeeds = "Theo dõi độ ẩm",
        RequestedInstallationAt = DateTimeOffset.UtcNow.AddDays(5),
        Zones = content.Zones.Select(zone => zone with { Crop = "Cà phê", Growth = "Ra hoa",
            Description = "Khu canh tác", CropCondition = "Sinh trưởng bình thường", Notes = "Không có" }).ToArray()
    };
    private async Task<HttpClient> Login(string email, Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>? testFactory = null)
    {
        var client = testFactory is ApiFactory isolated ? isolated.CreateApiClient()
            : testFactory?.CreateClient() ?? factory.CreateApiClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" });
        var data = await Read(response);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", data.GetProperty("accessToken").GetString());
        return client;
    }

    private async Task RefreshAuthorization(HttpClient client, string email)
    {
        using var fresh = await Login(email);
        client.DefaultRequestHeaders.Authorization = fresh.DefaultRequestHeaders.Authorization;
    }

    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);
        using var document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("data").Clone();
    }

    [Fact]
    public async Task AdminListShowsReportSenderWhenDifferentFromAssignedEngineer()
    {
        using var admin = await Login("admin@example.com");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var engineer = await db.Users.SingleAsync(user => user.Email == "engineer@example.com");
        var submittedAt = DateTimeOffset.UtcNow;
        var sender = new User { Email = "survey-sender@example.com", FullName = "Người gửi khảo sát", CreatedAt = submittedAt };
        db.Users.Add(sender);
        await db.SaveChangesAsync();

        var lead = new Consultation { EngineerId = engineer.Id, CustomerName = "Khách kiểm thử", FarmLocation = "Hà Nội",
            Status = ConsultationStatus.IN_PROGRESS, CreatedAt = submittedAt };
        lead.History.Add(new ConsultationHistory { Action = ConsultationAction.SURVEY_REPORT_SUBMITTED,
            Status = lead.Status, UserId = sender.Id, CreatedAt = submittedAt });
        db.Consultations.Add(lead);
        await db.SaveChangesAsync();
        db.Set<OnlineConsultationReport>().Add(new OnlineConsultationReport { ConsultationId = lead.Id,
            EngineerId = engineer.Id, Revision = 1, Version = 1, Status = OnlineReportStatus.Pending,
            CreatedAt = submittedAt, SubmittedAt = submittedAt, ContentJson = "{}" });
        await db.SaveChangesAsync();

        var queue = await Read(await admin.GetAsync("/api/consultations?pendingOnlineReview=true&pageSize=100"));
        var row = Assert.Single(queue.EnumerateArray(), item => item.GetProperty("id").GetInt32() == lead.Id);
        Assert.Equal(engineer.FullName, row.GetProperty("engineerName").GetString());
        Assert.Equal(sender.FullName, row.GetProperty("onlineReportSubmittedByName").GetString());
        Assert.Equal(lead.FarmLocation, row.GetProperty("farmLocation").GetString());
    }

    [Theory]
    [InlineData(false, false, null)]
    [InlineData(true, false, null)]
    [InlineData(true, true, null)]
    [InlineData(false, true, null)]
    [InlineData(false, true, "BALANCE")]
    [InlineData(false, true, "PREPAID")]
    [InlineData(false, true, "MISMATCH")]
    [InlineData(false, true, null, true)]
    [InlineData(false, true, null, true, true)]
    [InlineData(false, true, null, true, false, true)]
    [InlineData(false, true, null, false, false, true)]
    public async Task AssignedEngineerCanResubmitAndAdminApprovesWithoutOperationalSideEffects(bool onlineCheckout, bool farmDevices,
        string? verifyActivation, bool linkFromStock = false, bool groundTest = false, bool sampleTest = false)
    {
        var paymentProvider = new PayOsRentalDepositTests.AdjustedCheckoutProvider();
        using var paymentHost = verifyActivation is null ? null : factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<IPayOsClient>(paymentProvider)));
        using var admin = await Login("admin@example.com", paymentHost);
        if (verifyActivation == "PREPAID")
        {
            await RentalTemplateFixture.ChangeRateAsync(admin, 10000);
        }
        using var engineer = await Login("engineer@example.com");
        using var visitor = factory.CreateApiClient();
        var email = $"online-report-{Guid.NewGuid():N}@example.com";
        await Read(await factory.CreateFixtureUserAsync(admin,
            new { email, fullName = "Unassigned engineer", password = "Test-password-123!", roles = new[] { "FarmEngineer" } }));
        using var other = await Login(email);

        var receipt = await Read(await visitor.PostAsJsonAsync("/api/consultations", new
        {
            customerName = "Khách tư vấn", phone = "0901234567", email = farmDevices && !onlineCheckout ? "owner@example.com" : "online-customer@example.com",
            farmLocation = "Cần Thơ", farmArea = 3, cropType = "Cà phê", preferredChannel = "ONLINE",
            serviceNeed = "Theo dõi độ ẩm", content = "Trang trại cần tư vấn"
        }));
        var id = receipt.GetProperty("id").GetInt32();
        var lead = $"/api/consultations/{id}";
        var path = lead + "/online-report";
        await ConsultationTestAssignment.AssignAsync(admin, engineer, lead);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var sensorCount = await db.Set<SensorNode>().CountAsync();
        var allocationCount = await db.Set<InstallationDeviceAllocation>().CountAsync();
        var farmCount = await db.Set<Farm>().CountAsync();
        var userCount = await db.Users.CountAsync();
        var zone = new OnlineReportZone(Guid.NewGuid(), "Zone A", "Cà phê", 1, null, "Dốc nhẹ", null, null, "UNKNOWN",
            null, null, null, null, "Theo dõi mùa khô", null, null, "UNVERIFIED", null,
            DeviceRecommendations: [await ImportTestProduct(admin, farmDevices && !onlineCheckout ? 6 : 2)], RentalMonths: 3);
        var content = new OnlineReportContent("Vườn A", "Cần Thơ", 3, "ha", "Cà phê", null, null, null,
            "CUSTOMER", new FarmMonitoring.Application.Features.Farms.BoundaryPolygon("Polygon",
                [[[106.8, 10.7], [106.81, 10.7], [106.8, 10.71]]]), null, null,
            [zone, zone with { Key = Guid.NewGuid(), Name = "Zone B", RentalMonths = 6, Monitoring = ["LIGHT"] }]);
        content = CompleteFixture(content);
        zone = content.Zones[0];

        if (farmDevices)
        {
            var uav = await ImportTestProduct(admin, title: "Installation UAV");
            var gateway = await ImportTestProduct(admin, title: "Raspberry Pi UAV Gateway");
            foreach (var (item, role) in new[] { (uav, "UAV"), (gateway, "UAV_GATEWAY") })
            {
                var type = await db.PublicContent.Where(product => product.Id == item.PublicContentId)
                    .Select(product => product.InventoryDeviceTypeId).SingleAsync();
                await db.Set<InventoryDeviceType>().Where(device => device.Id == type)
                    .ExecuteUpdateAsync(update => update.SetProperty(device => device.DeploymentRole, role)
                        .SetProperty(device => device.MeasurementsJson, "[]"));
            }

            var landing = new ProposedUavLandingPoint(Guid.NewGuid(), uav.PublicContentId!.Value, 10.704m, 106.804m);
            var mount = new ProposedUavGatewayMount(gateway.PublicContentId!.Value, landing.Key);
            var checkPlacement = !onlineCheckout;
            if (checkPlacement)
            {
                var sensorGateway = await ImportTestProduct(admin, verifyActivation is null && !linkFromStock ? 3 : 4, "NodeMCU Sensor Gateway");
                var gatewayType = await db.PublicContent.Where(product => product.Id == sensorGateway.PublicContentId)
                    .Select(product => product.InventoryDeviceTypeId).SingleAsync();
                await db.Set<InventoryDeviceType>().Where(device => device.Id == gatewayType)
                    .ExecuteUpdateAsync(update => update.SetProperty(device => device.DeploymentRole, "SENSOR_GATEWAY")
                        .SetProperty(device => device.MeasurementsJson, "[]"));
                var zoneA = content.Zones[0] with
                {
                    Boundary = new BoundaryPolygon("Polygon", [[[106.801, 10.701], [106.804, 10.701], [106.801, 10.704], [106.801, 10.701]]]),
                    DeviceRecommendations = [content.Zones[0].DeviceRecommendations![0] with { Quantity = 3 }, sensorGateway with { Quantity = 2 }]
                };
                var zoneB = content.Zones[1] with
                {
                    Boundary = new BoundaryPolygon("Polygon", [[[106.805, 10.701], [106.808, 10.701], [106.805, 10.703], [106.805, 10.701]]]),
                    DeviceRecommendations = [content.Zones[1].DeviceRecommendations![0], sensorGateway],
                };
                var sensorProductId = zoneA.DeviceRecommendations[0].PublicContentId!.Value;
                var gatewayProductId = sensorGateway.PublicContentId!.Value;
                if (linkFromStock)
                {
                    var probeType = await db.PublicContent.Where(p => p.Id == sensorProductId).Select(p => p.InventoryDeviceTypeId).SingleAsync();
                    await db.Set<InventoryDeviceType>().Where(t => t.Id == probeType)
                        .ExecuteUpdateAsync(u => u.SetProperty(t => t.DriverCode, "SOIL_MOISTURE").SetProperty(t => t.DeploymentRole, "SENSOR"));
                }
                content = content with { Zones = [zoneA, zoneB], DevicePoints =
                [
                    new(Guid.NewGuid(), zoneA.Key, sensorProductId, 10.7015m, 106.8015m),
                    new(Guid.NewGuid(), zoneA.Key, sensorProductId, 10.702m, 106.8015m),
                    new(Guid.NewGuid(), zoneA.Key, sensorProductId, 10.7015m, 106.802m),
                    new(Guid.NewGuid(), zoneB.Key, sensorProductId, 10.7015m, 106.8055m),
                    new(Guid.NewGuid(), zoneA.Key, gatewayProductId, 10.7012m, 106.8012m),
                    new(Guid.NewGuid(), zoneA.Key, gatewayProductId, 10.7025m, 106.8012m),
                    new(Guid.NewGuid(), zoneB.Key, gatewayProductId, 10.7012m, 106.806m)
                ] };
                if (verifyActivation is not null)
                {
                    var zoneC = zoneB with
                    {
                        Key = Guid.NewGuid(), Name = "Zone C", RentalMonths = 9,
                        Boundary = new BoundaryPolygon("Polygon", [[[106.801, 10.705], [106.803, 10.705], [106.801, 10.707], [106.801, 10.705]]])
                    };
                    content = content with { Zones = [.. content.Zones, zoneC], DevicePoints =
                        [.. content.DevicePoints!,
                            new(Guid.NewGuid(), zoneC.Key, sensorProductId, 10.7055m, 106.8015m),
                            new(Guid.NewGuid(), zoneC.Key, gatewayProductId, 10.7052m, 106.8012m)] };
                }
            }
            var saved = await Read(await engineer.PutAsJsonAsync(path + "/draft",
                new SaveOnlineReport(0, content with
                {
                    FarmDevices = checkPlacement ? new([uav, gateway], [landing], [mount]) : new([uav, gateway], [], [])
                })));
            var submitVersion = new OnlineReportVersion(saved.GetProperty("version").GetInt32());
            int? plannedGatewayType = null;
            if (checkPlacement)
            {
                var sensorProduct = content.Zones[0].DeviceRecommendations![0].PublicContentId;
                var gatewayProduct = content.Zones[0].DeviceRecommendations![1].PublicContentId;
                var sensorType = await db.PublicContent.Where(product => product.Id == sensorProduct)
                    .Select(product => product.InventoryDeviceTypeId).SingleAsync();
                plannedGatewayType = await db.PublicContent.Where(product => product.Id == gatewayProduct)
                    .Select(product => product.InventoryDeviceTypeId).SingleAsync();
                var inventoryTypes = db.Set<InventoryDeviceType>();
                var sensorSku = inventoryTypes.Where(type => type.Id == sensorType);
                var roleBefore = await sensorSku.Select(type => type.DeploymentRole).SingleAsync();
                await sensorSku.ExecuteUpdateAsync(update => update.SetProperty(type => type.DriverCode, "SOIL_MOISTURE")
                    .SetProperty(type => type.DeploymentRole, "SENSOR"));
                var gatewaySku = inventoryTypes.Where(type => type.Id == plannedGatewayType);
                await gatewaySku.ExecuteUpdateAsync(update => update.SetProperty(type => type.SensorBoardCode, "NODEMCU_V2_ESP12E"));
                using var overCapacity = await engineer.PostAsJsonAsync(path + "/submit", submitVersion);
                Assert.Equal(HttpStatusCode.BadRequest, overCapacity.StatusCode);
                Assert.Contains("ANALOG", await overCapacity.Content.ReadAsStringAsync());
                await sensorSku.ExecuteUpdateAsync(update => update.SetProperty(type => type.DriverCode, (string?)null)
                    .SetProperty(type => type.DeploymentRole, roleBefore));
                await gatewaySku.ExecuteUpdateAsync(update => update.SetProperty(type => type.SensorBoardCode, (string?)null));
            }
            var submitted = await Read(await engineer.PostAsJsonAsync(path + "/submit", submitVersion));
            var farm = submitted.GetProperty("content").GetProperty("farmDevices");
            Assert.Equal(verifyActivation is null ? 6 : 9, farm.GetProperty("pricing").GetProperty("rentalMonths").GetInt32());
            Assert.Equal(verifyActivation is null ? 144000m : 216000m, farm.GetProperty("pricing").GetProperty("rentalTotalVnd").GetDecimal());
            if (checkPlacement)
                Assert.Equal(landing.Key, farm.GetProperty("gatewayMounts")[0].GetProperty("uavLandingPointKey").GetGuid());
            else
                Assert.Equal(0, farm.GetProperty("gatewayMounts").GetArrayLength());
            var review = new ReviewOnlineReport(submitted.GetProperty("version").GetInt32(), true, null);
            if (checkPlacement)
            {
                var gatewaySku = db.Set<InventoryDeviceType>().Where(type => type.Id == plannedGatewayType);
                await gatewaySku.ExecuteUpdateAsync(update => update.SetProperty(type => type.SensorBoardCode, "NODEMCU_V2_ESP12E"));
                using var staleHardware = await admin.PostAsJsonAsync(path + "/review", review);
                Assert.Equal(HttpStatusCode.Conflict, staleHardware.StatusCode);
                Assert.Contains("profile board", await staleHardware.Content.ReadAsStringAsync());
                await gatewaySku.ExecuteUpdateAsync(update => update.SetProperty(type => type.SensorBoardCode, (string?)null));
            }
            var checkoutMailbox = new ReceiptMailbox();
            using var standardHost = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                services.AddSingleton(new FarmRentalTestingOptions(false));
                services.AddSingleton<IPayOsClient>(paymentProvider);
                services.AddSingleton<IEmailSender>(checkoutMailbox);
            }));
            using var standardAdmin = await Login("admin@example.com", standardHost);
            await Read(await standardAdmin.PostAsJsonAsync(path + "/review", review));
            Assert.Equal(HttpStatusCode.Conflict, (await standardAdmin.PostAsJsonAsync(path + "/review", review)).StatusCode);
            var checkoutEmail = Assert.Single(checkoutMailbox.Messages);
            Assert.Equal(onlineCheckout ? "online-customer@example.com" : "owner@example.com", checkoutEmail.Recipient);
            Assert.Contains("Installation UAV", checkoutEmail.HtmlBody);
            Assert.Contains("Zone B", checkoutEmail.HtmlBody);
            Assert.Contains("Giá/tháng", checkoutEmail.HtmlBody);
            Assert.Contains("Thanh toán đặt cọc", checkoutEmail.HtmlBody);
            var plan = await db.DeviceProposals.Include(proposal => proposal.Lines).SingleAsync(proposal => proposal.ConsultationId == id);
            Assert.Equal(2, plan.Lines.Count(line => line.EquipmentScope == "FARM" && line.SurveyZoneId is null));
            Assert.Equal(verifyActivation is not null ? 6 : checkPlacement ? 4 : 2, plan.Lines.Count(line => line.EquipmentScope == "ZONE" && line.SurveyZoneId.HasValue));
            var hold = await db.Set<RentalStockHold>().Include(row => row.Lines).SingleAsync(row => row.DeviceProposalId == plan.Id);
            Assert.Equal(verifyActivation is not null ? new[] { 1, 1, 4, 5 } : checkPlacement ? new[] { 1, 1, 3, 4 } : new[] { 1, 1, 2 }, hold.Lines.Select(line => line.Quantity).Order());
            var amount = await db.Set<RentalDeposit>().SingleAsync(row => row.HoldId == hold.Id);
            Assert.Equal(verifyActivation is not null ? 756000 : checkPlacement ? 468000 : 252000, amount.RentalVnd);
            Assert.Equal(0, amount.CropFlexFeeVnd);
            Assert.Equal(verifyActivation == "PREPAID" ? 756000 : verifyActivation is not null ? 226800 : checkPlacement ? 140400 : 75600, amount.InitialPaymentVnd);
            Assert.Equal(verifyActivation == "PREPAID" ? 0 : verifyActivation is not null ? 529200 : checkPlacement ? 327600 : 176400, amount.RemainingVnd);
            var adminId = await db.Users.Where(user => user.Email == "admin@example.com").Select(user => user.Id).SingleAsync();
            await using var paymentScope = factory.Services.CreateAsyncScope();
            var checkoutService = new PayOsService(paymentScope.ServiceProvider.GetRequiredService<IPayOsRepository>(),
                paymentProvider, new PayOsRentalDepositTests.Actor(adminId), TimeProvider.System);
            // Approval runs on the standard host. Create the payment attempt on the isolated payment fixture.
            var checkout = Assert.IsType<PayOsCheckout>(await checkoutService.CheckoutRentalDepositAsync(id, plan.Id, default));
            var callback = JsonSerializer.Serialize(new PayOsVerifiedWebhook(true, "00", checkout.OrderCode, amount.InitialPaymentVnd,
                checkout.PaymentLinkId, "farm-rental-payment", DateTimeOffset.UtcNow.AddHours(7).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)));
            if (paymentHost is null)
            {
                await checkoutService.WebhookAsync(callback, default);
                await checkoutService.WebhookAsync(callback, default);
            }
            else
            {
                using var payOs = paymentHost.CreateClient();
                for (var repeat = 0; repeat < 2; repeat++)
                    Assert.Equal(HttpStatusCode.OK, (await payOs.PostAsync("/api/payments/payos/webhook",
                        new StringContent(callback, System.Text.Encoding.UTF8, "application/json"))).StatusCode);
            }
            var mailbox = new ReceiptMailbox();
            var receiptDelivery = new FarmMonitoring.Infrastructure.BackgroundJobs.RentalPaymentEmailService(db, mailbox, new(), TimeProvider.System);
            await receiptDelivery.DeliverReceiptsAsync(default);
            await receiptDelivery.DeliverReceiptsAsync(default);
            var receiptEmail = Assert.Single(mailbox.Messages);
            Assert.Equal(onlineCheckout ? "online-customer@example.com" : "owner@example.com", receiptEmail.Recipient);
            Assert.Contains(amount.InitialPaymentVnd.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN")), receiptEmail.Body);
            var contract = await db.Set<ElectronicRental>().AsNoTracking().SingleAsync(row => row.ProposalId == plan.Id);
            Assert.Null(contract.ActivatedAt);
            Assert.Equal(amount.RemainingVnd, contract.BalanceVnd);
            using var snapshot = JsonDocument.Parse(contract.SnapshotJson);
            Assert.Equal(2, snapshot.RootElement.GetProperty("farmEquipment").GetProperty("devices").GetArrayLength());
            Assert.Equal(RentalStockHoldStatus.Confirmed, await db.Set<RentalStockHold>().Where(row => row.Id == hold.Id).Select(row => row.Status).SingleAsync());
            var ownerEmail = onlineCheckout ? "online-customer@example.com" : "owner@example.com";
            var existingPassword = await db.Users.Where(user => user.Email == ownerEmail).Select(user => user.PasswordHash).SingleOrDefaultAsync();
            Assert.NotNull(contract.RequestId);
            var dossierPath = $"/api/installation-dossiers/{plan.Id}/confirm-paid";
            var request = new ConfirmPaidDossier(plan.Revision);
            var dossier = await Read(await admin.PostAsJsonAsync(dossierPath, request));
            var requestId = dossier.GetProperty("installationRequestId").GetInt32();
            var repeated = await Read(await admin.PostAsJsonAsync(dossierPath, request));
            Assert.Equal(requestId, repeated.GetProperty("installationRequestId").GetInt32());
            var owner = await db.Users.AsNoTracking().Include(user => user.UserRoles).ThenInclude(role => role.Role)
                .SingleAsync(user => user.Email == ownerEmail);
            Assert.Equal("FarmOwner", Assert.Single(owner.UserRoles).Role.Name);
            if (!onlineCheckout) Assert.Equal(existingPassword, owner.PasswordHash);
            Assert.Equal(owner.Id, await db.InstallationRequests.Where(row => row.Id == requestId).Select(row => row.OwnerId).SingleAsync());
            var assignmentPath = $"/api/electronic-rentals/assignment/{requestId}";
            var assignment = await Read(await admin.GetAsync(assignmentPath));
            Assert.False(assignment.GetProperty("canAssign").GetBoolean());
            var mail = new PasswordTests.Mailbox();
            using var recoveryFactory = factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Email:Enabled"] = "true", ["Email:Host"] = "localhost", ["Email:FromAddress"] = "test@example.test"
                }));
                builder.ConfigureServices(services => services.AddSingleton<IEmailSender>(mail));
            });
            using var ownerClient = onlineCheckout ? recoveryFactory.CreateClient() : await Login(ownerEmail);
            if (onlineCheckout)
            {
                Assert.Equal(HttpStatusCode.OK, (await ownerClient.PostAsJsonAsync("/api/auth/forgot-password", new { email = ownerEmail })).StatusCode);
                Assert.True(await mail.Received.WaitAsync(TimeSpan.FromSeconds(5)));
                var token = PasswordTests.RecoveryCode(Assert.Single(mail.Messages));
                Assert.Equal(6, token.Length);
                const string password = "FarmOwner-recovery-test-456!";
                Assert.Equal(HttpStatusCode.OK, (await ownerClient.PostAsJsonAsync("/api/auth/reset-password", new { email = ownerEmail, token, newPassword = password })).StatusCode);
                var account = await Read(await ownerClient.PostAsJsonAsync("/api/auth/login", new { email = ownerEmail, password }));
                ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", account.GetProperty("accessToken").GetString());
            }
            using var outsider = onlineCheckout ? await Login("owner@example.com") : null;
            var pinnedTerms = await db.Set<RentalDeposit>().Where(d => d.HoldId == amount.HoldId)
                .Select(d => d.TermsVersionId).SingleAsync();
            Assert.NotNull(pinnedTerms);
            await RentalTemplateFixture.ChangeRateAsync(admin, amount.RateBps == 4000 ? 4500 : 4000);
            var endpoint = await PaidInstallationWorkflowTests.PublishAndSignAsync(admin, ownerClient, requestId, outsider ?? other,
                onlineCheckout ? HttpStatusCode.NotFound : HttpStatusCode.Forbidden);
            var signed = await Read(await ownerClient.GetAsync(endpoint));
            Assert.Equal(pinnedTerms, signed.GetProperty("document").GetProperty("termsVersionId").GetInt32());
            Assert.Equal(2, signed.GetProperty("snapshot").GetProperty("farmEquipment").GetProperty("devices").GetArrayLength());
            Assert.True((await Read(await admin.GetAsync(assignmentPath))).GetProperty("canAssign").GetBoolean());
            if (checkPlacement) await IssueFarmStockAsync(requestId, db, verifyActivation is null ? null : paymentProvider, verifyActivation == "MISMATCH", linkFromStock, groundTest, sampleTest);
            if (sandbox is not null) return;
            var activation = await db.Set<ElectronicRental>().Where(row => row.Id == contract.Id).Select(row => row.ActivatedAt).SingleAsync();
            Assert.Equal(verifyActivation is not null, activation.HasValue);
            return;
        }

        if (onlineCheckout)
        {
            var saved = await Read(await engineer.PutAsJsonAsync(path + "/draft", new SaveOnlineReport(0, content)));
            var submitted = await Read(await engineer.PostAsJsonAsync(path + "/submit",
                new OnlineReportVersion(saved.GetProperty("version").GetInt32())));
            var reportId = submitted.GetProperty("id").GetInt32();
            var version = submitted.GetProperty("version").GetInt32();
            var adminId = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
            await using var paymentScope = factory.Services.CreateAsyncScope();
            var repo = paymentScope.ServiceProvider.GetRequiredService<IPayOsRepository>();
            var provider = new PayOsRentalDepositTests.AdjustedCheckoutProvider();
            var actor = new PayOsRentalDepositTests.Actor(adminId);
            var payOs = new PayOsService(repo, provider, actor, TimeProvider.System);
            var reviewer = new OnlineReportService(paymentScope.ServiceProvider.GetRequiredService<IOnlineReportRepository>(), actor);
            await reviewer.ReviewAsync(id, new ReviewOnlineReport(version, true, null), default);
            var completed = await Read(await admin.GetAsync(lead));
            Assert.True(completed.GetProperty("engineerTaskCompleted").GetBoolean());
            Assert.False(completed.GetProperty("canAssignNormally").GetBoolean());
            Assert.Equal(HttpStatusCode.Conflict, (await admin.GetAsync(lead + "/assignment-candidates")).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(lead + "/assign", new
            { engineerId = 999999, expectedEngineerId = completed.GetProperty("engineerId").GetInt32() })).StatusCode);
            var plan = await db.DeviceProposals.AsNoTracking().SingleAsync(x => x.ConsultationId == id);
            Assert.Equal(reportId, plan.SourceReportId);
            var booking = await db.Set<RentalStockHold>().AsNoTracking().Include(x => x.Lines).SingleAsync(x => x.DeviceProposalId == plan.Id);
            Assert.Equal(RentalStockHoldStatus.Temporary, booking.Status);
            Assert.Equal(2, Assert.Single(booking.Lines).Quantity);
            Assert.Null(booking.ExpiresAt);
            Assert.False(await db.Set<PayOsTransaction>().AnyAsync(x => x.RentalProposalId == plan.Id));
            await payOs.CheckoutRentalDepositAsync(id, plan.Id, default);
            var order = await db.Set<PayOsTransaction>().AsNoTracking().SingleAsync(x => x.RentalProposalId == plan.Id);
            var deposit = await db.Set<RentalDeposit>().AsNoTracking().SingleAsync(x => x.HoldId == booking.Id);
            Assert.Equal(108000, deposit.RentalVnd);
            Assert.Equal(0, deposit.CropFlexFeeVnd);
            Assert.Equal(32400, order.AmountVnd);
            var paymentDetails = await Read(await admin.GetAsync(lead + $"/proposals/{plan.Id}/deposit-payment/details"));
            Assert.Equal(order.OrderCode, paymentDetails.GetProperty("currentCheckout").GetProperty("orderCode").GetInt64());
            Assert.Equal(order.AmountVnd, paymentDetails.GetProperty("depositOverview").GetProperty("initialPaymentVnd").GetInt64());
            var callback = JsonSerializer.Serialize(new PayOsVerifiedWebhook(true, "00", order.OrderCode, order.AmountVnd,
                order.PaymentLinkId!, "b0671-online", DateTimeOffset.UtcNow.AddHours(7).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)));
            await payOs.WebhookAsync(callback, default);
            await payOs.WebhookAsync(callback, default);
            Assert.Equal(ProposalStatus.SUBMITTED, await db.DeviceProposals.Where(x => x.Id == plan.Id).Select(x => x.Status).SingleAsync());
            Assert.Equal(RentalStockHoldStatus.Confirmed, await db.Set<RentalStockHold>().Where(x => x.DeviceProposalId == plan.Id)
                .Select(x => x.Status).SingleAsync());
            Assert.Equal("SUCCEEDED", await db.Set<PayOsTransaction>().Where(x => x.RentalProposalId == plan.Id).Select(x => x.Status).SingleAsync());
            Assert.Equal(1, provider.Creates);
            return;
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync(path + "/draft", new SaveOnlineReport(0, content))).StatusCode);
        var geometryPoints = new[] {
            new FieldBoundaryPoint(106.8, 10.7, "DRAWN", Sequence: 1, Id: "farm-p1"),
            new FieldBoundaryPoint(106.81, 10.7, "DRAWN", Sequence: 2, Id: "farm-p2"),
            new FieldBoundaryPoint(106.8, 10.71, "DRAWN", Sequence: 3, Id: "farm-p3"),
        };
        var simulation = geometryPoints.Select(point => point with
        {
            Source = "SIMULATED", Accuracy = 5, CollectedAt = DateTimeOffset.UtcNow
        }).ToArray();
        var forbiddenWorkspace = new OnlineReportDraftEditor(BoundaryEdit: new FieldBoundaryDraft("farm", simulation));
        var closedBoundary = content.Boundary! with { Coordinates = [[[106.8, 10.7], [106.81, 10.7], [106.8, 10.71], [106.8, 10.7]]] };
        Assert.Equal(HttpStatusCode.BadRequest, (await engineer.PutAsJsonAsync(path + "/draft",
            new SaveOnlineReport(0, content with { Boundary = closedBoundary, DraftEditor = forbiddenWorkspace }))).StatusCode);
        content = content with { FieldPoints = geometryPoints, BoundaryMethod = "DRAWN" };
        var workspace = new OnlineReportDraftEditor(
            Zone: zone with { Name = "Zone đang nhập", RentalMonths = null,
                DeviceRecommendations = [zone.DeviceRecommendations![0] with { Quantity = 6 }] },
            CreatingZone: true, Map: new OnlineReportDraftMap("farm", false, [[106.8, 10.7], [106.81, 10.71]]));
        var partial = await Read(await engineer.PutAsJsonAsync(path + "/draft",
            new SaveOnlineReport(0, content with { FarmName = "", Zones = [], DraftStep = 1, DraftEditor = workspace })));
        var partialVersion = partial.GetProperty("version").GetInt32();
        using var signedInAgain = await Login("engineer@example.com");
        var reopenedPartial = (await Read(await signedInAgain.GetAsync(path)))[0].GetProperty("content");
        Assert.Equal(0, reopenedPartial.GetProperty("zones").GetArrayLength());
        Assert.Equal(2, reopenedPartial.GetProperty("draftEditor").GetProperty("map").GetProperty("points").GetArrayLength());
        Assert.True(reopenedPartial.GetProperty("draftEditor").GetProperty("creatingZone").GetBoolean());
        Assert.Equal(6, reopenedPartial.GetProperty("draftEditor").GetProperty("zone")
            .GetProperty("deviceRecommendations")[0].GetProperty("quantity").GetInt32());
        await using (var draftScope = factory.Services.CreateAsyncScope())
        {
            var draftDb = draftScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var reportId = partial.GetProperty("id").GetInt32();
            var persisted = await draftDb.Set<OnlineConsultationReport>().AsNoTracking().SingleAsync(report => report.Id == reportId);
            using var json = JsonDocument.Parse(persisted.ContentJson);
            Assert.Equal(6, json.RootElement.GetProperty("draftEditor").GetProperty("zone")
                .GetProperty("deviceRecommendations")[0].GetProperty("quantity").GetInt32());
        }
        Assert.Equal(HttpStatusCode.BadRequest,
            (await engineer.PostAsJsonAsync(path + "/submit", new OnlineReportVersion(partialVersion))).StatusCode);
        var draft = await Read(await engineer.PutAsJsonAsync(path + "/draft",
            new SaveOnlineReport(partialVersion, content with { DraftStep = 1, DraftSavedAt = DateTimeOffset.UnixEpoch })));
        Assert.Equal(partial.GetProperty("id").GetInt32(), draft.GetProperty("id").GetInt32());
        var draftVersion = draft.GetProperty("version").GetInt32();
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PutAsJsonAsync(path + "/draft", new SaveOnlineReport(0, content))).StatusCode);
        var opened = (await Read(await engineer.GetAsync(path)))[0];
        Assert.Equal("farm-p1", opened.GetProperty("content").GetProperty("fieldPoints")[0].GetProperty("id").GetString());
        var openedContent = opened.GetProperty("content");
        Assert.Equal(1, openedContent.GetProperty("draftStep").GetInt32());
        Assert.True(openedContent.GetProperty("draftSavedAt").GetDateTimeOffset() > DateTimeOffset.UnixEpoch);
        Assert.Equal(draft.GetProperty("content").GetProperty("draftSavedAt").GetDateTimeOffset(),
            openedContent.GetProperty("draftSavedAt").GetDateTimeOffset());
        Assert.Equal(zone.Key, opened.GetProperty("content").GetProperty("zones")[0].GetProperty("key").GetGuid());
        var productId = zone.DeviceRecommendations![0].PublicContentId;
        var product = db.PublicContent.Where(x => x.Id == productId);
        var inventoryTypeId = (await product.Select(x => x.InventoryDeviceTypeId).SingleAsync())!.Value;
        Assert.True(await db.Database.SqlQueryRaw<bool>("""
            SELECT EXISTS (
                SELECT 1 FROM pg_indexes
                WHERE schemaname = current_schema() AND tablename = 'public_content'
                  AND indexname = 'IX_public_content_inventory_device_type_id'
                  AND indexdef LIKE 'CREATE UNIQUE INDEX % (inventory_device_type_id)'
            ) AS "Value"
            """).SingleAsync());
        var stock = db.Set<InventoryDevice>().Where(x => x.ProductId == inventoryTypeId);
        var serials = stock.Select(x => x.DeviceCode);
        var movementCount = await db.Set<StockMovement>().CountAsync(x => serials.Contains(x.Device.DeviceCode));
        var failedDeviceId = await stock.OrderBy(x => x.Id).Select(x => x.Id).FirstAsync();
        var failedDevice = stock.Where(x => x.Id == failedDeviceId);
        await failedDevice.ExecuteUpdateAsync(update => update.SetProperty(x => x.Status, InventoryDeviceStatus.Damaged));
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(path + "/submit", new OnlineReportVersion(draftVersion))).StatusCode);
        await failedDevice.ExecuteUpdateAsync(update => update.SetProperty(x => x.Status, InventoryDeviceStatus.Available));
        await product.ExecuteUpdateAsync(update => update.SetProperty(x => x.AllowRental, false));
        Assert.Equal(HttpStatusCode.BadRequest, (await engineer.PostAsJsonAsync(path + "/submit", new OnlineReportVersion(draftVersion))).StatusCode);
        await product.ExecuteUpdateAsync(update => update.SetProperty(x => x.AllowRental, true));
        var pending = await Read(await engineer.PostAsJsonAsync(path + "/submit", new OnlineReportVersion(draftVersion)));
        var pendingVersion = pending.GetProperty("version").GetInt32();
        Assert.Equal("Pending", pending.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(path + "/submit", new OnlineReportVersion(pendingVersion))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PutAsJsonAsync(path + "/draft", new SaveOnlineReport(pendingVersion, content))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsJsonAsync(path + "/review", new ReviewOnlineReport(pendingVersion, true, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(path + "/review", new ReviewOnlineReport(pendingVersion, false, null))).StatusCode);
        var queue = await Read(await admin.GetAsync("/api/consultations?pendingOnlineReview=true&pageSize=100"));
        Assert.Contains(queue.EnumerateArray(), item => item.GetProperty("id").GetInt32() == id);
        var returned = await Read(await admin.PostAsJsonAsync(path + "/review", new ReviewOnlineReport(pendingVersion, false, "Bổ sung ghi chú.")));
        Assert.Equal("Returned", returned.GetProperty("status").GetString());
        var reportJson = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var legacyJson = System.Text.Json.Nodes.JsonNode.Parse(returned.GetProperty("content").GetRawText())!;
        foreach (var legacyZone in legacyJson["zones"]!.AsArray())
            foreach (var item in legacyZone!["deviceRecommendations"]!.AsArray())
                item!.AsObject().Remove("inventoryDeviceTypeId");
        var returnedId = returned.GetProperty("id").GetInt32();
        await db.Set<OnlineConsultationReport>().Where(x => x.Id == returnedId)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.ContentJson, legacyJson.ToJsonString()));
        var reopenedLegacy = (await Read(await engineer.GetAsync(path)))[0].GetProperty("content")
            .Deserialize<OnlineReportContent>(reportJson)!;
        Assert.Null(reopenedLegacy.Zones[0].DeviceRecommendations![0].InventoryDeviceTypeId);
        var second = await Read(await engineer.PutAsJsonAsync(path + "/draft", new SaveOnlineReport(
            returned.GetProperty("version").GetInt32(), reopenedLegacy with { Notes = "Ghi chú bổ sung", Zones = [reopenedLegacy.Zones[0] with { RentalMonths = 5 }, reopenedLegacy.Zones[1] with { RentalMonths = 7 }] })));
        Assert.Equal(2, second.GetProperty("revision").GetInt32());
        var savedVersion = second.GetProperty("version").GetInt32();
        foreach (var invalidMonths in new[] { 0, -1, 13 })
        {
            var invalidContent = reopenedLegacy with { Zones = [reopenedLegacy.Zones[0] with { RentalMonths = invalidMonths }] };
            Assert.Equal(HttpStatusCode.BadRequest, (await engineer.PutAsJsonAsync(path + "/draft",
                new SaveOnlineReport(savedVersion, invalidContent))).StatusCode);
        }
        var fractional = JsonSerializer.SerializeToNode(new SaveOnlineReport(savedVersion, reopenedLegacy), reportJson)!;
        fractional["content"]!["zones"]![0]!["rentalMonths"] = 1.5;
        Assert.Equal(HttpStatusCode.BadRequest, (await engineer.PutAsJsonAsync(path + "/draft", fractional)).StatusCode);
        await product.ExecuteUpdateAsync(update => update.SetProperty(x => x.EstimatedMonthlyRentVnd, 13000m));
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(path + "/submit",
            new OnlineReportVersion(second.GetProperty("version").GetInt32()))).StatusCode);
        await product.ExecuteUpdateAsync(update => update.SetProperty(x => x.EstimatedMonthlyRentVnd, 12000m));
        pending = await Read(await engineer.PostAsJsonAsync(path + "/submit", new OnlineReportVersion(second.GetProperty("version").GetInt32())));
        var approvalVersion = pending.GetProperty("version").GetInt32();
        await failedDevice.ExecuteUpdateAsync(update => update.SetProperty(x => x.Status, InventoryDeviceStatus.Damaged));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/review",
            new ReviewOnlineReport(approvalVersion, true, null))).StatusCode);
        await failedDevice.ExecuteUpdateAsync(update => update.SetProperty(x => x.Status, InventoryDeviceStatus.Available));
        await product.ExecuteUpdateAsync(update => update.SetProperty(x => x.EstimatedMonthlyRentVnd, 14000m));
        await db.Set<InventoryDeviceType>().Where(x => x.Id == inventoryTypeId)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.MeasurementsJson, "[\"Độ pH\"]")
                .SetProperty(x => x.Title, "Thiết bị đã đổi tên")
                .SetProperty(x => x.TechnicalSpecifications, "Thông số mới"));
        var approvedSourceId = pending.GetProperty("id").GetInt32();
        var reportRows = db.Set<OnlineConsultationReport>().Where(row => row.Id == approvedSourceId);
        var original = await reportRows.Select(row => row.ContentJson).SingleAsync();
        var submittedContent = JsonSerializer.Deserialize<OnlineReportContent>(original, reportJson)!;
        var malformed = submittedContent with
        {
            Zones = submittedContent.Zones.Select(zone => zone with { EstimatedRentalTotalVnd = 1 }).ToArray()
        };
        await reportRows.ExecuteUpdateAsync(update => update.SetProperty(row => row.ContentJson, JsonSerializer.Serialize(malformed, reportJson)));
        var priorSurveyCount = await db.FarmSurveys.CountAsync(x => x.ConsultationId == id);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/review", new ReviewOnlineReport(approvalVersion, true, null))).StatusCode);
        Assert.Equal(OnlineReportStatus.Pending, await reportRows.Select(row => row.Status).SingleAsync());
        Assert.Equal(priorSurveyCount, await db.FarmSurveys.CountAsync(x => x.ConsultationId == id));
        Assert.False(await db.DeviceProposals.AnyAsync(x => x.ConsultationId == id));
        await reportRows.ExecuteUpdateAsync(update => update.SetProperty(row => row.ContentJson, original));

        var approval = new ReviewOnlineReport(approvalVersion, true, null);
        var concurrent = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => admin.PostAsJsonAsync(path + "/review", approval)));
        Assert.Single(concurrent, result => result.StatusCode == HttpStatusCode.Conflict);
        var approved = await Read(Assert.Single(concurrent, result => result.IsSuccessStatusCode));
        var history = await Read(await admin.GetAsync(path));
        Assert.Equal("Approved", approved.GetProperty("status").GetString());
        var plans = approved.GetProperty("content").GetProperty("zones");
        Assert.Equal(5, plans[0].GetProperty("rentalMonths").GetInt32());
        Assert.Equal(7, plans[1].GetProperty("rentalMonths").GetInt32());
        Assert.Equal(84000m, plans[1].GetProperty("estimatedRentalTotalVnd").GetDecimal());
        Assert.Equal(12000m, plans[0].GetProperty("deviceRecommendations")[0].GetProperty("monthlyRentVnd").GetDecimal());
        var recommendation = plans[0].GetProperty("deviceRecommendations")[0];
        Assert.Equal(inventoryTypeId, recommendation.GetProperty("inventoryDeviceTypeId").GetInt32());
        Assert.Equal(productId!.Value, recommendation.GetProperty("publicContentId").GetInt32());
        Assert.Equal("Soil monitor", recommendation.GetProperty("productName").GetString());
        Assert.Equal("Thông số cảm biến kiểm thử", recommendation.GetProperty("technicalSpecifications").GetString());
        Assert.Equal(1, recommendation.GetProperty("quantity").GetInt32());
        Assert.Equal("soil_moisture", Assert.Single(JsonSerializer.Deserialize<string[]>(recommendation.GetProperty("measurementsJson").GetString()!)!));
        Assert.Equal(2, await stock.CountAsync(x => x.Status == InventoryDeviceStatus.Available));
        Assert.Equal(movementCount, await db.Set<StockMovement>().CountAsync(x => serials.Contains(x.Device.DeviceCode)));
        var proposal = await db.DeviceProposals.AsNoTracking().Include(x => x.Lines).SingleAsync(x => x.ConsultationId == id);
        Assert.Equal(approvedSourceId, proposal.SourceReportId);
        Assert.Equal(approved.GetProperty("revision").GetInt32(), proposal.SourceReportRevision);
        Assert.Equal(ProposalStatus.WAITING_DEPOSIT, proposal.Status);
        Assert.Null(proposal.DepositConfirmedAt);
        Assert.Null(proposal.RentalMonths);
        Assert.InRange((submittedContent.RequestedInstallationAt!.Value - proposal.RequestedInstallationAt!.Value).Ticks, 0, 9);
        var proposalPath = lead + "/proposals/" + proposal.Id;
        var details = await Read(await admin.GetAsync(proposalPath));
        Assert.Equal(144000m, details.GetProperty("rentalTotalVnd").GetDecimal());
        var mappedZones = details.GetProperty("zones").EnumerateArray().ToArray();
        Assert.Equal(submittedContent.Zones.Select(zone => zone.Key), mappedZones.Select(zone => zone.GetProperty("sourceZoneKey").GetGuid()));
        Assert.Equal(proposal.Lines.Select(line => line.SurveyZoneId).Order(),
            mappedZones.Select(zone => (int?)zone.GetProperty("surveyZoneId").GetInt32()).Order());
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(proposalPath + "/confirm-plan", new ProposalConfirmationRequest("test"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(proposalPath + "/confirm-deposit", new ProposalConfirmationRequest("test"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(lead + "/proposals",
            new ProposalRequest(proposal.Revision, proposal.SurveyId, 3, DateTimeOffset.UtcNow.AddDays(5), null,
                [new(proposal.Lines[0].SurveyZoneId!.Value, "Legacy device", 1, "North", productId)]))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsync(proposalPath + "/submit-installation", null)).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync($"/api/installation-dossiers/{proposal.Id}/submit",
            new DossierSubmissionRequest(proposal.Revision, "B05.1 API guard",
                [new("image/png", "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=")],
                new("Test customer", "b051-guard@example.com")))).StatusCode);

        var recovery = path + "/" + approvedSourceId + "/materialize-rental";
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsync(recovery, null)).StatusCode);
        // Simulate the schema-73 data shape using the original survey, report and snapshot.
        await db.Set<RentalDeposit>().Where(deposit => deposit.Hold.DeviceProposalId == proposal.Id).ExecuteDeleteAsync();
        await db.Set<RentalStockHoldLine>().Where(line => line.Hold.DeviceProposalId == proposal.Id).ExecuteDeleteAsync();
        await db.Set<RentalStockHold>().Where(hold => hold.DeviceProposalId == proposal.Id).ExecuteDeleteAsync();
        await db.Set<ProposalLine>().Where(line => line.ProposalId == proposal.Id).ExecuteDeleteAsync();
        await db.DeviceProposals.Where(row => row.Id == proposal.Id).ExecuteDeleteAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(recovery, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(recovery, null)).StatusCode);
        var recovered = await db.DeviceProposals.AsNoTracking().SingleAsync(row => row.SourceReportId == approvedSourceId);
        Assert.Equal(proposal.SurveyId, recovered.SurveyId);
        Assert.Equal(proposal.ApprovedRentalZonesJson, recovered.ApprovedRentalZonesJson);
        Assert.Equal(original, await reportRows.Select(row => row.ContentJson).SingleAsync());
        Assert.Equal(2, history.GetArrayLength());
        Assert.Equal("Returned", history[1].GetProperty("status").GetString());
        Assert.Null(history[1].GetProperty("content").Deserialize<OnlineReportContent>(reportJson)!
            .Zones[0].DeviceRecommendations![0].InventoryDeviceTypeId);
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PutAsJsonAsync(path + "/draft", new SaveOnlineReport(approved.GetProperty("version").GetInt32(), content))).StatusCode);
        Assert.Equal(farmCount, await db.Set<Farm>().CountAsync());
        Assert.Equal(userCount, await db.Users.CountAsync());
        Assert.Equal(sensorCount, await db.Set<SensorNode>().CountAsync());
        Assert.Equal(allocationCount, await db.Set<InstallationDeviceAllocation>().CountAsync());
        Assert.False(await db.Set<SiteVisitProposal>().AnyAsync(x => x.ConsultationId == id));
        Assert.False(await db.Set<InstallationRequest>().AnyAsync(x => x.Proposal.ConsultationId == id));
    }

    [Theory]
    [InlineData("ONLINE", "Approved", false, true)]
    [InlineData("WAITING_RETURN", "Approved", false, false)]
    [InlineData("COMPLETED", "Pending", false, false)]
    [InlineData("COMPLETED", "Returned", false, false)]
    [InlineData("COMPLETED", "Approved", false, true)]
    [InlineData("LEGACY", "Approved", true, true)]
    [InlineData("LEGACY", "Approved", false, false)]
    public async Task EngineerCompletionWithoutRentalProposal(string work, string reportStatus, bool legacy, bool expected)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var repository = scope.ServiceProvider.GetRequiredService<IConsultationRepository>();
        var engineer = await db.Users.Where(x => x.Email == "engineer@example.com").Select(x => x.Id).SingleAsync();
        var at = new DateTimeOffset(2026, 11, legacy ? 26 : 29, 0, 0, 0, TimeSpan.Zero);
        var lead = new Consultation { CustomerName = "Task fixture", Phone = "0901234567",
            FarmLocation = "Test", ServiceNeed = "Survey", Content = "Fixture", CreatedAt = at,
            Status = ConsultationStatus.IN_PROGRESS, EngineerId = engineer };
        db.Add(lead);
        await db.SaveChangesAsync();
        db.Set<OnlineConsultationReport>().Add(new() { ConsultationId = lead.Id, EngineerId = engineer,
            Revision = 1, Version = 1, Status = Enum.Parse<OnlineReportStatus>(reportStatus), ContentJson = "{}", CreatedAt = at });
        if (work != "ONLINE")
        {
            var planned = work != "LEGACY";
            db.Set<SiteVisitProposal>().Add(new() { ConsultationId = lead.Id, ReviewStatus = "APPROVED",
                WorkStatus = planned ? work : "COMPLETED", Revision = 1, CreatedAt = at, CreatedBy = engineer,
                ScheduledAt = at, ProposedAt = at, DepartedAt = at, ArrivedAt = at, SurveyStartedAt = at, SurveyCompletedAt = at,
                SurveyDurationMinutes = planned ? 60 : null, ReturnDurationSeconds = planned ? 3600 : null,
                ExpectedReturnAt = planned ? at.AddHours(2) : null,
                ReturnStartedAt = work == "COMPLETED" ? at : null,
                ReturnedAt = work == "COMPLETED" ? at.AddHours(1) : null });
            if (!planned)
                lead.History.Add(new() { Action = ConsultationAction.SITE_VISIT_COMPLETED, Status = lead.Status,
                    UserId = engineer, CreatedAt = at });
        }
        await db.SaveChangesAsync();
        Assert.Equal(expected, await repository.IsEngineerTaskCompletedAsync(lead.Id, default));
        Assert.NotNull(await repository.OrdinaryAssignmentBlockAsync(lead, default));
        Assert.False(await db.DeviceProposals.AnyAsync(x => x.ConsultationId == lead.Id));
        if (legacy)
            Assert.Null(await db.Set<SiteVisitProposal>().Where(x => x.ConsultationId == lead.Id).Select(x => x.ReturnedAt).SingleAsync());
    }

    [Theory]
    [InlineData(1, false, false)]
    [InlineData(50, true, false)]
    [InlineData(1, false, true)]
    public async Task OnSiteReportReachesAdminBeforeEngineerReturns(int distanceKm, bool paid, bool returnFirst)
    {
        using var admin = await Login("admin@example.com");
        var assignedEngineerEmail = await ConsultationTestAssignment.CreateEngineerAsync(factory, admin);
        using var signedInEngineer = await Login(assignedEngineerEmail);
        using var routed = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton<ISiteVisitRoutingClient>(new ReportTestRoute(distanceKm))));
        using var engineer = routed.CreateClient();
        engineer.DefaultRequestHeaders.Authorization = signedInEngineer.DefaultRequestHeaders.Authorization;
        using var visitor = factory.CreateApiClient();
        var receipt = await Read(await visitor.PostAsJsonAsync("/api/consultations", new
        {
            customerName = "Khách kiểm thử khảo sát", phone = "0901234567", email = "processing-survey@example.com",
            farmLocation = "Cần Thơ", farmArea = 3, cropType = "Cà phê", preferredChannel = "ONLINE",
            serviceNeed = "Độ ẩm", content = "Trang trại cần tư vấn"
        }));
        var id = receipt.GetProperty("id").GetInt32();
        var lead = $"/api/consultations/{id}";
        var visit = lead + "/site-visit";
        var report = lead + "/online-report";
        await ConsultationTestAssignment.AssignAsync(admin, engineer, lead);
        Task<HttpResponseMessage> Choose(string channel, int version, int revision = 0) =>
            engineer.PutAsJsonAsync(lead + "/channel", new { channel, expectedRevision = revision, expectedProcessingVersion = version });
        Assert.Equal("ONLINE", (await Read(await engineer.GetAsync(visit))).GetProperty("processingChannel").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(visit + "/fee-preview",
            new { officeCode = "OFFICE_1", distanceKm = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(visit + "/proposals",
            new { channel = "ONLINE", expectedRevision = 0, expectedProcessingVersion = 0 })).StatusCode);
        var key = Guid.NewGuid();
        var zone = new OnlineReportZone(key, "Zone A", "Cà phê", 1, null, null, null, null, "UNKNOWN",
            null, null, null, null, "Theo dõi mùa khô", null, null, "UNVERIFIED", null,
            DeviceRecommendations: [await ImportTestProduct(admin)], RentalMonths: 11);
        var content = new OnlineReportContent("Vườn A", "Cần Thơ", 3, "ha", "Cà phê", null, null, null,
            "CUSTOMER", null, null, null, [zone]);
        content = CompleteFixture(content);
        zone = content.Zones[0];
        var draft = await Read(await engineer.PutAsJsonAsync(report + "/draft", new SaveOnlineReport(0, content, 0)));
        var draftVersion = draft.GetProperty("version").GetInt32();

        var switched = await Read(await Choose("ON_SITE", 0));
        Assert.Equal("ON_SITE", switched.GetProperty("processingChannel").GetString());
        Assert.Equal("ON_SITE", switched.GetProperty("channel").GetString());
        Assert.Equal("ON_SITE", (await Read(await engineer.GetAsync(visit))).GetProperty("processingChannel").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Choose("ONLINE", 0)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(report + "/submit", new OnlineReportVersion(draftVersion, 1))).StatusCode);
        await Read(await Choose("ONLINE", 1));
        Assert.Equal(key, (await Read(await engineer.GetAsync(report)))[0].GetProperty("content").GetProperty("zones")[0].GetProperty("key").GetGuid());
        await Read(await Choose("ON_SITE", 2));
        Assert.Equal("ONLINE", (await Read(await engineer.GetAsync(lead))).GetProperty("preferredChannel").GetString());

        var office = await Read(await admin.PostAsJsonAsync("/api/site-visit-offices",
            new { name = $"Office {Guid.NewGuid():N}", mapsUrl = "https://maps.google.com/?q=10.1,105.1" }));
        var officeCode = office.GetProperty("code").GetString();
        var destination = new SiteVisitCoordinates(10.25m, 106.75m);
        var fee = await Read(await engineer.PostAsJsonAsync(visit + "/fee-preview", new { officeCode, destination }));
        await Read(await engineer.PostAsJsonAsync(visit + "/proposals", new
        {
            expectedRevision = 0, expectedProcessingVersion = 3, channel = "ON_SITE", officeCode,
            destination, quoteId = fee.GetProperty("quoteId").GetGuid(), surveyDurationMinutes = 60, proposedAt = DateTimeOffset.UtcNow.AddDays(5),
            pricingVersion = fee.GetProperty("pricingVersion").GetString(), gardenAddress = "Cần Thơ", reason = "Khách cần khảo sát thực tế"
        }));
        Assert.Equal(HttpStatusCode.BadRequest, (await Choose("ONLINE", 3, 1)).StatusCode);
        await Read(await admin.PostAsJsonAsync(visit + "/review", new { expectedRevision = 1, decision = "APPROVE" }));
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(visit + "/complete", new { expectedRevision = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(report + "/submit", new OnlineReportVersion(draftVersion, 3))).StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var appointment = await db.Set<SiteVisitProposal>().SingleAsync(x => x.ConsultationId == id);
        Assert.Equal(paid, appointment.AmountVnd > 0);
        if (appointment.ScheduledAt is null)
        {
            db.Set<SiteVisitPayment>().Add(new() { ProposalId = appointment.Id, PaidAmountVnd = appointment.AmountVnd,
                PaidAt = DateTimeOffset.UtcNow.AddHours(-2), VerifiedAt = DateTimeOffset.UtcNow,
                Reference = "ISOLATED-REPORT-TEST", Source = "PAYOS" });
            await db.SaveChangesAsync();
            await Read(await admin.PostAsJsonAsync(visit + "/schedule", new { expectedRevision = 1 }));
        }
        await db.Set<SiteVisitProposal>().Where(x => x.ConsultationId == id)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.WorkStartAt, DateTimeOffset.UtcNow.AddHours(-1))
                .SetProperty(p => p.SurveyDurationMinutes, 60)
                .SetProperty(p => p.ReturnDurationSeconds, 3600m)
                .SetProperty(p => p.ExpectedReturnAt, appointment.ProposedAt!.Value.AddHours(2)));
        await Read(await engineer.PostAsJsonAsync(visit + "/depart", new { expectedRevision = 1 }));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.GetAsync(lead + "/assignment-candidates")).StatusCode);
        await Read(await engineer.PostAsJsonAsync(visit + "/arrive", new { expectedRevision = 1, images = new[] {
            new { contentType = "image/png", dataBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=" }
        } }));
        await Read(await engineer.PostAsJsonAsync(visit + "/start-survey", new { expectedRevision = 1 }));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.GetAsync(lead + "/assignment-candidates")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await engineer.GetAsync(lead + "/crop-flex-policy")).StatusCode);
        var at = DateTimeOffset.UtcNow;
        FieldBoundaryPoint[] points = [
            new(106.8, 10.7, "GPS", 4, at),
            new(106.81, 10.7, "MANUAL", CollectedAt: at, Note: "Điểm đo từ máy GNSS"),
            new(106.8, 10.71, "GPS", 8, at),
        ];
        var firstPointDraft = content with { DraftStep = 1,
            DraftEditor = new OnlineReportDraftEditor(FieldBoundary: new FieldBoundaryDraft("farm", points[..2])) };
        var fieldDraft = await Read(await engineer.PutAsJsonAsync(report + "/draft", new SaveOnlineReport(draftVersion, firstPointDraft, 3)));
        var persistedPoints = (await Read(await engineer.GetAsync(report)))[0].GetProperty("content")
            .GetProperty("draftEditor").GetProperty("fieldBoundary").GetProperty("points");
        Assert.Equal(2, persistedPoints.GetArrayLength());
        Assert.Equal("GPS", persistedPoints[0].GetProperty("source").GetString());
        Assert.Equal(4, persistedPoints[0].GetProperty("accuracy").GetDouble());
        Assert.True(persistedPoints[0].GetProperty("collectorId").GetInt32() > 0);
        Assert.Equal("Điểm đo từ máy GNSS", persistedPoints[1].GetProperty("note").GetString());
        var boundary = new FarmMonitoring.Application.Features.Farms.BoundaryPolygon("Polygon",
            [points.Select(point => new[] { point.Longitude, point.Latitude }).ToArray()]);
        var completedDraft = content with { Verification = "ON_SITE_OBSERVED", FieldPoints = points, Boundary = boundary };
        var updated = await Read(await engineer.PutAsJsonAsync(report + "/draft",
            new SaveOnlineReport(fieldDraft.GetProperty("version").GetInt32(),
                completedDraft with { Zones = [zone with { CropFlex = new("BASIC", 1) }] }, 3)));
        var pending = await Read(await engineer.PostAsJsonAsync(report + "/submit",
            new OnlineReportVersion(updated.GetProperty("version").GetInt32(), 3)));
        Assert.Equal(JsonValueKind.Null, pending.GetProperty("content").GetProperty("zones")[0].GetProperty("cropFlex").ValueKind);
        Assert.Equal("ON_SITE", pending.GetProperty("content").GetProperty("surveyChannel").GetString());
        Assert.Equal(3, pending.GetProperty("content").GetProperty("fieldPoints").GetArrayLength());
        Assert.Equal("Pending", pending.GetProperty("status").GetString());
        var work = (await Read(await admin.GetAsync(visit))).GetProperty("current");
        Assert.Equal("WAITING_RETURN", work.GetProperty("workStatus").GetString());
        Assert.Equal(JsonValueKind.Null, work.GetProperty("returnedAt").ValueKind);
        var today = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7));
        var calendarPath = $"/api/consultations/site-visit-calendar?year={today.Year}&month={today.Month}";
        var calendar = await Read(await engineer.GetAsync(calendarPath));
        Assert.Contains(calendar.EnumerateArray(), item => item.GetProperty("consultationId").GetInt32() == id &&
            item.GetProperty("status").GetString() == "IN_PROGRESS");
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(calendarPath)).StatusCode);
        Assert.Equal(key, (await Read(await admin.GetAsync(report)))[0].GetProperty("content").GetProperty("zones")[0].GetProperty("key").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, (await engineer.PostAsJsonAsync(visit + "/finish-return", new { expectedRevision = 1 })).StatusCode);
        var engineerId = (await Read(await admin.GetAsync(lead))).GetProperty("engineerId").GetInt32();
        var probe = await Read(await visitor.PostAsJsonAsync("/api/consultations", new
        {
            customerName = "Workload probe", phone = "0901234568", email = "workload-probe@example.com",
            farmLocation = "Cần Thơ", farmArea = 3, cropType = "Cà phê", preferredChannel = "ONLINE",
            serviceNeed = "Độ ẩm", content = "Kiểm tra tải"
        }));
        async Task<int> OpenCount()
        {
            // Keep the test identity fresh at each late assertion. Application access tokens
            // intentionally retain their 15-minute lifetime; this scenario can run after long
            // shared/full-suite scheduling, so it must not rely on the initial login token.
            await RefreshAuthorization(admin, "admin@example.com");
            var candidates = await Read(await admin.GetAsync($"/api/consultations/{probe.GetProperty("id").GetInt32()}/assignment-candidates"));
            return candidates.EnumerateArray().Single(candidate => candidate.GetProperty("id").GetInt32() == engineerId)
                .GetProperty("openCount").GetInt32();
        }
        Assert.Equal(1, await OpenCount());
        await RefreshAuthorization(engineer, assignedEngineerEmail);
        var returning = await Read(await engineer.PostAsJsonAsync(visit + "/start-return", new { expectedRevision = 1 }));
        Assert.Equal("RETURNING", returning.GetProperty("current").GetProperty("workStatus").GetString());
        Assert.NotEqual(JsonValueKind.Null, returning.GetProperty("current").GetProperty("returnStartedAt").ValueKind);
        await RefreshAuthorization(admin, "admin@example.com");
        Assert.Equal(HttpStatusCode.Conflict, (await admin.GetAsync(lead + "/assignment-candidates")).StatusCode);
        using var otherEngineer = await Login("engineer@example.com");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await otherEngineer.PostAsJsonAsync(visit + "/finish-return", new { expectedRevision = 1 })).StatusCode);
        async Task Approve()
        {
            await RefreshAuthorization(admin, "admin@example.com");
            var approved = await Read(await admin.PostAsJsonAsync(report + "/review",
                new ReviewOnlineReport(pending.GetProperty("version").GetInt32(), true, null)));
            Assert.Equal("Approved", approved.GetProperty("status").GetString());
        }
        if (!returnFirst) await Approve();
        Assert.Equal(1, await OpenCount());
        await RefreshAuthorization(engineer, assignedEngineerEmail);
        var finished = (await Read(await engineer.PostAsJsonAsync(visit + "/finish-return", new { expectedRevision = 1 }))).GetProperty("current");
        if (returnFirst)
        {
            Assert.Equal(1, await OpenCount());
            await Approve();
        }
        Assert.Equal("COMPLETED", finished.GetProperty("workStatus").GetString());
        Assert.NotEqual(JsonValueKind.Null, finished.GetProperty("returnedAt").ValueKind);
        Assert.Equal(0, await OpenCount());
    }

    private sealed class ReportTestRoute(int distanceKm) : ISiteVisitRoutingClient
    {
        public Task<SiteVisitRoute> FindAsync(SiteVisitCoordinates origin, SiteVisitCoordinates destination, CancellationToken ct) =>
            Task.FromResult(new SiteVisitRoute(distanceKm * 1000m, 3600m,
                [[origin.Longitude, origin.Latitude], [destination.Longitude, destination.Latitude]]));
    }

    [Fact]
    public async Task Schema74UpgradePreservesApprovedSnapshotAndAdminInitializesHoldOnce()
    {
        await using var historical = new ApiFactory { InitialMigration = "20261129173014_CropFlexPolicyVersions" };
        await historical.InitializeAsync();
        await using var scope = historical.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = await db.Users.Where(user => user.Email == "admin@example.com" || user.Email == "engineer@example.com")
            .Select(user => new { user.Email, user.Id })
            .ToDictionaryAsync(user => user.Email, user => user.Id);
        var admin = users["admin@example.com"];
        var engineer = users["engineer@example.com"];
        var reviewedAt = DateTimeOffset.UtcNow.AddDays(-1);
        var lead = new Consultation { CustomerName = "Historical fixture", Phone = "0901234567", FarmLocation = "Field",
            ServiceNeed = "Monitoring", Content = "Approved report", Status = ConsultationStatus.IN_PROGRESS, EngineerId = engineer,
            CreatedAt = reviewedAt };
        db.Consultations.Add(lead);
        await db.SaveChangesAsync();
        var survey = new FarmSurvey { ConsultationId = lead.Id, EngineerId = engineer, Revision = 8, FarmName = "Field",
            FarmLocation = "Field", MonitoringNeeds = "Monitoring", CreatedAt = reviewedAt,
            Zones = [new() { Name = "North", InstallationLocation = "North" }] };
        db.FarmSurveys.Add(survey);
        var inventoryType = new InventoryDeviceType { Title = "Historical sensor", Sku = "HIST-B061" };
        // Seed the historical schema without referencing columns added in later migrations.
        inventoryType.Id = (await db.Database.SqlQuery<int>($"""
            INSERT INTO inventory_device_types ("Title", "Sku", "Active")
            VALUES ({inventoryType.Title}, {inventoryType.Sku}, true)
            RETURNING "Id"
            """).ToListAsync()).Single();
        var importId = (await db.Database.SqlQuery<int>($"""
            INSERT INTO stock_imports ("ActorId", "CreatedAt")
            VALUES ({admin}, {reviewedAt})
            RETURNING "Id"
            """).ToListAsync()).Single();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO inventory_devices ("ProductId", "StockImportId", "DeviceCode", "ImportDate", "Status")
            VALUES ({inventoryType.Id}, {importId}, {"HIST-B061-001"}, {DateOnly.FromDateTime(reviewedAt.UtcDateTime)},
                {nameof(InventoryDeviceStatus.Available)})
            """);
        var product = new PublicContent { Title = inventoryType.Title, Body = "Historical fixture", Published = true,
            AllowRental = true, InventoryDeviceTypeId = inventoryType.Id, EstimatedMonthlyRentVnd = 12000,
            Kind = PublicContentKind.DEVICE };
        db.Add(product);
        await db.SaveChangesAsync();
        var snapshot = new OnlineReportDeviceRecommendation(product.Id, 1, null, product.Title,
            product.Revision, 12000, inventoryType.Sku, InventoryDeviceTypeId: inventoryType.Id);
        var zone = new OnlineReportZone(Guid.NewGuid(), "North", null, 1, null, null, null, null,
            "UNKNOWN", null, [], null, null, null, null, null, "UNVERIFIED", null,
            DeviceRecommendations: [snapshot], RentalMonths: 3, MonthlyRentalTotalVnd: 12000, EstimatedRentalTotalVnd: 36000);
        var content = new OnlineReportContent("Field", "Field", 1, "ha", null, null, null, null, "CUSTOMER",
            null, null, null, [zone], SurveyChannel: "ONLINE", RentalPlanVersion: 1);
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var report = new OnlineConsultationReport { ConsultationId = lead.Id, EngineerId = engineer, Revision = 1, Version = 3,
            Status = OnlineReportStatus.Approved, ContentJson = JsonSerializer.Serialize(content, json),
            CreatedAt = reviewedAt, SubmittedAt = reviewedAt, ReviewedAt = reviewedAt, ReviewerId = admin };
        db.Add(report);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO device_proposals (consultation_id, survey_id, revision, created_by_user_id,
                rental_months, requested_installation_at, status, created_at)
            VALUES ({lead.Id}, {survey.Id}, {1}, {engineer}, {6}, {reviewedAt}, 'DRAFT', {reviewedAt})
            """);
        var original = await db.Set<OnlineConsultationReport>().AsNoTracking().Where(row => row.Id == report.Id)
            .Select(row => row.ContentJson).SingleAsync();

        await db.GetService<IMigrator>().MigrateAsync("20261130045817_ApprovedSurveyRentalProposals");
        // The current DeviceProposal mapping includes columns that do not exist at this checkpoint.
        var legacy = await db.Database.SqlQuery<LegacyProposal>($"""
            SELECT id AS "Id", rental_months AS "RentalMonths", source_report_id AS "SourceReportId", status AS "Status"
            FROM device_proposals
            """).SingleAsync();
        Assert.Equal(6, legacy.RentalMonths);
        Assert.Null(legacy.SourceReportId);
        Assert.Equal(nameof(ProposalStatus.DRAFT), legacy.Status);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync();
        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
        var migratedLegacy = await db.DeviceProposals.AsNoTracking().SingleAsync();
        Assert.Equal(legacy.Id, migratedLegacy.Id);
        Assert.Equal(legacy.RentalMonths, migratedLegacy.RentalMonths);
        Assert.Equal(legacy.SourceReportId, migratedLegacy.SourceReportId);
        Assert.Equal(legacy.Status, migratedLegacy.Status.ToString());
        Assert.Equal(original, await db.Set<OnlineConsultationReport>().Where(row => row.Id == report.Id)
            .Select(row => row.ContentJson).SingleAsync());

        var repository = scope.ServiceProvider.GetRequiredService<IOnlineReportRepository>();
        await repository.MaterializeExistingApprovedRentalAsync(lead.Id, report.Id, admin, CancellationToken.None);
        await repository.MaterializeExistingApprovedRentalAsync(lead.Id, report.Id, admin, CancellationToken.None);
        var rental = await db.DeviceProposals.AsNoTracking().SingleAsync(proposal => proposal.SourceReportId == report.Id);
        Assert.Equal(2, rental.Revision);
        Assert.Equal(report.Revision, rental.SourceReportRevision);
        Assert.Equal(survey.Id, rental.SurveyId);
        Assert.Null(rental.RequestedInstallationAt);
        var restoredZone = Assert.Single(JsonSerializer.Deserialize<ApprovedRentalZone[]>(rental.ApprovedRentalZonesJson!, json)!);
        Assert.Equal(zone.Key, restoredZone.SourceZoneKey);
        Assert.Equal(survey.Zones[0].Id, restoredZone.SurveyZoneId);
        Assert.Equal(36000m, Assert.Single(restoredZone.Devices).TermTotalVnd);

        await migrator.MigrateAsync();
        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
        Assert.Empty(await db.Set<RentalStockHold>().ToArrayAsync());
        var preserved = await db.DeviceProposals.AsNoTracking().SingleAsync(row => row.Id == rental.Id);
        Assert.Equal(rental.ApprovedRentalZonesJson, preserved.ApprovedRentalZonesJson);
        Assert.Equal(rental.Status, preserved.Status);
        using var adminClient = await Login("admin@example.com", historical);
        using var engineerClient = await Login("engineer@example.com", historical);
        Assert.Equal(HttpStatusCode.Conflict, (await adminClient.PostAsync(
            $"/api/consultations/{lead.Id}/proposals/{rental.Id}/stock-hold", null)).StatusCode);
        Assert.Empty(await db.Set<RentalStockHold>().ToArrayAsync());
        await RentalTemplateFixture.SeedAsync(historical);
        var holdPath = $"/api/consultations/{lead.Id}/proposals/{rental.Id}/stock-hold";
        Assert.Equal(HttpStatusCode.Forbidden, (await engineerClient.PostAsync(holdPath, null)).StatusCode);
        using var guest = historical.CreateApiClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.PostAsync(holdPath, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.PostAsync(holdPath, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.PostAsync(holdPath, null)).StatusCode);
        var hold = await db.Set<RentalStockHold>().Include(row => row.Lines).SingleAsync();
        Assert.Equal(rental.Id, hold.DeviceProposalId);
        Assert.Equal(1, Assert.Single(hold.Lines).Quantity);
        var deposit = await db.Set<RentalDeposit>().SingleAsync(row => row.HoldId == hold.Id);
        Assert.Equal(1, deposit.PolicyVersionId);
        Assert.Equal(3000, deposit.RateBps);
        Assert.Equal(36000, deposit.RentalVnd);
        Assert.Equal(0, deposit.CropFlexFeeVnd);
        Assert.Equal(10800, deposit.DepositVnd);
        Assert.Equal(10800, deposit.InitialPaymentVnd);
        Assert.Equal(25200, deposit.RemainingVnd);
        var frozenId = Assert.IsType<int>(deposit.TermsVersionId);
        await RentalTemplateFixture.ChangeRateAsync(adminClient, 5000);
        Assert.Equal(frozenId, (await db.Set<RentalDeposit>().AsNoTracking().SingleAsync()).TermsVersionId);
        Assert.Equal(10800, (await db.Set<RentalDeposit>().SingleAsync(row => row.HoldId == hold.Id)).DepositVnd);
        Assert.Equal(2, await db.DeviceProposals.CountAsync());
        Assert.Equal(rental.ApprovedRentalZonesJson, await db.DeviceProposals.Where(row => row.Id == rental.Id)
            .Select(row => row.ApprovedRentalZonesJson).SingleAsync());
        Assert.Equal(original, await db.Set<OnlineConsultationReport>().AsNoTracking().Where(row => row.Id == report.Id)
            .Select(row => row.ContentJson).SingleAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentApprovalsShareSkuCapacityAcrossConsultationsAndZones(bool overflow)
    {
        using var admin = await Login("admin@example.com");
        using var engineer = await Login("engineer@example.com");
        using var guest = factory.CreateApiClient();
        var recommendation = await ImportTestProduct(admin, quantity: 10);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var product = await db.PublicContent.SingleAsync(row => row.Id == recommendation.PublicContentId);
        var type = await db.Set<InventoryDeviceType>().SingleAsync(row => row.Id == product.InventoryDeviceTypeId);
        var engineerId = await db.Users.Where(row => row.Email == "engineer@example.com").Select(row => row.Id).SingleAsync();
        var now = DateTimeOffset.UtcNow;
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        async Task<OnlineConsultationReport> Pending(int first, int second)
        {
            var consultation = new Consultation { CustomerName = "Stock test", Phone = "0901234567", FarmLocation = "Field",
                ServiceNeed = "Monitoring", Content = "Stock test", EngineerId = engineerId, Status = ConsultationStatus.IN_PROGRESS, CreatedAt = now };
            db.Consultations.Add(consultation);
            await db.SaveChangesAsync();
            var zones = new[] { first, second }.Select((quantity, index) =>
                new OnlineReportZone(Guid.NewGuid(), $"Zone {index}", null, 1, null, null, null, null, "UNKNOWN", null, [],
                    null, null, null, null, null, "UNVERIFIED", null,
                    DeviceRecommendations: [recommendation with { Quantity = quantity, InventoryDeviceTypeId = type.Id,
                        ProductName = product.Title, PriceRevision = product.Revision, Sku = type.Sku }],
                    RentalMonths: index + 5, MonthlyRentalTotalVnd: quantity * 12000, EstimatedRentalTotalVnd: quantity * 12000 * (index + 5))).ToArray();
            if (overflow)
            {
                const decimal monthly = 900_000_000_000_000m;
                zones = zones.Select(zone => zone with
                {
                    RentalMonths = 6, MonthlyRentalTotalVnd = monthly, EstimatedRentalTotalVnd = 6 * monthly,
                    DeviceRecommendations = [zone.DeviceRecommendations![0] with { Quantity = 1, MonthlyRentVnd = monthly }],
                }).ToArray();
            }
            var content = new OnlineReportContent("Field", "Field", 3, "ha", null, null, null, null, "CUSTOMER",
                null, null, null, zones, RentalPlanVersion: 1);
            var report = new OnlineConsultationReport { ConsultationId = consultation.Id, EngineerId = engineerId,
                Revision = 1, Version = 1, Status = OnlineReportStatus.Pending, CreatedAt = now, SubmittedAt = now,
                ContentJson = JsonSerializer.Serialize(content, json) };
            db.Add(report);
            await db.SaveChangesAsync();
            return report;
        }

        var first = await Pending(3, 4);
        var second = await Pending(2, 4);
        var inventory = db.Set<InventoryDevice>().AsNoTracking().Where(device => device.ProductId == type.Id);
        var beforeDevices = await inventory.OrderBy(device => device.Id).Select(device => new { device.DeviceCode, device.Status }).ToArrayAsync();
        var movementCount = await db.Set<StockMovement>().CountAsync();
        Task<HttpResponseMessage> Approve(OnlineConsultationReport report) =>
            admin.PostAsJsonAsync($"/api/consultations/{report.ConsultationId}/online-report/review", new ReviewOnlineReport(1, true, null));
        if (overflow)
        {
            var holdsBefore = await db.Set<RentalStockHold>().CountAsync();
            var transactionsBefore = await db.Set<PayOsTransaction>().CountAsync();
            using var rejected = await Approve(first);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Equal(OnlineReportStatus.Pending, await db.Set<OnlineConsultationReport>().Where(x => x.Id == first.Id).Select(x => x.Status).SingleAsync());
            Assert.False(await db.DeviceProposals.AnyAsync(x => x.ConsultationId == first.ConsultationId));
            Assert.False(await db.FarmSurveys.AnyAsync(x => x.ConsultationId == first.ConsultationId));
            Assert.Equal(holdsBefore, await db.Set<RentalStockHold>().CountAsync());
            Assert.Equal(transactionsBefore, await db.Set<PayOsTransaction>().CountAsync());
            await CheckAvailability(10, 0);
            return;
        }
        await CheckAvailability(10, 0);
        var responses = await Task.WhenAll(Approve(first), Approve(second));
        var winner = responses[0].IsSuccessStatusCode ? first : second;
        var loser = winner == first ? second : first;
        var requested = winner == first ? 7 : 6;
        var remaining = 10 - requested;
        Assert.Single(responses, response => response.IsSuccessStatusCode);
        var conflict = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        var message = (await conflict.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString();
        Assert.Contains(type.Sku!, message);
        Assert.Contains($"khả dụng {remaining}, thiếu 3", message);
        Assert.Equal(HttpStatusCode.Conflict, (await Approve(winner)).StatusCode);
        Assert.Equal(OnlineReportStatus.Pending, await db.Set<OnlineConsultationReport>().Where(report => report.Id == loser.Id)
            .Select(report => report.Status).SingleAsync());
        Assert.False(await db.FarmSurveys.AnyAsync(survey => survey.ConsultationId == loser.ConsultationId));
        Assert.False(await db.DeviceProposals.AnyAsync(proposal => proposal.ConsultationId == loser.ConsultationId));
        var savedProposal = await db.DeviceProposals.SingleAsync(proposal => proposal.SourceReportId == winner.Id);
        var hold = await db.Set<RentalStockHold>().Include(row => row.Lines).SingleAsync(row => row.DeviceProposalId == savedProposal.Id);
        Assert.Equal(RentalStockHoldStatus.Temporary, hold.Status);
        Assert.Null(hold.ExpiresAt);
        Assert.Equal(requested, Assert.Single(hold.Lines).Quantity);
        Assert.Equal(beforeDevices, await inventory.OrderBy(device => device.Id).Select(device => new { device.DeviceCode, device.Status }).ToArrayAsync());
        Assert.Equal(movementCount, await db.Set<StockMovement>().CountAsync());

        async Task CheckAvailability(int expected, int held)
        {
            var homepage = (await Read(await guest.GetAsync("/api/public-devices"))).EnumerateArray()
                .Single(row => row.GetProperty("id").GetInt32() == product.Id);
            Assert.Equal(expected, homepage.GetProperty("availableQuantity").GetInt32());
            var home = await Read(await guest.GetAsync($"/api/public-devices/{product.Id}"));
            Assert.Equal(expected, home.GetProperty("availableQuantity").GetInt32());
            Assert.Equal(expected == 0 ? "OUT_OF_STOCK" : "IN_STOCK", home.GetProperty("supplyStatus").GetString());
            var catalog = (await Read(await engineer.GetAsync("/api/consultations/rental-catalog"))).EnumerateArray()
                .Where(row => row.GetProperty("id").GetInt32() == product.Id).ToArray();
            if (expected == 0) Assert.Empty(catalog);
            else Assert.Equal(expected, Assert.Single(catalog).GetProperty("availableQuantity").GetInt32());
            var stock = (await Read(await admin.GetAsync("/api/admin/inventory/products"))).EnumerateArray()
                .Single(row => row.GetProperty("id").GetInt32() == type.Id);
            Assert.Equal(expected, stock.GetProperty("availableQuantity").GetInt32());
            Assert.Equal(held, stock.GetProperty("heldQuantity").GetInt32());
        }
        await CheckAvailability(remaining, requested);
        Assert.False(await db.Set<PayOsTransaction>().AnyAsync(payment => payment.RentalProposalId == savedProposal.Id));
        await using var paymentScope = factory.Services.CreateAsyncScope();
        var payOsRepository = paymentScope.ServiceProvider.GetRequiredService<IPayOsRepository>();
        var adminId = await db.Users.Where(user => user.Email == "admin@example.com").Select(user => user.Id).SingleAsync();
        var provider = new PayOsRentalDepositTests.AdjustedCheckoutProvider();
        var payOs = new PayOsService(payOsRepository, provider, new PayOsRentalDepositTests.Actor(adminId), TimeProvider.System);
        var checkout = Assert.IsType<PayOsCheckout>(await payOs.CheckoutRentalDepositAsync(winner.ConsultationId, savedProposal.Id, default));
        var deposit = await db.Set<RentalDeposit>().AsNoTracking().SingleAsync(row => row.HoldId == hold.Id);
        var webhook = JsonSerializer.Serialize(new PayOsVerifiedWebhook(true, "00", checkout.OrderCode, deposit.InitialPaymentVnd,
            checkout.PaymentLinkId, "stock-fixture", DateTimeOffset.UtcNow.AddHours(7).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)));
        await payOs.WebhookAsync(webhook, default);
        await payOs.WebhookAsync(webhook, default);
        await CheckAvailability(remaining, requested);
        Assert.Equal(ProposalStatus.DEPOSIT_CONFIRMED, await db.DeviceProposals.Where(p => p.Id == savedProposal.Id).Select(p => p.Status).SingleAsync());
        Assert.Equal(RentalStockHoldStatus.Confirmed, await db.Set<RentalStockHold>().Where(h => h.Id == hold.Id).Select(h => h.Status).SingleAsync());
        Assert.Equal(beforeDevices, await inventory.OrderBy(device => device.Id).Select(device => new { device.DeviceCode, device.Status }).ToArrayAsync());
        Assert.Equal(movementCount, await db.Set<StockMovement>().CountAsync());
        var serials = await inventory.OrderBy(device => device.Id).Select(device => device.Id).ToArrayAsync();
        for (var index = 0; index < remaining; index++)
        {
            var status = index % 2 == 0 ? InventoryDeviceStatus.Damaged : InventoryDeviceStatus.Retired;
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"/api/admin/inventory/devices/{serials[index]}/status",
                new { Status = (int)status, ExpectedStatus = 0, Reason = "Stock test" })).StatusCode);
        }
        await CheckAvailability(0, requested);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"/api/admin/inventory/devices/{serials[remaining]}/status",
            new { Status = 1, ExpectedStatus = 0, Reason = "Stock test" })).StatusCode);
        await Read(await admin.PostAsJsonAsync("/api/admin/inventory/imports",
            new { quantity = 1, entries = new[] { new { sku = type.Sku, batchCode = "RESTOCK" } } }));
        await CheckAvailability(1, requested);
    }

    private async Task IssueFarmStockAsync(int requestId, AppDbContext db, IPayOsClient? paymentProvider, bool verifyMismatch, bool linkFromStock, bool groundTest, bool sampleTest)
    {
        var clock = new PaidInstallationWorkflowTests.TestClock { FixedUtcNow = DateTimeOffset.UtcNow };
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            if (paymentProvider is not null) services.AddSingleton(paymentProvider);
            services.AddSingleton<ISiteVisitRoutingClient, PaidInstallationWorkflowTests.AsymmetricRouting>();
            services.PostConfigure<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>("Bearer", options =>
            {
                options.TokenValidationParameters.LifetimeValidator = (issued, expires, _, parameters) =>
                {
                    bool ValidAt(DateTime timestamp) => expires.HasValue && (!issued.HasValue || issued <= expires) &&
                        (!issued.HasValue || issued <= timestamp + parameters.ClockSkew) && expires >= timestamp - parameters.ClockSkew;
                    return ValidAt(clock.GetUtcNow().UtcDateTime) || ValidAt(DateTime.UtcNow);
                };
            });
        }));
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("B931_BROWSER_SCRIPT"))) host.UseKestrel(0);
        using var admin = await Login("admin@example.com", host);
        var email = sandbox is null ? $"farm-stock-{Guid.NewGuid():N}@example.test" : "tech@example.test";
        var technician = await Read(await factory.CreateFixtureUserAsync(admin,
            new { email, fullName = "KTV kho Farm", password = "Test-password-123!", roles = new[] { "Technician" } }));
        using var tech = await Login(email, host);
        var office = new SiteVisitOfficeLocation { Name = "Kho thử", Latitude = 10, Longitude = 105, MapsUrl = "https://maps.google.com" };
        db.Add(office);
        await db.SaveChangesAsync();
        var appointment = clock.GetUtcNow().AddHours(3);
        var assignment = new JobAssignmentRequest(technician.GetProperty("id").GetInt32(), appointment, "Cấp phát Farm",
            Trip: new InstallationTripRequest($"SITE_OFFICE_{office.Id}", appointment, 20, 30));
        var job = await Read(await admin.PostAsJsonAsync($"/api/installation-requests/{requestId}/jobs", assignment));
        var jobId = job.GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync($"/api/installation-jobs/{jobId}/assignment-response",
            new JobResponseRequest(1, true, null))).StatusCode);
        var path = $"/api/installation-jobs/{jobId}/stock-preparation";
        async Task<JsonElement> View() => await Read(await tech.GetAsync(path));
        // Existing returned legacy requests must retain their manual serial selection on resubmission.
        db.Add(new InstallationStockReport { JobId = jobId, HoldId = (await View()).GetProperty("authorizedHoldId").GetInt32(), Version = 1,
            TechnicianId = technician.GetProperty("id").GetInt32(), SubmittedAt = clock.GetUtcNow(),
            Status = InstallationStockReportStatus.QuantityReturned, ReviewReason = "Điều chỉnh dự phòng" });
        await db.SaveChangesAsync();
        var view = await View();
        var rows = view.GetProperty("requirements").EnumerateArray().ToArray();
        var shared = rows.Where(row => row.GetProperty("equipmentScope").GetString() == "FARM").ToArray();
        Assert.Equal(2, shared.Length);
        Assert.All(shared, row => Assert.Equal(JsonValueKind.Null, row.GetProperty("zoneId").ValueKind));
        var sharedTypeIds = shared.Select(row => row.GetProperty("typeId").GetInt32()).ToArray();
        var spareRole = linkFromStock ? "UAV_GATEWAY" : "UAV";
        var spareType = await db.Set<InventoryDeviceType>().Where(type => sharedTypeIds.Contains(type.Id) && type.DeploymentRole == spareRole)
            .Select(type => type.Id).SingleAsync();
        var spareSensorType = rows.GroupBy(row => row.GetProperty("typeId").GetInt32())
            .Single(group => group.Sum(row => row.GetProperty("quantity").GetInt32()) == (paymentProvider is null ? 4 : 5)).Key;
        if (linkFromStock)
            spareSensorType = rows.GroupBy(row => row.GetProperty("typeId").GetInt32())
                .Single(group => group.Sum(row => row.GetProperty("quantity").GetInt32()) == 3).Key;
        var before = view.GetProperty("types").EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == spareType).GetProperty("available").GetInt32();
        var shortage = Environment.GetEnvironmentVariable("B931_OWNER_DECISION") == "shortage";
        StockSpareQuantity[] spareQuantities = shortage ? [new(spareType, 1, "Transport spare")] :
            [new(spareType, 1, "Transport spare"), new(spareSensorType, 1, "Sensor spare")];
        var quantities = await Read(await tech.PostAsJsonAsync(path + "/quantities",
            new RequestStockQuantities(view.GetProperty("jobRevision").GetInt32(), spareQuantities)));
        async Task Review(JsonElement result)
        {
            var report = result.GetProperty("report");
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/admin/inventory/stock-requests/{report.GetProperty("id").GetInt32()}/review",
                new ReviewStockPreparation(report.GetProperty("version").GetInt32(), true, null))).StatusCode);
        }
        await Review(quantities);
        view = await View();
        Assert.Equal(before - 1, view.GetProperty("types").EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == spareType).GetProperty("available").GetInt32());
        Assert.Equal(2, await db.Set<InventoryDevice>().CountAsync(x => x.ProductId == spareType && x.Status == InventoryDeviceStatus.Available));
        var typeIds = rows.Select(row => row.GetProperty("typeId").GetInt32()).Distinct().ToArray();
        var stock = await db.Set<InventoryDevice>().AsNoTracking().Where(x => typeIds.Contains(x.ProductId))
            .OrderBy(x => x.Id).ToArrayAsync();
        var byType = stock.GroupBy(x => x.ProductId).ToDictionary(group => group.Key, group => new Queue<string>(group.Select(x => x.DeviceCode)));
        var entries = rows.Select(row =>
        {
            var type = row.GetProperty("typeId").GetInt32();
            return new StockPreparationEntry(row.GetProperty("lineId").GetInt32(), type,
                Enumerable.Range(0, row.GetProperty("quantity").GetInt32()).Select(_ => byType[type].Dequeue()).ToArray());
        }).Concat(spareQuantities.Select(spare => new StockPreparationEntry(null, spare.TypeId,
            [byType[spare.TypeId].Dequeue()], "Transport or sensor spare"))).ToArray();
        var save = new SaveStockPreparation(view.GetProperty("jobRevision").GetInt32(), entries, null);
        Assert.True(clock.GetUtcNow() < appointment.AddMinutes(-40));
        Assert.True(view.GetProperty("canReceiveEquipment").GetBoolean());
        Assert.Equal(JsonValueKind.Null, view.GetProperty("equipmentPickupBlockedReason").ValueKind);
        var incorrect = entries.ToArray();
        var otherIndex = Array.FindIndex(incorrect, entry => entry.TypeId != incorrect[0].TypeId);
        static string[] ReplaceFirst(string[] current, string value) => [value, .. current.Skip(1)];
        (incorrect[0], incorrect[otherIndex]) = (incorrect[0] with { Serials = ReplaceFirst(incorrect[0].Serials, incorrect[otherIndex].Serials[0]) },
            incorrect[otherIndex] with { Serials = ReplaceFirst(incorrect[otherIndex].Serials, incorrect[0].Serials[0]) });
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(path + "/submit", save with { Entries = incorrect })).StatusCode);
        incorrect[0] = incorrect[0] with { Serials = ReplaceFirst(incorrect[0].Serials, incorrect[otherIndex].Serials[0]) };
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PostAsJsonAsync(path + "/submit", save with { Entries = incorrect })).StatusCode);
        var issue = await Read(await tech.PostAsJsonAsync(path + "/submit", save));
        Assert.Equal(2, await db.Set<InventoryDevice>().CountAsync(x => x.ProductId == spareType && x.Status == InventoryDeviceStatus.Available));
        await Review(issue);
        await Review(issue);
        var finished = await View();
        Assert.Equal("READY_TO_TRAVEL", finished.GetProperty("jobStatus").GetString());
        Assert.Equal(before - 1, finished.GetProperty("types").EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == spareType).GetProperty("available").GetInt32());
        Assert.Equal(2, await db.Set<InventoryDevice>().CountAsync(x => x.ProductId == spareType && x.Status == InventoryDeviceStatus.Issued));
        var reportId = issue.GetProperty("report").GetProperty("id").GetInt32();
        Assert.Equal(entries.Sum(entry => entry.Serials.Length), await db.Set<StockMovement>().CountAsync(x => x.InstallationStockReportId == reportId));
        clock.FixedUtcNow = appointment.AddMinutes(-40);
        await VerifyFieldPlacementAsync(tech, admin, host, db, jobId, technician.GetProperty("id").GetInt32(), clock.GetUtcNow(), paymentProvider is not null, verifyMismatch, linkFromStock, groundTest, sampleTest);
    }

    private async Task VerifyFieldPlacementAsync(HttpClient tech, HttpClient admin,
        Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host, AppDbContext db,
        int jobId, int actor, DateTimeOffset now, bool verifyActivation, bool verifyMismatch, bool linkFromStock, bool groundTest, bool sampleTest)
    {
        var path = $"/api/installation-jobs/{jobId}/field-work";
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        async Task<FieldWorkView> Work(HttpClient client) =>
            (await Read(await client.GetAsync(path))).Deserialize<FieldWorkView>(json)!;
        async Task<int> Revision(HttpClient client) => (await Work(client)).Revision;
        async Task<HttpStatusCode> Configure(HttpClient client, FieldDevice device, FieldSetup setup) =>
            (await client.PutAsJsonAsync(path + $"/devices/{device.SerialId}", setup with { ExpectedRevision = await Revision(client) })).StatusCode;
        async Task Trip(string step, EvidenceImageData[]? images = null) =>
            Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(path + "/trip/" + step, new FieldVersion(await Revision(tech), images))).StatusCode);

        await Trip("depart");
        await Trip("arrive", [new("image/png", "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=")]);
        await Trip("start-installation");
        var view = await Work(tech);
        var survey = Assert.IsType<InstallationSurveyGeometry>(view.SurveyGeometry);
        Assert.Equal(verifyActivation ? 3 : 2, survey.Zones.Length);
        Assert.Null(survey.ProposedDevicePoints);
        Assert.Equal(2, view.Devices.Count(device => device.EquipmentScope == "FARM"));
        var uav = Assert.Single(view.Devices, device => device.DeploymentRole == "UAV" && device.LineId.HasValue);
        var gateway = Assert.Single(view.Devices, device => device.DeploymentRole == "UAV_GATEWAY" && device.LineId.HasValue);
        var spare = Assert.Single(view.Devices, device => device.LineId is null && device.TypeId == (linkFromStock ? gateway.TypeId : uav.TypeId));
        var geometry = new InstallationGeometryInput(survey.FarmId, new(survey.Boundary, "SURVEY_CONFIRMED", true),
            survey.Zones.Select(zone => new InstallationZoneBoundaryInput(zone.Id, new(zone.Boundary, "SURVEY_CONFIRMED", true))).ToArray());
        await using var responseScope = host.Services.CreateAsyncScope();
        var verifyDb = responseScope.ServiceProvider.GetRequiredService<AppDbContext>();

        async Task VerifySampleReport(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> enabled,
            HttpClient client, InstallationTestView simulated, FieldWorkView after, int before, Func<Task>? checkDevices = null)
        {
            var photo = new EvidenceImageData("image/png", "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=");
            var submit = await client.PostAsJsonAsync(path + "/reports",
                new FieldReportInput(after.Revision, true, "Sample results", null, null, [photo]));
            Assert.True(submit.IsSuccessStatusCode, await submit.Content.ReadAsStringAsync());
            if (checkDevices is not null) await checkDevices();
            var reportRow = await verifyDb.InstallationReports.AsNoTracking().SingleAsync(r => r.JobId == jobId);
            Assert.Equal(simulated.Id, JsonDocument.Parse(reportRow.FieldSnapshotJson!).RootElement.GetProperty("basisTestId").GetInt32());
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync(path + "/trip/start-return",
                new FieldVersion(await Revision(client)))).StatusCode);
            var decision = new FieldDecision(await Revision(client), reportRow.Id, true, null);
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/reports/review", decision)).StatusCode);
            client.DefaultRequestHeaders.Authorization = admin.DefaultRequestHeaders.Authorization;
            var review = await client.PostAsJsonAsync(path + "/reports/review", decision);
            Assert.True(review.IsSuccessStatusCode, await review.Content.ReadAsStringAsync());
            using var sampleOwner = await Login("owner@example.com", enabled);
            var acceptancePath = $"/api/installation-acceptances/{jobId}";
            var acceptanceView = await Read(await sampleOwner.GetAsync(acceptancePath));
            Assert.True(acceptanceView.GetProperty("sampleBasis").GetBoolean());
            Assert.False(acceptanceView.GetProperty("canAcceptSample").GetBoolean());
            var roundView = acceptanceView.GetProperty("round");
            var accept = new AcceptanceDecision(roundView.GetProperty("id").GetInt32(), reportRow.Revision, true, null,
                AcknowledgeSamplePayment: true);
            var decidePath = acceptancePath + "/decision";
            Assert.Equal(HttpStatusCode.Conflict, (await sampleOwner.PostAsJsonAsync(decidePath, accept)).StatusCode);
            var provider = new PayOsRentalDepositTests.AdjustedCheckoutProvider { ManualCheckoutOnly = true };
            using var paymentsEnabled = enabled.WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["TestFixture:SimulationPaymentJobId"] = jobId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                }));
                builder.ConfigureServices(services => services.AddSingleton<IPayOsClient>(provider));
            });
            using var buyer = paymentsEnabled.CreateClient();
            buyer.DefaultRequestHeaders.Authorization = tech.DefaultRequestHeaders.Authorization;
            Assert.Equal(HttpStatusCode.Forbidden, (await buyer.PostAsJsonAsync(decidePath, accept)).StatusCode);
            buyer.DefaultRequestHeaders.Authorization = sampleOwner.DefaultRequestHeaders.Authorization;
            Assert.True((await Read(await buyer.GetAsync(acceptancePath))).GetProperty("canAcceptSample").GetBoolean());
            Assert.Equal(HttpStatusCode.BadRequest, (await buyer.PostAsJsonAsync(decidePath,
                accept with { AcknowledgeSamplePayment = false })).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await buyer.PostAsJsonAsync(decidePath,
                accept with { ReportRevision = accept.ReportRevision + 1 })).StatusCode);
            Assert.Equal(0, provider.Creates);
            var accepted = await buyer.PostAsJsonAsync(decidePath, accept);
            Assert.True(accepted.IsSuccessStatusCode, await accepted.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.Conflict, (await buyer.PostAsJsonAsync(decidePath, accept)).StatusCode);
            Assert.Equal(1, provider.Creates);
            var paidRental = await verifyDb.Set<ElectronicRental>().AsNoTracking().SingleAsync(r => r.AcceptanceId == accept.RoundId);
            var contractPath = $"/api/electronic-rentals/{paidRental.Id}";
            Assert.True((await Read(await buyer.GetAsync(contractPath))).GetProperty("sampleBasis").GetBoolean());
            Assert.Equal(HttpStatusCode.Forbidden, (await buyer.PostAsync(contractPath + "/checkout", null)).StatusCode);
            using var issuer = paymentsEnabled.CreateClient();
            issuer.DefaultRequestHeaders.Authorization = admin.DefaultRequestHeaders.Authorization;
            Assert.False((await Read(await issuer.GetAsync(contractPath))).GetProperty("canCheckout").GetBoolean());
            Assert.Equal(1, provider.Creates);
            var balance = Assert.Single((await Read(await buyer.GetAsync(contractPath + "/payments"))).EnumerateArray());
            Assert.Equal("PENDING", balance.GetProperty("status").GetString());
            Assert.Equal(paidRental.BalanceVnd, balance.GetProperty("amountVnd").GetInt64());
            Assert.Null(paidRental.BalanceVerifiedAt);
            var verifiedPayment = new PayOsVerifiedWebhook(true, "00", balance.GetProperty("orderCode").GetInt64(),
                paidRental.BalanceVnd, balance.GetProperty("paymentLinkId").GetString()!, "sample-balance", now.ToString("O"));
            using var callbackClient = paymentsEnabled.CreateClient();
            for (var repeat = 0; repeat < 2; repeat++)
                Assert.Equal(HttpStatusCode.OK, (await callbackClient.PostAsJsonAsync("/api/payments/payos/webhook",
                    verifiedPayment, new JsonSerializerOptions())).StatusCode);
            var reconciled = await verifyDb.Set<ElectronicRental>().AsNoTracking().SingleAsync(r => r.Id == paidRental.Id);
            Assert.NotNull(reconciled.BalanceVerifiedAt);
            Assert.Null(reconciled.ActivatedAt);
            Assert.Equal(1, provider.Creates);
            Assert.Equal(before, await verifyDb.SensorReadings.CountAsync());
        }

        if (sampleTest && !linkFromStock)
        {
            using var enabled = host.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["TestFixture:SimulationJobId"] = jobId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ["TestFixture:InventorySample"] = "true"
                })));
            using var client = enabled.CreateClient();
            var endpoint = path + "/tests/sample";
            var command = new PrepareInstallationTest(Guid.NewGuid(), view.Revision);
            client.DefaultRequestHeaders.Authorization = admin.DefaultRequestHeaders.Authorization;
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(endpoint, command)).StatusCode);
            client.DefaultRequestHeaders.Authorization = tech.DefaultRequestHeaders.Authorization;
            Assert.True((await Work(client)).CanCreateSample);
            Assert.False(view.CanComplete);
            var before = await verifyDb.SensorReadings.CountAsync();
            var response = await client.PostAsJsonAsync(endpoint, command);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            var simulated = (await Read(response)).Deserialize<InstallationTestView>(json)!;
            Assert.Equal(InstallationTestState.Simulated, simulated.State);
            Assert.Empty(simulated.Snapshot.Configurations);
            Assert.Equal(view.Devices.Count(d => d.LineId.HasValue), simulated.Snapshot.SampleDevices!.Length);
            Assert.DoesNotContain(simulated.Snapshot.SampleDevices, d => d.SerialId == spare.SerialId);
            Assert.Null(simulated.FlightStartedAt);
            Assert.Null(simulated.FlightEndedAt);
            Assert.Equal(4, simulated.Results!.Length);
            Assert.All(simulated.Results, r =>
            {
                Assert.Equal("soil_moisture", Assert.Single(r.Target.Measurements).MeasurementCode);
                Assert.Equal(50m, Assert.Single(r.Observations).Value);
            });
            Assert.Equal(simulated.Id, (await Read(await client.PostAsJsonAsync(endpoint,
                command with { ExecutionId = Guid.NewGuid() }))).GetProperty("id").GetInt32());
            var after = await Work(client);
            Assert.True(after.SampleBasis);
            Assert.True(after.InventorySample);
            Assert.Equal(simulated.Id, after.SamplePreviewId);
            Assert.True(after.CanComplete, after.ReportReadiness?.Reason);
            Assert.False((await Work(tech)).CanComplete);
            Assert.All(after.Devices, device => Assert.False(device.PositionConfirmed));
            Assert.False(await verifyDb.Set<InstallationDeviceSetup>().AnyAsync(d => d.StockSerial.Report.JobId == jobId));
            Assert.False(await verifyDb.Set<InstallationGatewayConfiguration>().AnyAsync(c => c.JobId == jobId));
            // A missing main serial invalidates the sample even when a spare of the same type exists.
            var issued = verifyDb.Set<InstallationStockSerial>().Where(s => s.Id == uav.SerialId);
            Assert.Equal(1, await issued.ExecuteUpdateAsync(u => u.SetProperty(s => s.FieldUnavailableAt, now)));
            Assert.False((await Work(client)).CanComplete);
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(endpoint,
                command with { ExecutionId = Guid.NewGuid() })).StatusCode);
            Assert.Equal(1, await issued.ExecuteUpdateAsync(u => u.SetProperty(s => s.FieldUnavailableAt, (DateTimeOffset?)null)));
            Assert.True((await Work(client)).CanComplete);
            await VerifySampleReport(enabled, client, simulated, after, before);
            return;
        }

        var setupUav = new Uav { Code = $"field-uav-{jobId}", Name = "Installation UAV", Status = "READY", CreatedAt = now };
        var setupGateway = new Gateway { Code = $"field-gateway-{jobId}", Name = "Installation gateway", GatewayType = "UAV_GATEWAY", Status = "READY", CreatedAt = now };
        verifyDb.AddRange(setupUav, setupGateway);
        if (!await verifyDb.Set<SensorType>().AnyAsync(type => type.Code == "soil_moisture"))
            verifyDb.Add(new SensorType { Code = "soil_moisture", Name = "Soil moisture" });
        await verifyDb.SaveChangesAsync();
        var uavSetup = new FieldSetup(0, "uav", setupUav.Code, 10.704m, 106.804m, [], false, null);
        Assert.Equal(HttpStatusCode.Conflict, await Configure(tech, uav, uavSetup));
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PutAsJsonAsync(path + "/reports/draft",
            new FieldReportInput(view.Revision, false, null, null, null, null, geometry))).StatusCode);

        using var guardedHost = host.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton(new FarmRentalTestingOptions(false))));
        using var guardedTech = guardedHost.CreateClient();
        guardedTech.DefaultRequestHeaders.Authorization = tech.DefaultRequestHeaders.Authorization;
        Assert.False((await Work(guardedTech)).CanConfigureFarm);
        if (linkFromStock)
        {
            Assert.True((await Work(guardedTech)).CanLinkFarm);
            var north = survey.Zones.OrderBy(z => z.Name).First().Id;
            var board = view.Devices.First(d => d.ZoneId == north && d.DeploymentRole == "SENSOR_GATEWAY");
            var probe = view.Devices.First(d => d.ZoneId == north && d.DeploymentRole != "SENSOR_GATEWAY");
            Assert.Equal("NODEMCU_V2_ESP12E", board.SensorBoardCode);
            foreach (var code in new[] { "air_temperature", "air_humidity" })
                if (!await verifyDb.Set<SensorType>().AnyAsync(t => t.Code == code))
                    verifyDb.Add(new SensorType { Code = code, Name = code });
            await verifyDb.SaveChangesAsync();
            await verifyDb.Set<InventoryDeviceType>().Where(t => t.Id == probe.TypeId)
                .ExecuteUpdateAsync(u => u.SetProperty(t => t.DriverCode, "DHT11"));
            Assert.Equal(HttpStatusCode.NoContent, await Configure(guardedTech, board,
                new(0, "gateway", null, 10.7012m, 106.8012m, [], false, null, PhysicalSerialId: board.SerialId)));
            Assert.Equal(HttpStatusCode.NoContent, await Configure(guardedTech, probe,
                new(0, "sensor", null, 10.7015m, 106.8015m, [], false, null)));
            var secondProbe = view.Devices.First(d => d.ZoneId == north && d.TypeId == probe.TypeId && d.SerialId != probe.SerialId);
            var south = survey.Zones.Single(z => z.Id != north).Id;
            var southProbe = view.Devices.First(d => d.ZoneId == south && d.TypeId == probe.TypeId);
            var southBoard = view.Devices.First(d => d.ZoneId == south && d.TypeId == board.TypeId);
            Assert.Equal(HttpStatusCode.NoContent, await Configure(guardedTech, secondProbe,
                new(0, "sensor", null, 10.7015m, 106.802m, [], false, null)));
            Assert.Equal(HttpStatusCode.NoContent, await Configure(guardedTech, southBoard,
                new(0, "gateway", null, 10.7012m, 106.8055m, [], false, null, PhysicalSerialId: southBoard.SerialId)));
            Assert.Equal(HttpStatusCode.NoContent, await Configure(guardedTech, southProbe,
                new(0, "sensor", null, 10.7015m, 106.8055m, [], false, null)));
            FieldWiring[] wires = [new(board.SerialId, probe.SerialId, "GPIO5"), new(board.SerialId, secondProbe.SerialId, "GPIO4"),
                new(southBoard.SerialId, southProbe.SerialId, "GPIO5")];
            var first = await guardedTech.PutAsJsonAsync(path + "/reports/draft",
                new FieldReportInput(await Revision(guardedTech), false, null, null, null, null, Wiring: [wires[0]]));
            Assert.True(first.IsSuccessStatusCode, await first.Content.ReadAsStringAsync());
            var partialDraft = await Work(guardedTech);
            Assert.Equal(wires[0], Assert.Single(partialDraft.Wiring!));
            Assert.Contains("Raspberry Pi", Assert.Single(partialDraft.SetupIssues!).Value);
            var save = await guardedTech.PutAsJsonAsync(path + "/reports/draft",
                new FieldReportInput(partialDraft.Revision, false, null, null, null, null, Wiring: wires));
            Assert.True(save.IsSuccessStatusCode, await save.Content.ReadAsStringAsync());
            var beforePi = await Work(guardedTech);
            Assert.Equal(wires, beforePi.Wiring);
            Assert.All(new[] { board.SerialId, southBoard.SerialId }, id =>
                Assert.Contains("Raspberry Pi", beforePi.SetupIssues?.GetValueOrDefault(id)));
            Assert.False(await verifyDb.Set<InstallationGatewayConfiguration>().AnyAsync(c => c.JobId == jobId));
            var assign = path + "/connections/assign-uav";
            var link = new FieldUavAssignment(await Revision(guardedTech), uav.SerialId, gateway.SerialId, ConfirmFarm: true);
            Assert.Equal(HttpStatusCode.Conflict, (await guardedTech.PutAsJsonAsync(assign, link with { UavGatewaySerialId = spare.SerialId })).StatusCode);
            var ground = link with { UavSerialId = null, ConfirmPiOnly = true };
            Assert.Equal(HttpStatusCode.Conflict, (await guardedTech.PutAsJsonAsync(assign, ground with { UavGatewaySerialId = board.SerialId })).StatusCode);
            var confirmation = await guardedTech.PutAsJsonAsync(assign, ground);
            Assert.True(confirmation.IsSuccessStatusCode, await confirmation.Content.ReadAsStringAsync());
            var prepared = await Work(guardedTech);
            Assert.False(prepared.FarmLinked);
            foreach (var (gatewaySerial, expectedSensors) in new[]
            {
                (board.SerialId, new[] { probe.SerialId, secondProbe.SerialId }),
                (southBoard.SerialId, new[] { southProbe.SerialId })
            })
            {
                var status = await Read(await guardedTech.GetAsync($"/api/installation-jobs/{jobId}/device-setup/{gatewaySerial}"));
                Assert.False(status.TryGetProperty("deviceSecret", out _));
                Assert.False(status.TryGetProperty("provisioningSecret", out _));
                var options = status.Deserialize<DeviceSetupView>(json)!;
                Assert.True(options.CanEdit);
                Assert.Equal(gatewaySerial, options.SerialId);
                Assert.DoesNotContain(options.Checks, c => c.Code == "credential");
                Assert.Contains(options.Checks, c => c.Code == "piManagedEsp" && c.Status == "WAITING");
                Assert.Contains(options.Checks, c => c.Code == "piCredential" && c.Status == "ACTION_REQUIRED");
                Assert.Equal(expectedSensors.Order(), options.Sensors.Select(x => x.SerialId).Order());
                foreach (var sensorId in expectedSensors)
                {
                    var placedSensor = prepared.Devices.Single(x => x.SerialId == sensorId);
                    Assert.False(placedSensor.Passed);
                    Assert.Equal(2, placedSensor.LatestReadings!.Count);
                    Assert.All(placedSensor.LatestReadings, sample =>
                    {
                        Assert.Null(sample.Value);
                        Assert.Null(sample.MeasuredAt);
                    });
                }
            }
            Assert.True(prepared.Devices.Single(d => d.SerialId == gateway.SerialId).PositionConfirmed);
            var receiver = await verifyDb.Gateways.AsNoTracking().SingleAsync(g => g.SerialNumber == gateway.Serial);
            Assert.Null(receiver.UavId);
            var initial = await verifyDb.Set<InstallationGatewayConfiguration>().AsNoTracking()
                .Where(c => c.JobId == jobId && c.SupersededAt == null).ToArrayAsync();
            Assert.True(initial.Length == 2, JsonSerializer.Serialize(prepared.SetupIssues));
            Assert.All(initial, c => Assert.Contains("GROUND_COMMISSIONING", c.PayloadJson));
            await using var groundScope = guardedHost.Services.CreateAsyncScope();
            var fields = groundScope.ServiceProvider.GetRequiredService<IInstallationFieldRepository>();
            var offers = await fields.DeviceConfigurationsAsync(receiver.Id, now, default);
            Assert.Equal(2, offers.Length);
            Assert.All(offers, offer =>
            {
                Assert.Null(offer.Configuration.MountedUavId);
                Assert.Equal("GROUND_COMMISSIONING", offer.Configuration.CommissioningScope);
                Assert.Equal(gateway.SerialId, offer.Configuration.UavGatewaySerialId);
                Assert.Equal(offer.Configuration.Sensors.Length, offer.Configuration.SetupSensors?.Length);
            });
            Assert.Empty(await fields.DeviceConfigurationsAsync(setupGateway.Id, now, default));
            Assert.Equal(HttpStatusCode.Conflict, (await guardedTech.PostAsJsonAsync(path + "/tests",
                new { expectedRevision = prepared.Revision, executionId = Guid.NewGuid() })).StatusCode);
            if (sampleTest)
            {
                var endpoint = path + "/tests/sample";
                var command = new PrepareInstallationTest(Guid.NewGuid(), prepared.Revision);
                Assert.False(prepared.CanCreateSample);
                Assert.Equal(HttpStatusCode.Forbidden, (await guardedTech.PostAsJsonAsync(endpoint, command)).StatusCode);
                using var enabled = guardedHost.WithWebHostBuilder(builder =>
                    builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["TestFixture:SimulationJobId"] = jobId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        ["TestFixture:InventorySample"] = "true"
                    })));
                using var client = enabled.CreateClient();
                client.DefaultRequestHeaders.Authorization = admin.DefaultRequestHeaders.Authorization;
                Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(endpoint, command)).StatusCode);
                client.DefaultRequestHeaders.Authorization = tech.DefaultRequestHeaders.Authorization;
                Assert.True((await Work(client)).CanCreateSample);
                Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(endpoint, command with { ExpectedRevision = -1 })).StatusCode);
                Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(endpoint, command)).StatusCode);
                var otherBoard = view.Devices.Single(d => d.ZoneId == north && d.TypeId == board.TypeId && d.SerialId != board.SerialId);
                var third = view.Devices.Single(d => d.ZoneId == north && d.TypeId == probe.TypeId &&
                    d.SerialId != probe.SerialId && d.SerialId != secondProbe.SerialId);
                Assert.Equal(HttpStatusCode.NoContent, await Configure(client, otherBoard,
                    new(0, "gateway", null, 10.7025m, 106.8012m, [], false, null, PhysicalSerialId: otherBoard.SerialId)));
                Assert.Equal(HttpStatusCode.NoContent, await Configure(client, third,
                    new(0, "sensor", null, 10.702m, 106.8015m, [], false, null)));
                var sampleWork = await Work(client);
                var confirmations = sampleWork.Verification!.Checks.Where(check => check.Required && check.Kind != "boundary" &&
                        !sampleWork.Verification.Results.Any(result => result.Id == check.Id))
                    .Select(check => new VerificationInput(check.Id, "VERIFIED", check.SurveyValue ?? "Confirmed on site")).ToArray();
                var saved = await client.PutAsJsonAsync(path + "/reports/draft",
                    new FieldReportInput(sampleWork.Revision, false, null, null, null, null, Verification: confirmations,
                        Wiring: [.. wires, new(otherBoard.SerialId, third.SerialId, "GPIO5")]));
                Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());
                await Read(await admin.PostAsync($"/api/gateways/{receiver.Id}/credential", null));
                command = command with { ExpectedRevision = await Revision(client) };
                var before = await verifyDb.SensorReadings.CountAsync();
                var response = await client.PostAsJsonAsync(endpoint, command);
                Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
                var simulated = (await Read(response)).Deserialize<InstallationTestView>(json)!;
                Assert.Equal(InstallationTestState.Simulated, simulated.State);
                Assert.Null(simulated.FlightStartedAt);
                Assert.Null(simulated.FlightEndedAt);
                Assert.Equal(uav.SerialId, simulated.Snapshot.SampleUavSerialId);
                Assert.Equal(4, simulated.Results!.Length);
                Assert.All(simulated.Results, result =>
                {
                    Assert.Equal(InstallationTestSensorStatus.Passed, result.Status);
                    Assert.Equal(2, result.Observations.Count);
                    Assert.Single(result.Observations.Select(o => o.SampleKey).Distinct());
                });
                Assert.Equal(simulated.Id, (await Read(await client.PostAsJsonAsync(endpoint, command))).GetProperty("id").GetInt32());
                Assert.Equal(simulated.Id, (await Read(await client.PostAsJsonAsync(endpoint, command with { ExecutionId = Guid.NewGuid() }))).GetProperty("id").GetInt32());
                var after = await Work(client);
                Assert.True(after.SampleBasis);
                Assert.False(after.InventorySample);
                Assert.Equal(simulated.Id, after.SamplePreviewId);
                Assert.True(after.CanComplete, after.ReportReadiness?.Reason);
                Assert.False(after.FarmLinked);
                Assert.False((await Work(guardedTech)).CanComplete);
                Assert.Single(await verifyDb.Set<InstallationTestAttempt>().Where(a => a.InstallationJobId == jobId).ToArrayAsync());
                Assert.Equal(before, await verifyDb.SensorReadings.CountAsync());
                Assert.Empty(await fields.PollTestsAsync(receiver.Id, now, default));
                Assert.False(await verifyDb.GroundSessions.AnyAsync(g => g.JobId == jobId));
                Assert.False(await verifyDb.Set<InstallationGatewayConfiguration>().AnyAsync(g => g.JobId == jobId &&
                    (g.SensorGatewayAcknowledgedAt != null || g.UavGatewayAcknowledgedAt != null)));

                var changedPin = await client.PutAsJsonAsync(path + "/reports/draft",
                    new FieldReportInput(after.Revision, false, null, null, null, null,
                        Wiring: [.. wires, new(otherBoard.SerialId, third.SerialId, "GPIO4")]));
                Assert.True(changedPin.IsSuccessStatusCode, await changedPin.Content.ReadAsStringAsync());
                var stale = await Work(client);
                Assert.Null(stale.SamplePreviewId);
                Assert.False(stale.CanComplete);
                var regenerate = await client.PostAsJsonAsync(endpoint, new PrepareInstallationTest(Guid.NewGuid(), stale.Revision));
                Assert.True(regenerate.IsSuccessStatusCode, await regenerate.Content.ReadAsStringAsync());
                var fresh = (await Read(regenerate)).Deserialize<InstallationTestView>(json)!;
                Assert.NotEqual(simulated.Id, fresh.Id);
                Assert.Null(fresh.Snapshot.SampleDevices);
                after = await Work(client);
                Assert.Equal(fresh.Id, after.SamplePreviewId);
                Assert.Equal(before, await verifyDb.SensorReadings.CountAsync());
                await VerifySampleReport(enabled, client, fresh, after, before, async () =>
                {
                    Assert.Empty(await fields.DeviceConfigurationsAsync(receiver.Id, now, default));
                });
                return;
            }
            if (groundTest)
            {
                using var device = guardedHost.CreateClient();
                await VerifyGroundTest(guardedHost, guardedTech, admin, device, verifyDb, path, jobId, receiver, actor, now,
                    offers.Single(x => x.Configuration.SensorGatewaySerialId == southBoard.SerialId),
                    (PaidInstallationWorkflowTests.TestClock)groundScope.ServiceProvider.GetRequiredService<TimeProvider>());
                return;
            }
            // Exercise the unavailable-driver path explicitly now that startup publishes DHT11.
            await verifyDb.SensorDriverDefinitions.Where(d => d.DriverCode == "DHT11" && d.Release.BoardType == "ESP8266")
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.Status, "DEPRECATED"));
            for (var i = 0; i < 2; i++)
            {
                var response = await guardedTech.PutAsJsonAsync(assign, link with { ExpectedRevision = await Revision(guardedTech) });
                Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
                var linked = await Work(guardedTech);
                Assert.True(linked.FarmLinked);
                Assert.Equal(wires, linked.Wiring);
                Assert.True(linked.SetupIssues?.GetValueOrDefault(board.SerialId)?.Contains("driver firmware") == true,
                    JsonSerializer.Serialize(linked.SetupIssues));
                Assert.Null(linked.Devices.Single(d => d.SerialId == gateway.SerialId).Latitude);
                Assert.Null(linked.Devices.Single(d => d.SerialId == uav.SerialId).Latitude);
            }
            var pi = await verifyDb.Gateways.AsNoTracking().SingleAsync(g => g.SerialNumber == gateway.Serial);
            Assert.Equal(uav.Serial, (await verifyDb.Uavs.SingleAsync(u => u.Id == pi.UavId)).SerialNumber);
            Assert.False(await verifyDb.GatewayCredentials.AnyAsync(c => c.GatewayId == pi.Id));
            var configurations = verifyDb.Set<InstallationGatewayConfiguration>().Where(c => c.JobId == jobId);
            await using var mountedScope = guardedHost.Services.CreateAsyncScope();
            var mounted = await mountedScope.ServiceProvider.GetRequiredService<IInstallationFieldRepository>()
                .DeviceConfigurationsAsync(receiver.Id, now, default);
            Assert.Equal(2, mounted.Length);
            foreach (var version in mounted)
            {
                var old = offers.Single(x => x.Configuration.SensorGatewaySerialId == version.Configuration.SensorGatewaySerialId);
                Assert.Equal(pi.UavId, version.Configuration.MountedUavId);
                Assert.Null(version.Configuration.CommissioningScope);
                Assert.True(version.Version > old.Version);
                Assert.NotEqual(old.Hash, version.Hash);
                Assert.Null(version.UavGatewayAcknowledgedAt);
                Assert.Null(version.SensorGatewayAcknowledgedAt);
            }
            Assert.Equal(4, await configurations.CountAsync());
            Assert.Equal(2, await configurations.CountAsync(c => c.SupersededAt == null));
            var originalIds = initial.Select(c => c.Id).ToArray();
            Assert.Equal(2, await configurations.CountAsync(c => originalIds.Contains(c.Id) && c.SupersededAt != null));
            var fault = await guardedTech.PostAsJsonAsync(path + $"/devices/{gateway.SerialId}/faults",
                new FieldFault(await Revision(guardedTech), spare.SerialId, "Receiver damaged", null));
            Assert.True(fault.IsSuccessStatusCode, await fault.Content.ReadAsStringAsync());
            var swap = await guardedTech.PutAsJsonAsync(assign, link with { ExpectedRevision = await Revision(guardedTech), UavGatewaySerialId = spare.SerialId });
            Assert.True(swap.IsSuccessStatusCode, await swap.Content.ReadAsStringAsync());
            Assert.Equal(wires, (await Work(guardedTech)).Wiring);
            Assert.Null((await verifyDb.Gateways.AsNoTracking().SingleAsync(g => g.Id == pi.Id)).UavId);
            Assert.Equal(2, await configurations.CountAsync(c => c.SupersededAt == null && c.Registration.UavGateway.SerialNumber == spare.Serial));
            var replacementBoard = view.Devices.Single(d => d.TypeId == board.TypeId && d.LineId is null);
            Assert.False(await verifyDb.Gateways.AnyAsync(g => g.SerialNumber == replacementBoard.Serial));
            var replace = await guardedTech.PostAsJsonAsync(path + $"/devices/{board.SerialId}/faults",
                new FieldFault(await Revision(guardedTech), replacementBoard.SerialId, "Sensor Gateway damaged", null));
            Assert.True(replace.IsSuccessStatusCode, await replace.Content.ReadAsStringAsync());
            Assert.False(await verifyDb.GatewaySensorRegistrations.AnyAsync(r =>
                r.SensorGateway.SerialNumber == board.Serial && r.RevokedAt == null));
            Assert.Equal(HttpStatusCode.NoContent, await Configure(guardedTech, replacementBoard,
                new(0, "gateway", null, 10.7012m, 106.8012m, [], false, null, PhysicalSerialId: replacementBoard.SerialId)));
            var rewired = wires.Select(w => w.GatewaySerialId == board.SerialId ?
                w with { GatewaySerialId = replacementBoard.SerialId } : w).ToArray();
            var update = await guardedTech.PutAsJsonAsync(path + "/reports/draft",
                new FieldReportInput(await Revision(guardedTech), false, null, null, null, null, Wiring: rewired));
            Assert.True(update.IsSuccessStatusCode, await update.Content.ReadAsStringAsync());
            Assert.True(await configurations.AnyAsync(c => c.SupersededAt == null &&
                c.Registration.SensorGateway.SerialNumber == replacementBoard.Serial && c.Registration.UavGateway.SerialNumber == spare.Serial),
                JsonSerializer.Serialize((await Work(guardedTech)).SetupIssues));
            return;
        }
        Assert.Equal(HttpStatusCode.Conflict, await Configure(guardedTech, uav, uavSetup));
        Assert.Equal(HttpStatusCode.BadRequest, await Configure(tech, uav, uavSetup with { Latitude = 11, PositionAdjustmentReason = "Outside Farm" }));
        Assert.Equal(HttpStatusCode.Conflict, await Configure(tech, spare, uavSetup));
        Assert.Equal(HttpStatusCode.NoContent, await Configure(tech, uav, uavSetup with { ProposedPointKey = Guid.NewGuid() }));
        Assert.Null(Assert.Single((await Work(tech)).Devices, device => device.SerialId == uav.SerialId).ProposedPointKey);
        var gatewaySetup = new FieldSetup(0, "gateway", setupGateway.Code, null, null, [], false, null);
        Assert.Equal(HttpStatusCode.BadRequest, await Configure(tech, gateway, gatewaySetup with { Latitude = 10.704m, Longitude = 106.804m }));
        Assert.Equal(HttpStatusCode.NoContent, await Configure(tech, gateway, gatewaySetup));
        var foreignSerial = await SeedForeignStockSerialAsync(verifyDb, jobId, gateway, actor, now);
        Assert.Equal(HttpStatusCode.Conflict, await Configure(tech, gateway with { SerialId = foreignSerial }, gatewaySetup));

        var orderedZones = survey.Zones.OrderBy(zone => zone.Name).ToArray();
        var zoneA = orderedZones[0];
        var zoneB = orderedZones[1];
        var zoneDevices = view.Devices.Where(device => device.ZoneId == zoneA.Id && device.DeploymentRole != "SENSOR_GATEWAY").ToArray();
        var otherZone = Assert.Single(view.Devices, device => device.ZoneId == zoneB.Id && device.DeploymentRole != "SENSOR_GATEWAY");
        var sensor = new FieldSetup(0, "sensor", $"field-sensor-{jobId}", 10.7015m, 106.8015m,
            [new("soil_moisture", "probe")], false, null);
        Assert.Equal(HttpStatusCode.BadRequest, await Configure(tech, otherZone, sensor));
        var adjusted = sensor with { Latitude = 10.7017m, RawGpsLatitude = 10.6999m, RawGpsLongitude = sensor.Longitude };
        Assert.Equal(HttpStatusCode.BadRequest, await Configure(tech, zoneDevices[0], adjusted));
        Assert.Equal(HttpStatusCode.NoContent, await Configure(tech, zoneDevices[0], adjusted with { PositionAdjustmentReason = "GPS outside Zone" }));
        Assert.Equal(HttpStatusCode.NoContent, await Configure(tech, zoneDevices[1], sensor with
        {
            Latitude = 10.702m, Longitude = 106.8015m,
            Channels = [new("soil_moisture", "second-probe")],
        }));
        Assert.Equal(HttpStatusCode.NoContent, await Configure(tech, zoneDevices[2], new FieldSetup(0, "sensor", null,
            10.7015m, 106.802m, [], false, null)));
        Assert.Equal(HttpStatusCode.NoContent, await Configure(tech, otherZone, new FieldSetup(0, "sensor", null,
            10.7015m, 106.8055m, [], false, null)));

        FieldDevice? thirdSensor = null;
        if (verifyActivation)
        {
            thirdSensor = Assert.Single(view.Devices, device => device.ZoneId == orderedZones[2].Id && device.DeploymentRole != "SENSOR_GATEWAY");
            Assert.Equal(HttpStatusCode.NoContent, await Configure(tech, thirdSensor, new FieldSetup(0, "sensor", null,
                10.7055m, 106.8015m, [], false, null)));
        }
        var beforeFault = await Work(tech);
        var placed = Assert.Single(beforeFault.Devices, device => device.SerialId == zoneDevices[0].SerialId);
        Assert.Equal((10.6999m, 10.7017m, "GPS outside Zone"), (placed.RawGpsLatitude, placed.Latitude, placed.PositionAdjustmentReason));
        Assert.Null(placed.ProposedPointKey);
        Assert.True(placed.PositionConfirmed);
        var confirmedGateway = Assert.Single(beforeFault.Devices, device => device.SerialId == gateway.SerialId);
        Assert.True(confirmedGateway.PositionConfirmed);
        Assert.Null(confirmedGateway.Latitude);
        Assert.Null(confirmedGateway.Longitude);
        Assert.Equal(actor, confirmedGateway.ConfirmedByUserId);
        Assert.NotNull(confirmedGateway.ConfirmedAt);

        Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(path + $"/devices/{uav.SerialId}/faults",
            new FieldFault(beforeFault.Revision, spare.SerialId, "Aircraft power failure", []))).StatusCode);
        var replacement = Assert.Single((await Work(tech)).Devices, device => device.SerialId == spare.SerialId);
        Assert.Null(replacement.ProposedPointKey);
        Assert.False(replacement.PositionConfirmed);
        Assert.Equal(HttpStatusCode.NoContent, await Configure(tech, replacement, uavSetup with { ProposedPointKey = null }));
        var history = await db.Set<InstallationDeviceSetup>().AsNoTracking()
            .Where(setup => setup.StockSerialId == uav.SerialId || setup.StockSerialId == spare.SerialId).ToArrayAsync();
        Assert.All(history, setup => Assert.Null(setup.ProposedPointKey));
        Assert.NotNull(Assert.Single(history, setup => setup.StockSerialId == uav.SerialId).ReleasedAt);
        var current = Assert.Single(history, setup => setup.ReleasedAt == null);
        Assert.Equal(spare.SerialId, current.StockSerialId);
        Assert.Equal(survey.FarmId, current.FarmId);
        Assert.Null(current.ZoneId);
        Assert.Null((await verifyDb.Gateways.AsNoTracking().SingleAsync(item => item.Id == setupGateway.Id)).UavId);
        var gatewayRows = view.Devices.Where(device => device.DeploymentRole == "SENSOR_GATEWAY").ToArray();
        var gateways = new List<Gateway>();
        var firstZoneGateway = 0;
        foreach (var item in gatewayRows)
        {
            var latitude = item.ZoneId == zoneA.Id ? (firstZoneGateway++ == 0 ? 10.7012m : 10.7025m)
                : item.ZoneId == zoneB.Id ? 10.7012m : 10.7052m;
            var longitude = item.ZoneId == zoneB.Id ? 106.806m : 106.8012m;
            var device = new Gateway { Code = $"field-sg-{item.SerialId}", Name = "Sensor Gateway", GatewayType = "SENSOR_GATEWAY", Status = "READY", CreatedAt = now };
            verifyDb.Add(device);
            await verifyDb.SaveChangesAsync();
            gateways.Add(device);
            Assert.Equal(HttpStatusCode.NoContent, await Configure(tech, item, new FieldSetup(0, "gateway", device.Code,
                latitude, longitude, [], false, null)));
        }
        if (sandbox is not null)
        {
            // Bind the fixture identities to the actual replacement and issued receiver.
            setupUav.SerialNumber = replacement.Serial;
            setupGateway.SerialNumber = gateway.Serial;
            await verifyDb.SaveChangesAsync();
        }
        await VerifyInstallationConnectionsAsync(tech, guardedTech, admin, host, verifyDb, path, jobId,
            replacement.SerialId, gateway.SerialId, gatewayRows, gateways.ToArray(), zoneDevices, otherZone, setupGateway, foreignSerial,
            thirdSensor, verifyMismatch);
    }

    // Exercise the same pending Farm and session with real HTTP authorization and an isolated encrypted store.
    private static async Task VerifyCommissioningEnvironments(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host,
        HttpClient technician, Gateway receiver, string key, string path, int jobId, int serial, Guid sessionId)
    {
        var directory = Directory.CreateTempSubdirectory("mf01-bootstrap-");
        try
        {
            foreach (var name in new[] { "Development", "Production" })
            {
                using var scoped = host.WithWebHostBuilder(builder => builder.UseEnvironment(name)
                    .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["DeviceBootstrap:Directory"] = directory.FullName
                    })));
                using var tech = scoped.CreateClient();
                using var pi = scoped.CreateClient();
                Assert.Equal(name, scoped.Services.GetRequiredService<Microsoft.Extensions.Hosting.IHostEnvironment>().EnvironmentName);
                tech.DefaultRequestHeaders.Authorization = technician.DefaultRequestHeaders.Authorization;
                pi.DefaultRequestHeaders.Add("X-Gateway-Code", receiver.Code);
                pi.DefaultRequestHeaders.Add("X-Api-Key", key);
                var gateway = $"/api/device/gateways/{receiver.Id}";
                var bootstrap = $"{path}/sensor-gateways/{serial}/bootstrap";
                var session = await tech.GetAsync($"{path}/ground-tests/{sessionId}");
                var next = await pi.GetAsync($"{gateway}/installation-ground-tests/next");
                var targets = (await Read(await pi.GetAsync($"{gateway}/installation-setup-targets"))).EnumerateArray();
                var configs = (await Read(await pi.GetAsync($"{gateway}/sensor-configurations"))).EnumerateArray();
                Assert.Equal(HttpStatusCode.Forbidden, (await pi.GetAsync($"{gateway}/collection-targets")).StatusCode);
                if (name == "Production")
                {
                    Assert.Equal(HttpStatusCode.NotFound, session.StatusCode);
                    Assert.Equal(HttpStatusCode.NotFound, next.StatusCode);
                    Assert.Empty(targets);
                    Assert.Empty(configs);
                    Assert.Equal(HttpStatusCode.Forbidden, (await tech.GetAsync(bootstrap)).StatusCode);
                    continue;
                }

                Assert.Equal(sessionId, (await Read(session)).GetProperty("sessionId").GetGuid());
                Assert.Equal(sessionId, (await Read(next)).GetProperty("sessionId").GetGuid());
                Assert.Single(configs);
                var target = Assert.Single(targets, item => item.GetProperty("serialId").GetInt32() == serial)
                    .Deserialize<InstallationBootstrapTarget>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
                Assert.Equal(jobId, target.JobId);
                var publish = $"{gateway}/installation-jobs/{jobId}/sensor-bootstrap/{target.SensorGatewayId}";
                var payload = new
                {
                    schemaVersion = 1, deviceCode = target.SensorNodeCode, nodeId = target.SensorNodeId,
                    target.FarmId, target.ZoneId, gatewaySsid = "test-network", gatewayBaseUrl = "http://192.168.4.1",
                    gatewayPassword = Guid.NewGuid().ToString("N"), deviceSecret = Guid.NewGuid().ToString("N"),
                    provisioningSecret = Guid.NewGuid().ToString("N")
                };
                Assert.Equal(HttpStatusCode.OK, (await pi.PutAsJsonAsync(publish, payload)).StatusCode);
                var result = await tech.GetAsync(bootstrap);
                Assert.True(result.Headers.CacheControl?.NoStore);
                Assert.Equal(target.SensorNodeId, (await Read(result)).GetProperty("nodeId").GetInt32());
                var cipher = await File.ReadAllTextAsync(Assert.Single(directory.GetFiles("*.protected")).FullName);
                Assert.DoesNotContain(payload.deviceSecret, cipher);
                Assert.DoesNotContain(payload.provisioningSecret, cipher);
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task VerifyGroundTest(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host,
        HttpClient technician, HttpClient admin, HttpClient pi, AppDbContext db,
        string path, int jobId, Gateway receiver, int actor, DateTimeOffset now, FieldConfigurationVersion offer,
        PaidInstallationWorkflowTests.TestClock clock)
    {
        const string definition = """
            {"driverCode":"DHT11","driverVersion":"1.0.0","displayName":"DHT11","interfaceType":"DIGITAL",
             "supportedBoardTypes":["ESP8266"],"measurements":[{"measurementCode":"TEMPERATURE","defaultChannelCode":"temperature","unit":"C"},
             {"measurementCode":"HUMIDITY","defaultChannelCode":"humidity","unit":"%"}],
             "requiredPins":["data"],"pinConstraints":{"data":[4,5]},"configurationSchema":{"type":"object","additionalProperties":false,
             "properties":{"pin":{"type":"integer","enum":[4,5]},"enabled":{"type":"boolean","default":true}},"required":["pin","enabled"]}}
            """;
        var manifest = FarmMonitoring.Application.Features.DeviceIntegration.DriverCatalog.DriverManifestRules.Parse(
            JsonSerializer.Deserialize<JsonElement>("{\"schemaVersion\":1,\"boardType\":\"ESP8266\",\"firmwareVersion\":\"1.9.8\",\"drivers\":[" + definition + "]}"));
        var row = await db.Set<InstallationGatewayConfiguration>().AsNoTracking().Include(x => x.Registration).SingleAsync(x => x.Id == offer.Id);
        var registration = row.Registration;
        var serial = offer.Configuration.SensorGatewaySerialId;
        var root = path + "/ground-tests";
        var device = $"/api/device/gateways/{receiver.Id}/installation-ground-tests";
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(root)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(root + "/history")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await technician.GetAsync(
            "/api/installation-jobs/2147483647/field-work/ground-tests/history")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await pi.GetAsync(device + "/next")).StatusCode);
        var key = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));
        db.GatewayCredentials.Add(new GatewayCredential { GatewayId = receiver.Id, KeyPrefix = key[..8], CreatedAt = now,
            KeyHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key))) });
        db.Add(new DriverManifestRelease { BoardType = "ESP8266", FirmwareVersion = "1.9.8", ManifestHash = manifest.Hash,
            ManifestJson = manifest.Json, Source = "fixture", PublishedByUserId = actor, PublishedAt = now,
            Drivers = [new() { DriverCode = "DHT11", DriverVersion = "1.0.0", DisplayName = "DHT11", InterfaceType = "DIGITAL", DefinitionJson = definition }] });
        await db.Gateways.Where(g => g.Id == receiver.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.LastSeenAt, now));
        await db.SaveChangesAsync();
        pi.DefaultRequestHeaders.Add("X-Gateway-Code", receiver.Code);
        pi.DefaultRequestHeaders.Add("X-Api-Key", key);
        Assert.Equal(HttpStatusCode.Forbidden, (await pi.GetAsync("/api/device/gateways/2147483647/installation-ground-tests/next")).StatusCode);
        async Task<int> Revision() => (await Read(await technician.GetAsync(path))).GetProperty("revision").GetInt32();
        var gatewayPath = $"/api/device/gateways/{receiver.Id}";
        var provisioning = gatewayPath + "/sensor-configurations";
        var catalogRequest = new { sourceGatewayId = registration.SensorGatewayId,
            manifest = JsonSerializer.Deserialize<JsonElement>(manifest.Json) };
        var catalog = await Read(await pi.PutAsJsonAsync(gatewayPath + "/driver-catalog", catalogRequest));
        Assert.True(catalog.GetProperty("matchesPublishedManifest").GetBoolean());
        Assert.Equal(manifest.Hash, catalog.GetProperty("manifestHash").GetString());
        Assert.False(catalog.GetProperty("demoMode").GetBoolean());
        async Task AssertPendingFarm()
        {
            Assert.False(await db.Farms.AnyAsync(f => f.Id == offer.Configuration.FarmId && f.IsActive));
            Assert.False(await db.RentalContracts.AnyAsync(c => c.FarmId == offer.Configuration.FarmId));
            Assert.Equal(HttpStatusCode.Forbidden, (await pi.GetAsync(gatewayPath + "/collection-targets")).StatusCode);
        }
        await AssertPendingFarm();
        var rebuild = await technician.PutAsJsonAsync(path + "/reports/draft", new { expectedRevision = await Revision(), retryAutomaticSetup = true, complete = false });
        Assert.True(rebuild.IsSuccessStatusCode, await rebuild.Content.ReadAsStringAsync());
        var field = await Read(await technician.GetAsync(path));
        Assert.True(field.GetProperty("canWork").GetBoolean());
        Assert.True(field.GetProperty("canLinkFarm").GetBoolean());
        Assert.False(field.GetProperty("farmLinked").GetBoolean());
        var board = Assert.Single(field.GetProperty("devices").EnumerateArray(), d => d.GetProperty("serialId").GetInt32() == serial);
        Assert.True(board.GetProperty("positionConfirmed").GetBoolean());
        Assert.True(board.GetProperty("lineId").GetInt32() > 0);
        Assert.Equal("SENSOR_GATEWAY", board.GetProperty("deploymentRole").GetString());
        // An idle Pi must not queue behind inventory/configuration writers on a different connection.
        await using (var writer = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7040501)");
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            Assert.Equal(JsonValueKind.Null, (await Read(await pi.GetAsync(device + "/next", deadline.Token))).ValueKind);
            // A readiness preview without a live session must also avoid the global writer locks.
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(74611001)");
            var preview = await Read(await technician.GetAsync(root + "/readiness?sensorGatewaySerialIds=" + serial, deadline.Token));
            Assert.True(preview.GetProperty("canPrepare").GetBoolean());
            await writer.RollbackAsync();
        }
        var ready = await Read(await technician.GetAsync(root + "/readiness?sensorGatewaySerialIds=" + serial));
        Assert.True(ready.GetProperty("canPrepare").GetBoolean(), ready.ToString() + " " +
            (await Read(await technician.GetAsync(path))).GetProperty("setupIssues").ToString());
        Assert.False(ready.GetProperty("canStart").GetBoolean());
        var reconcile = $"{gatewayPath}/installation-jobs/{jobId}/sensor-bootstrap/{serial}/reconcile";
        var originalRevision = await Revision();
        var firstReconcile = await Read(await pi.PostAsJsonAsync(reconcile, new { }));
        var repeated = await Read(await pi.PostAsJsonAsync(reconcile, new { }));
        Assert.Equal(firstReconcile.GetProperty("id").GetInt32(), repeated.GetProperty("id").GetInt32());
        Assert.Equal(firstReconcile.GetProperty("payloadHash").GetString(), repeated.GetProperty("payloadHash").GetString());
        Assert.Equal(originalRevision, await Revision());
        Assert.Equal(HttpStatusCode.Forbidden, (await pi.PostAsJsonAsync(
            $"{gatewayPath}/installation-jobs/2147483647/sensor-bootstrap/{serial}/reconcile", new { })).StatusCode);
        // A valid registration must not authorize a different Zone, even on the same Farm.
        var zone = offer.Configuration.ZoneId;
        var otherZone = await db.Zones.Where(z => z.FarmId == offer.Configuration.FarmId && z.Id != zone)
            .Select(z => z.Id).FirstAsync();
        var nodes = db.SensorNodes.Where(n => n.Id == registration.SensorNodeId);
        await nodes.ExecuteUpdateAsync(u => u.SetProperty(n => n.ZoneId, otherZone));
        Assert.Empty((await Read(await pi.GetAsync(provisioning))).EnumerateArray());
        var wrongZone = await Read(await technician.GetAsync(root + "/readiness?sensorGatewaySerialIds=" + serial));
        Assert.False(wrongZone.GetProperty("canPrepare").GetBoolean());
        await nodes.ExecuteUpdateAsync(u => u.SetProperty(n => n.ZoneId, zone));
        var foreign = new Farm { Name = "Unrelated installation", CreatedAt = now };
        db.Farms.Add(foreign);
        await db.SaveChangesAsync();
        var zones = db.Zones.Where(z => z.Id == zone);
        await zones.ExecuteUpdateAsync(u => u.SetProperty(z => z.FarmId, foreign.Id));
        Assert.Empty((await Read(await pi.GetAsync(provisioning))).EnumerateArray());
        var wrongFarm = await Read(await technician.GetAsync(root + "/readiness?sensorGatewaySerialIds=" + serial));
        Assert.False(wrongFarm.GetProperty("canPrepare").GetBoolean());
        await zones.ExecuteUpdateAsync(u => u.SetProperty(z => z.FarmId, offer.Configuration.FarmId));
        var jobs = db.InstallationJobs.Where(j => j.Id == jobId);
        var requestId = await jobs.Select(j => j.InstallationRequestId).SingleAsync();
        var rental = db.Set<ElectronicRental>().Where(x => x.RequestId == requestId);
        await rental.ExecuteUpdateAsync(u => u.SetProperty(x => x.CancellationJson, "{}"));
        Assert.Empty((await Read(await pi.GetAsync(provisioning))).EnumerateArray());
        Assert.Empty((await Read(await pi.GetAsync(gatewayPath + "/installation-setup-targets"))).EnumerateArray());
        await rental.ExecuteUpdateAsync(u => u.SetProperty(x => x.CancellationJson, (string?)null));
        var prepare = new PrepareGroundTest(await Revision(), Guid.NewGuid(), [serial]);
        Assert.Equal(HttpStatusCode.Conflict, (await technician.PostAsJsonAsync(root, prepare with { SensorGatewaySerialIds = [int.MaxValue] })).StatusCode);
        var requests = await Task.WhenAll(technician.PostAsJsonAsync(root, prepare), technician.PostAsJsonAsync(root, prepare with { ExecutionId = Guid.NewGuid() }));
        Assert.Single(requests, x => x.StatusCode == HttpStatusCode.Conflict);
        var session = await Read(requests.Single(x => x.IsSuccessStatusCode));
        var id = session.GetProperty("sessionId").GetGuid();
        var execution = session.GetProperty("executionId").GetGuid();
        var replay = await Read(await technician.PostAsJsonAsync(root, prepare with { ExecutionId = execution }));
        Assert.Equal(id, replay.GetProperty("sessionId").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, (await technician.PostAsJsonAsync(root,
            prepare with { ExecutionId = execution, SensorGatewaySerialIds = [int.MaxValue] })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await technician.GetAsync($"/api/installation-jobs/2147483647/field-work/ground-tests/{id}")).StatusCode);
        Assert.Equal(id, (await Read(await pi.GetAsync(device + "/next"))).GetProperty("sessionId").GetGuid());
        var target = session.GetProperty("scope").GetProperty("targets")[0].Deserialize<GroundTarget>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var url = device + "/" + id;
        var published = Assert.Single((await Read(await pi.GetAsync(provisioning))).EnumerateArray());
        Assert.Equal(target.SensorConfigurationId, published.GetProperty("configurationId").GetInt32());
        Assert.Equal(target.PayloadHash, published.GetProperty("payloadHash").GetString());
        Assert.Contains((await Read(await pi.GetAsync(gatewayPath + "/installation-setup-targets"))).EnumerateArray(),
            item => item.GetProperty("serialId").GetInt32() == serial && item.GetProperty("jobId").GetInt32() == jobId);
        await VerifyCommissioningEnvironments(host, technician, receiver, key, path, jobId, serial, id);
        var ackPath = provisioning + "/" + target.SensorConfigurationId + "/ack";
        var ack = new SensorProvisioningAck(target.SensorVersion, target.PayloadHash, target.SensorGatewayId, target.SensorNodeId, "APPLIED", null);
        var credentials = db.GatewayCredentials.Where(x => x.GatewayId == receiver.Id);
        await credentials.ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, false).SetProperty(x => x.RevokedAt, now));
        Assert.Equal(HttpStatusCode.Unauthorized, (await pi.GetAsync(provisioning)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await pi.PostAsJsonAsync(ackPath, ack)).StatusCode);
        await credentials.ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, true).SetProperty(x => x.RevokedAt, (DateTimeOffset?)null));
        var start = new GroundCommand(execution, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Conflict, (await pi.PostAsJsonAsync(url + "/start", start)).StatusCode);
        await Read(await pi.PostAsJsonAsync($"/api/device/installation-configurations/{target.ClusterConfigurationId}/acknowledge",
            new FieldConfigurationAcknowledgement(target.ClusterVersion, target.ClusterHash)));
        Assert.Equal(HttpStatusCode.Conflict, (await pi.PostAsJsonAsync(url + "/start", start)).StatusCode);
        await Read(await pi.PostAsJsonAsync($"/api/device/gateways/{receiver.Id}/sensor-configurations/{target.SensorConfigurationId}/ack",
            new SensorProvisioningAck(target.SensorVersion, target.PayloadHash, target.SensorGatewayId, target.SensorNodeId, "APPLIED", null)));
        var prepared = await Read(await pi.GetAsync(device + "/next"));
        Assert.Equal("PREPARED", prepared.GetProperty("state").GetString());
        Assert.Empty(prepared.GetProperty("blockers").EnumerateArray());
        var clusters = await Read(await pi.GetAsync("/api/device/installation-configurations"));
        var cluster = Assert.Single(clusters.EnumerateArray(), c => c.GetProperty("id").GetInt32() == target.ClusterConfigurationId);
        Assert.Equal(JsonValueKind.Null, cluster.GetProperty("configuration").GetProperty("mountedUavId").ValueKind);
        var applied = Assert.Single((await Read(await pi.GetAsync(provisioning + "?afterId=" + (target.SensorConfigurationId - 1)))).EnumerateArray());
        Assert.Equal("APPLIED", applied.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await pi.PostAsJsonAsync(url + "/start",
            start with { ExecutionId = Guid.NewGuid() })).StatusCode);
        var started = await Read(await pi.PostAsJsonAsync(url + "/start", start));
        Assert.True(started.GetProperty("session").GetProperty("canCollect").GetBoolean());
        Assert.Equal(started.GetProperty("payloadHash").GetString(),
            (await Read(await pi.PostAsJsonAsync(url + "/start", start))).GetProperty("payloadHash").GetString());
        var instant = now.AddSeconds(10);
        clock.FixedUtcNow = instant;
        var sensor = Assert.Single(target.Sensors);
        var humidity = Assert.Single(sensor.Channels, c => c.MeasurementCode == "air_humidity");
        var temperature = Assert.Single(sensor.Channels, c => c.MeasurementCode == "air_temperature");
        var sample = new GroundSource(target.RegistrationId, target.SensorNodeId, target.SensorGatewayId, target.DeviceCode,
            target.DeviceCode + "-1", 1, instant.ToUnixTimeSeconds(), instant.ToUnixTimeSeconds(), true, 2, target.ClusterConfigurationId,
            target.ClusterHash, target.SensorConfigurationId, target.SensorVersion, target.PayloadHash,
            sensor.Channels.Select(c => new GroundMeasurement(sensor.Serial, c.ChannelCode, "VALID",
                c.ChannelId == humidity.ChannelId ? 64m : 21m)).ToArray());
        var command = new GroundCommand(execution, Guid.NewGuid(), [sample], true);
        await AssertPendingFarm();
        var before = await db.SensorReadings.CountAsync();
        var denied = await pi.PostAsJsonAsync(gatewayPath + "/sync", new {
            batchKey = Guid.NewGuid().ToString(), records = new[] { new {
                sensorNodeCode = target.DeviceCode, channelCode = sensor.Channels[0].ChannelCode,
                sourceRecordKey = Guid.NewGuid().ToString(), value = 21, measuredAt = instant, collectedAt = instant,
                qualityStatus = "VALID", sensorInstanceCode = sensor.Serial
            } }
        });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(before, await db.SensorReadings.CountAsync());
        var badSample = sample with { Sequence = 2, RecordId = target.DeviceCode + "-2", ConfigurationHash = "wrong" };
        Assert.Equal(HttpStatusCode.Conflict, (await pi.PostAsJsonAsync(url + "/records",
            command with { Records = [sample, badSample] })).StatusCode);
        Assert.False(await db.GroundRecords.AnyAsync(x => x.SessionId == id));
        var staleTime = started.GetProperty("session").GetProperty("startedAt").GetDateTimeOffset().ToUnixTimeSeconds() - 1;
        Assert.Equal(HttpStatusCode.BadRequest, (await pi.PostAsJsonAsync(url + "/records",
            command with { Records = [sample with { MeasuredAt = staleTime }] })).StatusCode);
        Assert.False(await db.GroundRecords.AnyAsync(x => x.SessionId == id));
        var receipt = await Read(await pi.PostAsJsonAsync(url + "/records", command));
        Assert.Equal($"r{target.RegistrationId}:s1", receipt.GetProperty("receiptKeys")[0].GetString());
        await Read(await pi.PostAsJsonAsync(url + "/records", command));
        Assert.Equal(HttpStatusCode.Conflict, (await pi.PostAsJsonAsync(url + "/records", command with { EndCollection = false })).StatusCode);
        Assert.Equal("SYNCING", receipt.GetProperty("session").GetProperty("state").GetString());
        async Task<JsonElement> Evaluation(Guid sessionId) =>
            (await Read(await technician.GetAsync(root + "/" + sessionId))).GetProperty("evaluation");
        var pending = await Evaluation(id);
        Assert.False(pending.GetProperty("finalized").GetBoolean());
        Assert.Equal("IN_PROGRESS", pending.GetProperty("sensors")[0].GetProperty("status").GetString());
        var seal = new GroundCommand(execution, Guid.NewGuid(), ReceiptKeys: receipt.GetProperty("receiptKeys").Deserialize<string[]>());
        Assert.Equal(HttpStatusCode.Conflict, (await pi.PostAsJsonAsync(url + "/complete", seal with { ReceiptKeys = [] })).StatusCode);
        Assert.False((await Evaluation(id)).GetProperty("finalized").GetBoolean());
        var configs = db.Set<InstallationGatewayConfiguration>().Where(x => x.Id == target.ClusterConfigurationId);
        var acknowledged = await configs.Select(c => c.UavGatewayAcknowledgedAt).SingleAsync();
        Assert.NotNull(acknowledged);
        await configs.ExecuteUpdateAsync(u => u.SetProperty(c => c.UavGatewayAcknowledgedAt, (DateTimeOffset?)null));
        Assert.Equal(HttpStatusCode.Conflict, (await pi.PostAsJsonAsync(url + "/complete", seal)).StatusCode);
        Assert.False((await Evaluation(id)).GetProperty("finalized").GetBoolean());
        Assert.False(await db.GroundBatches.AnyAsync(b => b.SessionId == id && b.Action == "complete"));
        await configs.ExecuteUpdateAsync(u => u.SetProperty(c => c.UavGatewayAcknowledgedAt, acknowledged));
        var firstSeal = await Read(await pi.PostAsJsonAsync(url + "/complete", seal));
        var sealedResult = await Read(await pi.PostAsJsonAsync(url + "/complete", seal));
        Assert.Equal("VERIFIED", sealedResult.GetProperty("session").GetProperty("state").GetString());
        Assert.Equal(firstSeal.GetProperty("payloadHash").GetString(), sealedResult.GetProperty("payloadHash").GetString());
        Assert.False(sealedResult.GetProperty("session").TryGetProperty("evaluation", out _));
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(root + "/" + id)).StatusCode);
        var verified = await Evaluation(id);
        Assert.True(verified.GetProperty("finalized").GetBoolean());
        Assert.Equal(1, verified.GetProperty("passed").GetInt32());
        Assert.Equal(0, verified.GetProperty("failed").GetInt32());
        var passed = Assert.Single(verified.GetProperty("sensors").EnumerateArray());
        Assert.Equal("PASSED", passed.GetProperty("status").GetString());
        Assert.Equal(sensor.SerialId, passed.GetProperty("serialId").GetInt32());
        Assert.Equal(receipt.GetProperty("receiptKeys")[0].GetString(), passed.GetProperty("sampleKey").GetString());
        Assert.Equal(2, passed.GetProperty("channels").GetArrayLength());
        var values = passed.GetProperty("channels").EnumerateArray()
            .ToDictionary(c => c.GetProperty("channelId").GetInt32(), c => c.GetProperty("value").GetDecimal());
        Assert.Equal(64m, values[humidity.ChannelId]);
        Assert.Equal(21m, values[temperature.ChannelId]);
        Assert.Equal(HttpStatusCode.Conflict, (await pi.PostAsJsonAsync(url + "/complete", seal with { RequestId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(1, await db.GroundRecords.CountAsync(x => x.SessionId == id));
        Assert.False(await db.Set<InstallationTestAttempt>().AnyAsync(a => a.InstallationJobId == jobId));
        Assert.Equal(HttpStatusCode.Conflict, (await technician.PostAsJsonAsync(path + "/tests",
            new PrepareInstallationTest(Guid.NewGuid(), await Revision()))).StatusCode);
        Assert.Empty((await Read(await pi.GetAsync("/api/device/installation-tests"))).EnumerateArray());
        Assert.Equal(before, await db.SensorReadings.CountAsync());
        Assert.Null((await db.Set<InstallationGatewayConfiguration>().AsNoTracking().SingleAsync(x => x.Id == target.ClusterConfigurationId)).SensorGatewayAcknowledgedAt);
        Assert.Equal(HttpStatusCode.Conflict, (await technician.PostAsJsonAsync(root + "/" + id + "/cancel",
            new GroundVersion(await Revision(), execution))).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Read(await pi.GetAsync(device + "/next"))).ValueKind);
        var afterSeal = await Read(await technician.GetAsync(root + "/readiness?sensorGatewaySerialIds=" + serial));
        Assert.True(afterSeal.GetProperty("canPrepare").GetBoolean(), afterSeal.ToString());
        async Task<Guid> Retry(Guid old, Guid next)
        {
            var result = await Read(await technician.PostAsJsonAsync(root + "/" + old + "/retry",
                prepare with { ExpectedRevision = await Revision(), ExecutionId = next }));
            Assert.Equal(old, result.GetProperty("retryOf").GetGuid());
            return result.GetProperty("sessionId").GetGuid();
        }
        async Task<Guid> CheckRejectedSample(Guid previous, int sequence, GroundMeasurement[] points, string expected)
        {
            var run = Guid.NewGuid();
            var retryId = await Retry(previous, run);
            var endpoint = device + "/" + retryId;
            await Read(await pi.PostAsJsonAsync(endpoint + "/start", new GroundCommand(run, Guid.NewGuid())));
            clock.FixedUtcNow = clock.GetUtcNow().AddSeconds(2);
            var measured = clock.GetUtcNow().ToUnixTimeSeconds();
            var invalid = sample with { RecordId = target.DeviceCode + "-" + sequence, Sequence = sequence,
                MeasuredAt = measured, CollectedAt = measured, Measurements = points };
            var batch = await Read(await pi.PostAsJsonAsync(endpoint + "/records",
                new GroundCommand(run, Guid.NewGuid(), [invalid], true)));
            var finish = new GroundCommand(run, Guid.NewGuid(), ReceiptKeys: batch.GetProperty("receiptKeys").Deserialize<string[]>());
            for (var i = 0; i < 2; ++i)
            {
                var response = await Read(await pi.PostAsJsonAsync(endpoint + "/complete", finish));
                Assert.Equal("FAILED", response.GetProperty("session").GetProperty("state").GetString());
                Assert.Equal("SENSOR_TEST_FAILED", response.GetProperty("session").GetProperty("reason").GetString());
                Assert.Equal(finish.RequestId, response.GetProperty("requestId").GetGuid());
                Assert.Equal(finish.ReceiptKeys![0], response.GetProperty("receiptKeys")[0].GetString());
            }
            var verdict = await Evaluation(retryId);
            Assert.True(verdict.GetProperty("finalized").GetBoolean());
            Assert.Equal(1, verdict.GetProperty("failed").GetInt32());
            Assert.Equal(expected, verdict.GetProperty("sensors")[0].GetProperty("status").GetString());
            Assert.Equal(1, await db.GroundBatches.CountAsync(b => b.SessionId == retryId && b.Action == "complete"));
            return retryId;
        }
        var humidityOnly = Assert.Single(sample.Measurements, point => point.ChannelCode == humidity.ChannelCode);
        var partial = await CheckRejectedSample(id, 3, [humidityOnly], "MISSING_CHANNELS");
        var invalidSample = await CheckRejectedSample(partial, 4, [sample.Measurements[0],
            sample.Measurements[1] with { QualityStatus = "SENSOR_ERROR", Value = null }], "INVALID_DATA");
        Assert.Equal(verified.GetRawText(), (await Evaluation(id)).GetRawText());
        Assert.Equal(before, await db.SensorReadings.CountAsync());
        var next = Guid.NewGuid();
        var failed = await Retry(invalidSample, next);
        var failure = new GroundCommand(next, Guid.NewGuid(), ErrorCode: "NODE_OFFLINE");
        for (var attempt = 0; attempt < 2; attempt++)
            Assert.Equal("FAILED", (await Read(await pi.PostAsJsonAsync(device + "/" + failed + "/failure", failure)))
                .GetProperty("session").GetProperty("state").GetString());
        var obsoleteExecution = Guid.NewGuid();
        var stale = await Retry(failed, obsoleteExecution);
        var stalePath = device + "/" + stale;
        await Read(await pi.PostAsJsonAsync(stalePath + "/start", new GroundCommand(obsoleteExecution, Guid.NewGuid())));
        clock.FixedUtcNow = clock.GetUtcNow().AddSeconds(2);
        var measuredAt = clock.GetUtcNow().ToUnixTimeSeconds();
        var obsolete = sample with { RecordId = target.DeviceCode + "-5", Sequence = 5, MeasuredAt = measuredAt, CollectedAt = measuredAt };
        var staleBatch = await Read(await pi.PostAsJsonAsync(stalePath + "/records",
            new GroundCommand(obsoleteExecution, Guid.NewGuid(), [obsolete], true)));
        await configs.ExecuteUpdateAsync(u => u.SetProperty(x => x.HardwareInvalidatedAt, clock.GetUtcNow()));
        var staleSeal = new GroundCommand(obsoleteExecution, Guid.NewGuid(),
            ReceiptKeys: staleBatch.GetProperty("receiptKeys").Deserialize<string[]>());
        Assert.Equal(HttpStatusCode.Conflict, (await pi.PostAsJsonAsync(stalePath + "/complete", staleSeal)).StatusCode);
        Assert.False(await db.GroundBatches.AnyAsync(b => b.SessionId == stale && b.Action == "complete"));
        Assert.Equal("INVALIDATED", (await Read(await pi.GetAsync(device + "/" + stale))).GetProperty("state").GetString());
        Assert.Equal("CONFIGURATION_INVALIDATED", (await Evaluation(stale)).GetProperty("sensors")[0].GetProperty("status").GetString());
        await configs.ExecuteUpdateAsync(u => u.SetProperty(x => x.HardwareInvalidatedAt, (DateTimeOffset?)null));
        var expired = await Retry(stale, Guid.NewGuid());
        var beforeExpiry = clock.GetUtcNow();
        clock.FixedUtcNow = beforeExpiry.AddMinutes(15);
        Assert.Equal("EXPIRED", (await Read(await pi.GetAsync(device + "/" + expired))).GetProperty("state").GetString());
        // Browsing closed attempts must not contend with the Pi or inventory writers.
        await using (var writer = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7040501)");
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var index = await Read(await technician.GetAsync(root + "/history", deadline.Token));
            var items = index.EnumerateArray().ToArray();
            Assert.Equal(await db.GroundSessions.CountAsync(s => s.JobId == jobId), items.Length);
            Assert.All(items, item => Assert.Equal(4, item.EnumerateObject().Count()));
            Assert.Equal("VERIFIED", items.Single(s => s.GetProperty("sessionId").GetGuid() == id).GetProperty("state").GetString());
            Assert.Equal("EXPIRED", items.Single(s => s.GetProperty("sessionId").GetGuid() == expired).GetProperty("state").GetString());
            var detail = await Read(await technician.GetAsync(root + "/" + expired, deadline.Token));
            Assert.Equal("EXPIRED", detail.GetProperty("state").GetString());
            Assert.False(detail.GetProperty("current").GetBoolean());
            Assert.False(detail.GetProperty("canCollect").GetBoolean());
            Assert.Equal(JsonValueKind.Object, detail.GetProperty("evaluation").ValueKind);
            await writer.RollbackAsync();
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(root + "/" + expired)).StatusCode);
        var history = await Read(await pi.GetAsync(url));
        Assert.Equal("VERIFIED", history.GetProperty("state").GetString());
        Assert.Equal(sealedResult.GetProperty("session").GetProperty("sealedAt").GetDateTimeOffset(),
            history.GetProperty("sealedAt").GetDateTimeOffset());
        clock.FixedUtcNow = beforeExpiry;
        var revokedExecution = Guid.NewGuid();
        url = device + "/" + await Retry(expired, revokedExecution);
        var revocable = await Read(await pi.PostAsJsonAsync(url + "/start", new GroundCommand(revokedExecution, Guid.NewGuid())));
        Assert.True(revocable.GetProperty("session").GetProperty("canCollect").GetBoolean());
        await db.GatewaySensorRegistrations.Where(r => r.Id == target.RegistrationId).ExecuteUpdateAsync(u => u.SetProperty(r => r.RevokedAt, instant));
        var revoked = await Read(await pi.GetAsync(url));
        Assert.Equal("INVALIDATED", revoked.GetProperty("state").GetString());
        Assert.False(revoked.GetProperty("canCollect").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await pi.PostAsJsonAsync(url + "/records",
            new GroundCommand(revokedExecution, Guid.NewGuid(), [sample], true))).StatusCode);
        Assert.False(await db.GroundRecords.AnyAsync(x => x.SessionId == revoked.GetProperty("sessionId").GetGuid()));
        Assert.Equal(HttpStatusCode.Forbidden, (await pi.PutAsJsonAsync(gatewayPath + "/driver-catalog", catalogRequest)).StatusCode);
        Assert.Empty((await Read(await pi.GetAsync(provisioning))).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await pi.PostAsJsonAsync(ackPath, ack)).StatusCode);
        var historical = await Read(await technician.GetAsync(root + "/" + id));
        Assert.False(historical.GetProperty("current").GetBoolean());
        Assert.Equal("VERIFIED", historical.GetProperty("state").GetString());
        Assert.Equal(verified.GetRawText(), historical.GetProperty("evaluation").GetRawText());
        await AssertPendingFarm();
        Assert.False(await db.Set<InstallationTestAttempt>().AnyAsync(a => a.InstallationJobId == jobId));
        Assert.Equal(before, await db.SensorReadings.CountAsync());

        // Optional local interop vector. Export only simulated device data, never HTTP headers or credentials.
        if (Environment.GetEnvironmentVariable("SMARTFARM_EXPORT_GROUND_FIXTURE") == "1")
        {
            var missingChannels = await Read(await technician.GetAsync(root + "/" + partial));
            var vector = new { prepared, cluster, applied, catalog, catalogRequest.manifest,
                started, sample, receipt, completed = sealedResult, verified, missingChannels, historical };
            await File.WriteAllTextAsync(Path.Combine(AppContext.BaseDirectory, "ground-wire.json"),
                JsonSerializer.Serialize(vector, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        }
    }

    private async Task VerifyInstallationConnectionsAsync(HttpClient tech, HttpClient guardedTech, HttpClient admin,
        Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host, AppDbContext db, string path, int jobId,
        int uavSerialId, int uavGatewaySerialId, FieldDevice[] gatewayRows, Gateway[] gateways,
        FieldDevice[] northSensors, FieldDevice southSensor, Gateway uavGateway, int foreignSerial, FieldDevice? thirdSensor, bool verifyMismatch)
    {
        var revision = (await Read(await tech.GetAsync(path))).GetProperty("revision").GetInt32();
        var pair = new FieldUavAssignment(revision, uavSerialId, uavGatewaySerialId);
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PutAsJsonAsync(path + "/connections/assign-uav",
            pair with { UavSerialId = uavGatewaySerialId })).StatusCode);
        // A same-job Farm fault replacement allows reconnection outside the general Farm test gate.
        Assert.Equal(HttpStatusCode.NoContent, (await guardedTech.PutAsJsonAsync(path + "/connections/assign-uav", pair)).StatusCode);
        revision++;
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PutAsJsonAsync(path + "/connections/assign-uav",
            pair with { ExpectedRevision = revision })).StatusCode);
        var metadata = await Read(await tech.GetAsync(path + "/connections"));
        Assert.Equal(revision, metadata.GetProperty("revision").GetInt32());
        var assets = metadata.GetProperty("assets").EnumerateArray().ToArray();
        var assignedGateway = Assert.Single(assets, asset => asset.GetProperty("kind").GetString() == "UAV_GATEWAY");
        Assert.Equal("Raspberry Pi UAV Gateway", assignedGateway.GetProperty("name").GetString());
        Assert.True(assignedGateway.GetProperty("canConnectSensors").GetBoolean());
        Assert.Empty(assignedGateway.GetProperty("measurements").EnumerateArray());
        Assert.All(assets.Where(asset => asset.GetProperty("kind").GetString() == "SENSOR_GATEWAY"), asset =>
        {
            Assert.Equal("NodeMCU Sensor Gateway", asset.GetProperty("name").GetString());
            Assert.Empty(asset.GetProperty("measurements").EnumerateArray());
        });

        var northGateways = gatewayRows.Where(row => row.ZoneId == northSensors[0].ZoneId).ToArray();
        var southGateway = Assert.Single(gatewayRows, row => row.ZoneId == southSensor.ZoneId);
        Assert.Equal(2, northGateways.Length);
        static FieldClusterSensorInput Pick(FieldDevice sensor, string channel, string? pin = null, string measurement = "soil_moisture") =>
            new(sensor.SerialId, [new(measurement, channel, pin)]);
        async Task<HttpResponseMessage> Save(FieldDevice gateway, params FieldClusterSensorInput[] sensors) =>
            await tech.PutAsJsonAsync(path + $"/connections/sensor-gateways/{gateway.SerialId}", new FieldClusterInput(revision, uavGatewaySerialId, sensors));
        async Task<FieldConfigurationVersion> Saved(FieldDevice gateway, params FieldClusterSensorInput[] sensors)
        {
            var result = (await Read(await Save(gateway, sensors))).Deserialize<FieldConfigurationVersion>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            revision++;
            return result;
        }

        Assert.Equal(HttpStatusCode.Conflict, (await Save(northGateways[0], Pick(southSensor, "wrong-zone"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(northGateways[0], Pick(northSensors[0], "probe-a", pin: "D1"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(northGateways[0], Pick(northSensors[0], "probe-a", measurement: "unapproved"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(northGateways[0], Pick(northSensors[0], "probe-a"), Pick(northSensors[1], "probe-a"))).StatusCode);
        var concurrentSaves = await Task.WhenAll(
            Save(northGateways[0], Pick(northSensors[0], "probe-a"), Pick(northSensors[1], "probe-b")),
            Save(northGateways[0], Pick(northSensors[0], "probe-a"), Pick(northSensors[1], "probe-b")));
        Assert.Single(concurrentSaves, response => response.StatusCode == HttpStatusCode.Conflict);
        var first = (await Read(Assert.Single(concurrentSaves, response => response.IsSuccessStatusCode)))
            .Deserialize<FieldConfigurationVersion>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(1, first.Version);
        revision++;
        Assert.Equal(HttpStatusCode.Conflict, (await Save(northGateways[1], Pick(northSensors[0], "other-gateway"))).StatusCode);
        var second = await Saved(northGateways[1], Pick(northSensors[2], "probe-c"));
        var south = await Saved(southGateway, Pick(southSensor, "probe-south"));
        Assert.Equal(3, await db.GatewaySensorRegistrations.CountAsync(x => x.UavGatewayId == uavGateway.Id && x.RevokedAt == null));
        Assert.NotEqual(first.Configuration.NodeCode, second.Configuration.NodeCode);
        Assert.NotEqual(first.Configuration.ZoneId, south.Configuration.ZoneId);
        Assert.Equal(2, first.Configuration.Sensors.Select(x => (x.Latitude, x.Longitude)).Distinct().Count());
        Assert.False(first.Configuration.WiringValidated);
        Assert.All(first.Configuration.Sensors, x => Assert.Null(x.DriverCode));
        Assert.Null(first.UavGatewayAcknowledgedAt);
        Assert.Null(first.SensorGatewayAcknowledgedAt);
        var anchor = await db.SensorNodes.AsNoTracking().SingleAsync(x => x.DeviceCode == first.Configuration.NodeCode);
        Assert.Null(anchor.Latitude);
        Assert.Null(anchor.Longitude);
        var gatewaySetup = await db.Set<InstallationDeviceSetup>().AsNoTracking()
            .SingleAsync(setup => setup.StockSerialId == northGateways[0].SerialId && setup.ReleasedAt == null);
        Assert.Equal((gatewaySetup.Latitude, gatewaySetup.Longitude), (first.Configuration.Latitude, first.Configuration.Longitude));
        var sensorSetupIds = first.Configuration.Sensors.Select(sensor => sensor.SetupId).ToArray();
        var acceptedSensors = await db.Set<InstallationDeviceSetup>().AsNoTracking()
            .Where(setup => sensorSetupIds.Contains(setup.Id)).ToArrayAsync();
        anchor.Latitude = 0;
        anchor.Longitude = 0;
        await InstalledNodeLocations.PublishAsync(db, [gatewaySetup, .. acceptedSensors], [anchor], DateTimeOffset.UtcNow, default);
        Assert.Equal((gatewaySetup.Latitude, gatewaySetup.Longitude), (anchor.Latitude, anchor.Longitude));
        Assert.All(acceptedSensors, setup => Assert.NotEqual((anchor.Latitude, anchor.Longitude), (setup.Latitude, setup.Longitude)));

        async Task<HttpClient> Device(Gateway gateway)
        {
            var issued = await Read(await admin.PostAsync($"/api/gateways/{gateway.Id}/credential", null));
            var client = host.CreateClient();
            client.DefaultRequestHeaders.Add("X-Gateway-Code", gateway.Code);
            client.DefaultRequestHeaders.Add("X-Api-Key", issued.GetProperty("apiKey").GetString());
            return client;
        }
        using var uavClient = await Device(uavGateway);
        using var firstSensorGateway = await Device(gateways[Array.IndexOf(gatewayRows, northGateways[0])]);
        using var unrelatedGateway = await Device(gateways[Array.IndexOf(gatewayRows, northGateways[1])]);
        const string configurations = "/api/device/installation-configurations";
        Assert.Equal(3, (await Read(await uavClient.GetAsync(configurations))).GetArrayLength());
        Assert.Single((await Read(await firstSensorGateway.GetAsync(configurations))).EnumerateArray());
        Assert.Equal(HttpStatusCode.Unauthorized, (await tech.GetAsync(configurations)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await uavClient.GetAsync($"/api/device/gateways/{uavGateway.Id}/collection-targets")).StatusCode);
        var acknowledgement = new FieldConfigurationAcknowledgement(first.Version, first.Hash);
        var acknowledge = configurations + $"/{first.Id}/acknowledge";
        Assert.Equal(HttpStatusCode.NotFound, (await unrelatedGateway.PostAsJsonAsync(acknowledge, acknowledgement)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await uavClient.PostAsJsonAsync(acknowledge, acknowledgement with { Hash = "wrong" })).StatusCode);
        var receivedByUav = await Read(await uavClient.PostAsJsonAsync(acknowledge, acknowledgement));
        Assert.NotEqual(JsonValueKind.Null, receivedByUav.GetProperty("uavGatewayAcknowledgedAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, receivedByUav.GetProperty("sensorGatewayAcknowledgedAt").ValueKind);
        var receivedByGround = await Read(await firstSensorGateway.PostAsJsonAsync(acknowledge, acknowledgement));
        Assert.NotEqual(JsonValueKind.Null, receivedByGround.GetProperty("sensorGatewayAcknowledgedAt").ValueKind);
        Assert.False(receivedByGround.GetProperty("configuration").GetProperty("wiringValidated").GetBoolean());
        var revised = await Saved(northGateways[0], Pick(northSensors[0], "probe-a-revised"), Pick(northSensors[1], "probe-b"));
        Assert.Equal(first.Version + 1, revised.Version);
        Assert.Null(revised.UavGatewayAcknowledgedAt);
        Assert.Null(revised.SensorGatewayAcknowledgedAt);
        Assert.Equal(HttpStatusCode.NotFound, (await uavClient.PostAsJsonAsync(acknowledge, acknowledgement)).StatusCode);
        var cleared = await Saved(northGateways[1]);
        Assert.Empty(cleared.Configuration.Sensors);
        Assert.Equal(second.Version + 1, cleared.Version);
        Assert.Equal(5, await db.Set<InstallationGatewayConfiguration>().CountAsync(x => x.JobId == jobId));

        const string inventory = "/api/admin/inventory/products/";
        async Task SetHardware(FieldDevice row, string role, string driverCode, string sensorBoardCode) =>
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(inventory + row.TypeId, new
            {
                title = driverCode == "DHT11" ? "DHT11 air temperature and humidity sensor" : row.Name,
                deploymentRole = role, driverCode, sensorBoardCode, measurements = row.Measurements
            })).StatusCode);

        await SetHardware(northGateways[0], "SENSOR_GATEWAY", "", "NODEMCU_V2_ESP12E");
        await SetHardware(northSensors[0], "SENSOR", "SOIL_MOISTURE", "");
        Assert.Equal(northSensors[0].TypeId, northSensors[1].TypeId);
        FieldClusterSensorInput Soil(FieldDevice row, string channel) =>
            new(row.SerialId, [new("soil_moisture", channel)], "A0");
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(northGateways[0],
            Soil(northSensors[0], "probe-a"), Soil(northSensors[1], "probe-b"))).StatusCode);
        var analog = await Saved(northGateways[0], Soil(northSensors[0], "probe-a"));
        Assert.True(analog.Configuration.WiringValidated);
        var configuredSoil = Assert.Single(analog.Configuration.Sensors);
        Assert.Equal("A0", configuredSoil.SignalPin);
        Assert.Equal("SOIL_MOISTURE", configuredSoil.DriverCode);
        var analogAck = new FieldConfigurationAcknowledgement(analog.Version, analog.Hash);
        var analogPath = configurations + $"/{analog.Id}/acknowledge";
        Assert.NotEqual(JsonValueKind.Null,
            (await Read(await firstSensorGateway.PostAsJsonAsync(analogPath, analogAck))).GetProperty("sensorGatewayAcknowledgedAt").ValueKind);

        // Represent a configuration already published and acknowledged before the SKU rename.
        var savedAnalog = db.Set<InstallationGatewayConfiguration>().Where(x => x.Id == analog.Id);
        var legacy = (await savedAnalog.Select(x => x.PayloadJson).SingleAsync())
            .Replace("\"SOIL_MOISTURE\"", "\"SOIL_MOISTURE_ANALOG\"", StringComparison.Ordinal);
        var legacyHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(legacy))).ToLowerInvariant();
        Assert.Equal(1, await savedAnalog.ExecuteUpdateAsync(set => set.SetProperty(x => x.PayloadJson, legacy)
            .SetProperty(x => x.PayloadHash, legacyHash)));
        analogAck = analogAck with { Hash = legacyHash };
        var retained = Assert.Single((await Read(await firstSensorGateway.GetAsync(configurations))).EnumerateArray());
        Assert.Equal(legacyHash, retained.GetProperty("hash").GetString());
        Assert.NotEqual(JsonValueKind.Null, retained.GetProperty("sensorGatewayAcknowledgedAt").ValueKind);
        var savedAgain = (await Read(await Save(northGateways[0], Soil(northSensors[0], "probe-a"))))
            .Deserialize<FieldConfigurationVersion>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal((analog.Version, legacyHash), (savedAgain.Version, savedAgain.Hash));
        Assert.NotNull(savedAgain.SensorGatewayAcknowledgedAt);
        Assert.Equal(legacy, await savedAnalog.Select(x => x.PayloadJson).SingleAsync());

        await SetHardware(northSensors[0], "SENSOR", "DHT11", "");
        Assert.Equal(HttpStatusCode.Conflict, (await firstSensorGateway.PostAsJsonAsync(analogPath, analogAck)).StatusCode);
        Assert.Empty((await Read(await firstSensorGateway.GetAsync(configurations))).EnumerateArray());
        await SetHardware(northSensors[0], "SENSOR", "SOIL_MOISTURE", "");
        Assert.Equal(HttpStatusCode.Conflict, (await firstSensorGateway.PostAsJsonAsync(analogPath, analogAck)).StatusCode);
        await SetHardware(northSensors[0], "SENSOR", "DHT11", "");
        Assert.Equal(2, await db.SensorTypes.CountAsync(type => type.Code == "air_temperature" || type.Code == "air_humidity"));
        FieldClusterSensorInput Dht(FieldDevice row, string suffix, string pin) =>
            new(row.SerialId, [new("air_temperature", "temp-" + suffix), new("air_humidity", "humidity-" + suffix)], pin);
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(northGateways[0], Dht(northSensors[0], "a", "A0"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(northGateways[0], Dht(northSensors[0], "a", "GPIO0"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(northGateways[0], Dht(northSensors[0], "a", "GPIO4"),
            Dht(northSensors[1], "b", "GPIO4"))).StatusCode);
        var dhtA = Dht(northSensors[0], "a", "GPIO4");
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(northGateways[0], dhtA with
            { Channels = [dhtA.Channels![0], dhtA.Channels[1] with { Pin = "GPIO5" }] })).StatusCode);
        var firstAutomatic = new FieldClusterSensorInput(northSensors[0].SerialId, SignalPin: "GPIO4");
        var secondAutomatic = new FieldClusterSensorInput(northSensors[1].SerialId, SignalPin: "GPIO5");
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(northGateways[0], firstAutomatic,
            secondAutomatic with { SignalPin = "GPIO4" })).StatusCode);
        var digital = await Saved(northGateways[0], firstAutomatic, secondAutomatic);
        var unchanged = (await Read(await Save(northGateways[0], firstAutomatic, secondAutomatic)))
            .Deserialize<FieldConfigurationVersion>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal((digital.Version, digital.Hash), (unchanged.Version, unchanged.Hash));
        Assert.Equal(analog.Version + 1, digital.Version);
        Assert.True(digital.Configuration.WiringValidated);
        Assert.Equal("GPIO4", Assert.Single(digital.Configuration.Sensors, sensor => sensor.SerialId == northSensors[0].SerialId).SignalPin);
        Assert.Equal("GPIO5", Assert.Single(digital.Configuration.Sensors, sensor => sensor.SerialId == northSensors[1].SerialId).SignalPin);
        Assert.All(digital.Configuration.Sensors, sensor =>
        {
            Assert.Equal("DHT11", sensor.DriverCode);
            Assert.Equal(2, sensor.Channels.Length);
            Assert.All(sensor.Channels, channel => Assert.Equal($"mf01-{sensor.SerialId}-{channel.MeasurementCode}", channel.ChannelCode));
        });
        Assert.Null(digital.SensorGatewayAcknowledgedAt);
        await SetHardware(northGateways[1], "SENSOR_GATEWAY", "", "NODEMCU_V2_ESP12E");
        await SetHardware(southGateway, "SENSOR_GATEWAY", "", "NODEMCU_V2_ESP12E");
        var secondDigital = await Saved(northGateways[1], new FieldClusterSensorInput(northSensors[2].SerialId, SignalPin: "GPIO4"));
        var southDigital = await Saved(southGateway, new FieldClusterSensorInput(southSensor.SerialId, SignalPin: "GPIO4"));
        using var southClient = await Device(gateways[Array.IndexOf(gatewayRows, southGateway)]);
        foreach (var (version, client) in new[] { (digital, firstSensorGateway), (secondDigital, unrelatedGateway), (southDigital, southClient) })
        {
            var ack = new FieldConfigurationAcknowledgement(version.Version, version.Hash);
            await Read(await client.PostAsJsonAsync(configurations + $"/{version.Id}/acknowledge", ack));
            await Read(await uavClient.PostAsJsonAsync(configurations + $"/{version.Id}/acknowledge", ack));
        }
        FieldConfigurationVersion[] synchronizedConfigurations = [digital, secondDigital, southDigital];
        if (thirdSensor is not null)
        {
            var thirdGateway = Assert.Single(gatewayRows, device => device.ZoneId == thirdSensor.ZoneId);
            await SetHardware(thirdGateway, "SENSOR_GATEWAY", "", "NODEMCU_V2_ESP12E");
            var thirdDigital = await Saved(thirdGateway, new FieldClusterSensorInput(thirdSensor.SerialId, SignalPin: "GPIO4"));
            using var thirdClient = await Device(gateways[Array.IndexOf(gatewayRows, thirdGateway)]);
            var ack = new FieldConfigurationAcknowledgement(thirdDigital.Version, thirdDigital.Hash);
            await Read(await thirdClient.PostAsJsonAsync(configurations + $"/{thirdDigital.Id}/acknowledge", ack));
            await Read(await uavClient.PostAsJsonAsync(configurations + $"/{thirdDigital.Id}/acknowledge", ack));
            synchronizedConfigurations = [.. synchronizedConfigurations, thirdDigital];
        }
        if (sandbox is not null)
        {
            var work = (await Read(await tech.GetAsync(path))).Deserialize<FieldWorkView>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            var checks = work.Verification!.Checks.Where(check => check.Required && check.Kind != "boundary" &&
                !work.Verification.Results.Any(result => result.Id == check.Id))
                .Select(check => new VerificationInput(check.Id, "VERIFIED", check.SurveyValue ?? "Dữ liệu thử nghiệm")).ToArray();
            if (checks.Length > 0)
                Assert.Equal(HttpStatusCode.NoContent, (await tech.PutAsJsonAsync(path + "/reports/draft",
                    new FieldReportInput(work.Revision, true, null, null, null, null, Verification: checks))).StatusCode);
            await sandbox(jobId, uavClient, host);
            return;
        }
        var execution = Guid.NewGuid();
        var prepare = new PrepareInstallationTest(execution, revision);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(path + "/tests", prepare)).StatusCode);
        var attempt = await Read(await tech.PostAsJsonAsync(path + "/tests", prepare));
        var attemptId = attempt.GetProperty("id").GetInt32();
        Assert.Equal(attemptId, (await Read(await tech.PostAsJsonAsync(path + "/tests", prepare))).GetProperty("id").GetInt32());
        Assert.Equal(thirdSensor is null ? 2 : 3, attempt.GetProperty("snapshot").GetProperty("zones").GetArrayLength());
        var snapshotChannels = attempt.GetProperty("snapshot").GetProperty("channels").EnumerateArray().ToArray();
        Assert.Equal(thirdSensor is null ? 8 : 10, snapshotChannels.Length);
        Assert.All(snapshotChannels, channel =>
        {
            Assert.Equal("DHT11 air temperature and humidity sensor", channel.GetProperty("deviceName").GetString());
            Assert.Contains(channel.GetProperty("measurement").GetString(), new[] { "air_temperature", "air_humidity" });
        });
        const string deviceTests = "/api/device/installation-tests";
        Assert.Single((await Read(await uavClient.GetAsync(deviceTests))).EnumerateArray());
        Assert.Empty((await Read(await firstSensorGateway.GetAsync(deviceTests))).EnumerateArray());
        var events = deviceTests + $"/{attemptId}/events";
        async Task<JsonElement> Event(string action, Guid? request, InstallationTestRecord[]? records = null, string[]? receipts = null) =>
            (await Read(await uavClient.PostAsJsonAsync(events, new InstallationTestDeviceEvent(execution, action, request, records, receipts))))
                .GetProperty("attempt");
        Assert.Equal(HttpStatusCode.Forbidden, (await firstSensorGateway.PostAsJsonAsync(events,
            new InstallationTestDeviceEvent(execution, "flight-start", null))).StatusCode);
        var started = await Event("flight-start", null);
        var sync = Guid.NewGuid();
        var awaiting = await Event("flight-end", sync);
        Assert.Equal(JsonValueKind.Null, awaiting.GetProperty("deadlineAt").ValueKind);
        await Event("sync-start", sync);
        await Event("sync-failed", sync);
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(
            path + $"/tests/{attemptId}/sensors/{southSensor.SerialId}/remediations",
            new InstallationTestRemediationInput(revision, Guid.NewGuid(), "unresolved", "Sync failure alone", null, null, []))).StatusCode);
        var retry = Guid.NewGuid();
        var retryPath = path + $"/tests/{attemptId}/retry";
        var retryInput = new RetryInstallationTest(retry);
        await Read(await tech.PostAsJsonAsync(retryPath, retryInput));
        Assert.Equal(1, (await Read(await tech.PostAsJsonAsync(retryPath, retryInput))).GetProperty("retriesUsed").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(retryPath, new RetryInstallationTest(Guid.NewGuid()))).StatusCode);
        var retryStarted = await Event("sync-start", retry);
        Assert.Equal(retryStarted.GetProperty("deadlineAt").GetDateTimeOffset(),
            (await Event("sync-start", retry)).GetProperty("deadlineAt").GetDateTimeOffset());
        var measured = started.GetProperty("flightStartedAt").GetDateTimeOffset();
        var records = synchronizedConfigurations.SelectMany(version => version.Configuration.Sensors.SelectMany(sensor =>
            sensor.Channels.Select(channel => new InstallationTestRecord(channel.ChannelCode, version.Id, version.Hash,
                sensor.SerialId, channel.ChannelCode, "sample", 19, measured)))).ToArray();
        if (Environment.GetEnvironmentVariable("B931_OWNER_DECISION") == "shortage" &&
            Environment.GetEnvironmentVariable("B931_BROWSER_SCRIPT") is { Length: > 0 } shortageBrowser)
        {
            var failed = northSensors[2];
            var partial = records.Where(row => row.SerialId != failed.SerialId).ToArray();
            await Event("records", retry, partial);
            var outcome = await Event("sync-complete", retry, receipts: partial.Select(row => row.Key).ToArray());
            Assert.Equal(3, outcome.GetProperty("results").EnumerateArray().Count(row => row.GetProperty("status").GetString() == "Passed"));
            await VerifyStockShortageAsync(host, tech, admin, db, jobId, path, shortageBrowser, attemptId, failed,
                northGateways[1], uavGatewaySerialId, unrelatedGateway, uavClient, partial);
            return;
        }
        Assert.Equal(HttpStatusCode.Conflict, (await uavClient.PostAsJsonAsync(events,
            new InstallationTestDeviceEvent(execution, "sync-complete", retry, ReceiptKeys: records.Select(item => item.Key).ToArray()))).StatusCode);
        var receipt = await Read(await uavClient.PostAsJsonAsync(events, new InstallationTestDeviceEvent(execution, "records", retry, records)));
        var keys = receipt.GetProperty("receiptKeys").EnumerateArray().Select(item => item.GetString()!).ToArray();
        Assert.Equal(records.Length, keys.Length);
        var result = await Event("sync-complete", retry, receipts: keys);
        Assert.Equal("Synchronized", result.GetProperty("state").GetString());
        Assert.Equal(thirdSensor is null ? 4 : 5, result.GetProperty("results").GetArrayLength());
        Assert.All(result.GetProperty("results").EnumerateArray(), item => Assert.Equal("Passed", item.GetProperty("status").GetString()));
        var targets = $"/api/device/gateways/{uavGateway.Id}/collection-targets";
        Assert.Equal(HttpStatusCode.Forbidden, (await uavClient.GetAsync(targets)).StatusCode);
        if (thirdSensor is not null)
        {
            await VerifyFarmActivationAsync(host, admin, tech, uavClient, db, path, jobId, attemptId, targets, verifyMismatch);
            return;
        }
        {
            execution = Guid.NewGuid();
            var secondAttempt = await Read(await tech.PostAsJsonAsync(path + "/tests", new PrepareInstallationTest(execution, revision)));
            events = deviceTests + "/" + secondAttempt.GetProperty("id").GetInt32() + "/events";
            var secondStarted = await Event("flight-start", null);
            var secondSync = Guid.NewGuid();
            await Event("flight-end", secondSync);
            await Event("sync-start", secondSync);
            var omitted = southDigital.Configuration.Sensors.Single().SerialId;
            var replacementTarget = secondDigital.Configuration.Sensors.Single();
            var partialRecords = records.Where(item => item.SerialId != omitted && item.SerialId != replacementTarget.SerialId).Select(item => item with
            {
                MeasuredAt = secondStarted.GetProperty("flightStartedAt").GetDateTimeOffset(), Value = item.Value + 1
            }).ToArray();
            await Event("records", secondSync, partialRecords);
            var secondResult = await Event("sync-complete", secondSync, receipts: partialRecords.Select(item => item.Key).ToArray());
            Assert.Equal(2, secondResult.GetProperty("results").EnumerateArray().Count(item => item.GetProperty("status").GetString() == "NoData"));
            Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(path + "/reports",
                new FieldReportInput(revision, true, null, null, null, []))).StatusCode);
            var work = (await Read(await tech.GetAsync(path))).Deserialize<FieldWorkView>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            var spare = Assert.Single(work.Devices, device => device.LineId is null && device.Sku == replacementTarget.Sku);
            var original = Assert.Single(work.Devices, device => device.SerialId == replacementTarget.SerialId);
            var attemptNumber = secondAttempt.GetProperty("id").GetInt32();
            var repairPath = path + $"/tests/{attemptNumber}/sensors/{omitted}/remediations";
            var replacePath = path + $"/tests/{attemptNumber}/sensors/{original.SerialId}/remediations";
            if (Environment.GetEnvironmentVariable("B931_BROWSER_SCRIPT") is { Length: > 0 } browserScript)
            {
                await RunInstallationBrowserAsync(host, tech, db, jobId, browserScript, "remediate");
                revision = (await Read(await tech.GetAsync(path))).GetProperty("revision").GetInt32();
            }
            else
            {
                var repair = new InstallationTestRemediationInput(revision, Guid.NewGuid(), "repair", "Loose sensor connection",
                    "Reseated the sensor connector", null, []);
                Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(repairPath, repair)).StatusCode);
                var concurrent = await Task.WhenAll(tech.PostAsJsonAsync(repairPath, repair), tech.PostAsJsonAsync(repairPath, repair));
                foreach (var response in concurrent)
                    Assert.Equal(southDigital.Configuration.Sensors.Single().Serial, (await Read(response)).GetProperty("serial").GetString());
                Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(repairPath,
                    repair with { RequestId = Guid.NewGuid(), ExpectedRevision = ++revision })).StatusCode);
                var replace = new InstallationTestRemediationInput(revision, Guid.NewGuid(), "replace",
                    "Damaged sensor lead", null, spare.SerialId, []);
                var foreignReport = await db.Set<InstallationStockSerial>().Where(serial => serial.Id == foreignSerial)
                    .Select(serial => serial.ReportId).SingleAsync();
                var externalStock = await db.Set<InventoryDevice>().SingleAsync(device =>
                    device.ProductId == original.TypeId && device.Status == InventoryDeviceStatus.Available);
                externalStock.Status = InventoryDeviceStatus.Issued;
                var externalSpare = new InstallationStockSerial { ReportId = foreignReport, Device = externalStock };
                db.Add(externalSpare);
                await db.SaveChangesAsync();
                foreach (var invalid in new[] { uavSerialId, omitted, externalSpare.Id })
                    Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(replacePath,
                        replace with { ReplacementSerialId = invalid })).StatusCode);
                await Read(await tech.PostAsJsonAsync(replacePath, replace));
                revision++;
            }
            var history = await Read(await tech.GetAsync(path + "/tests"));
            var remediations = history[0].GetProperty("remediations").EnumerateArray().ToArray();
            Assert.Single(remediations, item => item.GetProperty("action").GetString() == "repair");
            var replaced = Assert.Single(remediations, item => item.GetProperty("action").GetString() == "replace");
            Assert.Equal(spare.Serial, replaced.GetProperty("replacementSerial").GetString());
            Assert.Equal(secondDigital.Hash, replaced.GetProperty("configurationHash").GetString());
            Assert.False(history[0].GetProperty("resultCurrent").GetBoolean());
            Assert.All(history[1].GetProperty("results").EnumerateArray(), row => Assert.Equal("Passed", row.GetProperty("status").GetString()));
            work = (await Read(await tech.GetAsync(path))).Deserialize<FieldWorkView>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            var installed = Assert.Single(work.Devices, device => device.SerialId == spare.SerialId);
            Assert.Equal(original.ProposedPointKey, installed.ProposedPointKey);
            Assert.DoesNotContain(work.Devices, device => device.LineId is null && device.Sku == installed.Sku);
            FieldConfigurationVersion newVersion;
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("B931_BROWSER_SCRIPT")))
            {
                Assert.False(installed.PositionConfirmed);
                Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(path + "/tests", new PrepareInstallationTest(Guid.NewGuid(), revision))).StatusCode);
                Assert.Equal(HttpStatusCode.NoContent, (await tech.PutAsJsonAsync(path + $"/devices/{installed.SerialId}",
                    new FieldSetup(revision++, "sensor", null, original.Latitude, original.Longitude, [], false, null))).StatusCode);
                newVersion = await Saved(northGateways[1], new FieldClusterSensorInput(installed.SerialId, SignalPin: "GPIO4"));
            }
            else
            {
                Assert.True(installed.PositionConfirmed);
                var connections = await Read(await tech.GetAsync(path + "/connections"));
                newVersion = Assert.Single(connections.GetProperty("configurations").EnumerateArray()
                    .Select(version => version.Deserialize<FieldConfigurationVersion>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!),
                    version => version.Configuration.Sensors.Any(sensor => sensor.SerialId == installed.SerialId));
            }
            Assert.True(newVersion.Version > secondDigital.Version);
            Assert.NotEqual(secondDigital.Hash, newVersion.Hash);
            Assert.Null(newVersion.UavGatewayAcknowledgedAt);
            Assert.Null(newVersion.SensorGatewayAcknowledgedAt);
            Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(path + "/tests", new PrepareInstallationTest(Guid.NewGuid(), revision))).StatusCode);
            var newAck = new FieldConfigurationAcknowledgement(newVersion.Version, newVersion.Hash);
            await Read(await unrelatedGateway.PostAsJsonAsync(configurations + $"/{newVersion.Id}/acknowledge", newAck));
            await Read(await uavClient.PostAsJsonAsync(configurations + $"/{newVersion.Id}/acknowledge", newAck));
            JsonElement retest;
            if (Environment.GetEnvironmentVariable("B931_BROWSER_SCRIPT") is { Length: > 0 } prepareBrowser)
            {
                await RunInstallationBrowserAsync(host, tech, db, jobId, prepareBrowser, "prepare");
                retest = (await Read(await tech.GetAsync(path + "/tests")))[0];
                execution = retest.GetProperty("executionId").GetGuid();
            }
            else
            {
                execution = Guid.NewGuid();
                retest = await Read(await tech.PostAsJsonAsync(path + "/tests", new PrepareInstallationTest(execution, revision)));
            }
            events = deviceTests + "/" + retest.GetProperty("id").GetInt32() + "/events";
            var retestStart = await Event("flight-start", null);
            var retestSync = Guid.NewGuid();
            await Event("flight-end", retestSync);
            await Event("sync-start", retestSync);
            await Event("sync-failed", retestSync);
            var waitingHistory = (await Read(await tech.GetAsync(path + "/tests")))[1].GetProperty("remediations");
            Assert.Equal(2, waitingHistory.EnumerateArray().Count(item => item.GetProperty("retestStatus").GetString() == "Pending"));
            retestSync = Guid.NewGuid();
            await Read(await tech.PostAsJsonAsync(path + $"/tests/{retest.GetProperty("id").GetInt32()}/retry",
                new RetryInstallationTest(retestSync)));
            await Event("sync-start", retestSync);
            var retestRecords = new[] { digital, newVersion, southDigital }.SelectMany(version => version.Configuration.Sensors.SelectMany(sensor =>
                sensor.Channels.Select(channel => new InstallationTestRecord(channel.ChannelCode, version.Id, version.Hash,
                    sensor.SerialId, channel.ChannelCode, "retest", 20, retestStart.GetProperty("flightStartedAt").GetDateTimeOffset())))).ToArray();
            Assert.DoesNotContain(retestRecords, record => record.SerialId == original.SerialId);
            await Event("records", retestSync, retestRecords);
            var final = await Event("sync-complete", retestSync, receipts: retestRecords.Select(record => record.Key).ToArray());
            Assert.Equal(4, final.GetProperty("results").GetArrayLength());
            Assert.All(final.GetProperty("results").EnumerateArray(), row => Assert.Equal("Passed", row.GetProperty("status").GetString()));
            var verifiedHistory = (await Read(await tech.GetAsync(path + "/tests")))[1].GetProperty("remediations");
            Assert.Equal(2, verifiedHistory.EnumerateArray().Count(item => item.GetProperty("retestStatus").GetString() == "Verified"));
            if (Environment.GetEnvironmentVariable("B931_BROWSER_SCRIPT") is { Length: > 0 } resultBrowser)
            {
                await RunInstallationBrowserAsync(host, tech, db, jobId, resultBrowser, "passed");
                await VerifyTestReportAcceptanceAsync(host, tech, admin, db, path, jobId, revision, installed.Serial, resultBrowser,
                    uavClient, retestRecords);
                return;
            }
            Assert.True((await Read(await tech.GetAsync(path + "/tests")))[0].GetProperty("resultCurrent").GetBoolean());
            var changed = await Saved(northGateways[1], new FieldClusterSensorInput(installed.SerialId, SignalPin: "GPIO5"));
            Assert.False((await Read(await tech.GetAsync(path + "/tests")))[0].GetProperty("resultCurrent").GetBoolean());
            Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(path + "/reports",
                new FieldReportInput(revision, true, null, null, null, []))).StatusCode);
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("B931_BROWSER_SCRIPT")))
            {
                var changedAck = new FieldConfigurationAcknowledgement(changed.Version, changed.Hash);
                await Read(await unrelatedGateway.PostAsJsonAsync(configurations + $"/{changed.Id}/acknowledge", changedAck));
                await Read(await uavClient.PostAsJsonAsync(configurations + $"/{changed.Id}/acknowledge", changedAck));
                execution = Guid.NewGuid();
                var followUp = await Read(await tech.PostAsJsonAsync(path + "/tests", new PrepareInstallationTest(execution, revision)));
                var followUpId = followUp.GetProperty("id").GetInt32();
                events = deviceTests + "/" + followUpId + "/events";
                var followUpStart = await Event("flight-start", null);
                var followUpSync = Guid.NewGuid();
                await Event("flight-end", followUpSync);
                await Event("sync-start", followUpSync);
                var followUpRecords = retestRecords.Where(record => record.SerialId != installed.SerialId)
                    .Select(record => record with { MeasuredAt = followUpStart.GetProperty("flightStartedAt").GetDateTimeOffset() }).ToArray();
                await Event("records", followUpSync, followUpRecords);
                var followUpResult = await Event("sync-complete", followUpSync, receipts: followUpRecords.Select(record => record.Key).ToArray());
                Assert.Single(followUpResult.GetProperty("results").EnumerateArray(), item => item.GetProperty("status").GetString() == "NoData");
                var unresolvedPath = path + $"/tests/{followUpId}/sensors/{installed.SerialId}/remediations";
                var unresolved = new InstallationTestRemediationInput(revision++, Guid.NewGuid(), "unresolved",
                    "Needs further inspection", null, null, []);
                await Read(await tech.PostAsJsonAsync(unresolvedPath, unresolved));
                Assert.Equal(InventoryDeviceStatus.Issued, await db.Set<InstallationStockSerial>().Where(row => row.Id == installed.SerialId)
                    .Select(row => row.Device.Status).SingleAsync());
                await Read(await tech.PostAsJsonAsync(unresolvedPath, unresolved with
                {
                    RequestId = Guid.NewGuid(), ExpectedRevision = revision++, Reason = "Lead confirmed broken", ConfirmedDamaged = true
                }));
                Assert.Equal(InventoryDeviceStatus.Damaged, await db.Set<InstallationStockSerial>().Where(row => row.Id == installed.SerialId)
                    .Select(row => row.Device.Status).SingleAsync());
            }
        }
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(path + "/reports", new FieldReportInput(revision,
            false, "Installation configured", "Awaiting device verification", DateTimeOffset.UtcNow.AddDays(1),
            [new("image/png", "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=")]))).StatusCode);
        Assert.Empty((await Read(await uavClient.GetAsync(configurations))).EnumerateArray());
        var returnedSerial = northSensors[2].SerialId;
        revision = (await Read(await tech.GetAsync(path))).GetProperty("revision").GetInt32();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + $"/devices/{returnedSerial}/receive",
            new FieldVersion(revision))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(path + "/trip/start-return", new FieldVersion(revision++))).StatusCode);
        var reconciliation = await SeedWarehouseReconciliationAsync(db, jobId, northSensors[0].SerialId);
        var unusedId = reconciliation[^1];
        var unused = await db.Set<InstallationStockSerial>().AsNoTracking().Include(row => row.Device)
            .SingleAsync(row => row.Id == unusedId);
        var unrecovered = new InstallationStockSerial
        {
            ReportId = unused.ReportId,
            Device = new InventoryDevice
            {
                ProductId = unused.Device.ProductId, StockImportId = unused.Device.StockImportId,
                DeviceCode = $"UNRECOVERED-{jobId}", ImportDate = unused.Device.ImportDate, Status = InventoryDeviceStatus.Issued
            }
        };
        db.Add(unrecovered);
        await db.SaveChangesAsync();
        var returnView = await Read(await tech.GetAsync(path));
        var candidates = returnView.GetProperty("stockReturns").EnumerateArray().ToArray();
        Assert.True(returnView.GetProperty("stockRetainedAtFarm").GetInt32() >= 10);
        var manifest = candidates.Select(row => new FieldStockReturn(row.GetProperty("serialId").GetInt32(),
            row.GetProperty("serialId").GetInt32() == unrecovered.Id ? "missing" :
            row.GetProperty("condition").GetString() is "damaged" ? "damaged" :
            row.GetProperty("condition").GetString() is "good" ? "good" : "missing")).ToArray();
        var completion = new FieldVersion(revision++, StockReturns: manifest);
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PostAsJsonAsync(path + "/trip/finish-return",
            completion with { StockReturns = [.. manifest, new(-1, "good")] })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PostAsJsonAsync(path + "/trip/finish-return",
            completion with { StockReturns = [.. manifest, new(reconciliation[0], "good")] })).StatusCode);
        var returns = await Task.WhenAll(tech.PostAsJsonAsync(path + "/trip/finish-return", completion),
            tech.PostAsJsonAsync(path + "/trip/finish-return", completion));
        Assert.Single(returns, response => response.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(returns, response => response.StatusCode == HttpStatusCode.Conflict);
        var reconciled = await db.Set<InstallationStockSerial>().AsNoTracking().Where(row => reconciliation.Contains(row.Id))
            .Select(row => new { row.ReleasedAt, row.Device.Status }).ToArrayAsync();
        Assert.Equal(13, reconciled.Length);
        Assert.Equal(10, reconciled.Count(row => row.ReleasedAt == null && row.Status == InventoryDeviceStatus.Issued));
        Assert.Single(reconciled, row => row.ReleasedAt != null && row.Status == InventoryDeviceStatus.Available);
        Assert.Equal(2, reconciled.Count(row => row.ReleasedAt != null && row.Status == InventoryDeviceStatus.Damaged));
        var missingIds = manifest.Where(row => row.Condition == "missing").Select(row => row.SerialId).ToArray();
        Assert.Contains(unrecovered.Id, missingIds);
        Assert.Equal(missingIds.Length, await db.Set<InstallationStockSerial>().CountAsync(row =>
            missingIds.Contains(row.Id) && row.ReleasedAt == null && row.Device.Status != InventoryDeviceStatus.Available));
        Assert.Equal(1, await db.Set<StockMovement>().CountAsync(row => row.Device.Id == unrecovered.InventoryDeviceId &&
            row.Status == InventoryDeviceStatus.Issued && row.InstallationStockReportId == unrecovered.ReportId));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + $"/devices/{returnedSerial}/receive",
            new FieldVersion(revision))).StatusCode);
        var receiptState = await db.Set<InstallationStockSerial>().Where(row => row.Id == returnedSerial)
            .Select(row => new { row.ReleasedAt, row.Device.Status, row.InventoryDeviceId }).SingleAsync();
        Assert.NotNull(receiptState.ReleasedAt);
        Assert.Equal(InventoryDeviceStatus.Damaged, receiptState.Status);
        var code = await db.Set<InventoryDevice>().Where(row => row.Id == receiptState.InventoryDeviceId)
            .Select(row => row.DeviceCode).SingleAsync();
        var stockHistory = await Read(await admin.GetAsync("/api/admin/inventory/history?search=" + Uri.EscapeDataString(code)));
        Assert.Contains(stockHistory.EnumerateArray(), row =>
            row.TryGetProperty("installationJobId", out var source) && source.ValueKind == JsonValueKind.Number && source.GetInt32() == jobId &&
            row.GetProperty("farmName").GetString() is { Length: > 0 });
        var stockStatus = $"/api/admin/inventory/devices/{receiptState.InventoryDeviceId}/status";
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(stockStatus,
            new { Status = 0, ExpectedStatus = 1, Reason = "Needs inspection" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(stockStatus,
            new { Status = 4, ExpectedStatus = 1, Reason = "Damaged connector" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(stockStatus,
            new { Status = 0, ExpectedStatus = 4, Reason = "Replaced connector and verified readings", InspectionPassed = true })).StatusCode);
    }

    private async Task VerifyStockShortageAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host,
        HttpClient tech, HttpClient admin, AppDbContext db, int jobId, string path, string browser, int attemptId,
        FieldDevice failed, FieldDevice sensorGateway, int uavGatewaySerialId, HttpClient ground, HttpClient uav,
        InstallationTestRecord[] passingRecords)
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var clock = (PaidInstallationWorkflowTests.TestClock)host.Services.GetRequiredService<TimeProvider>();
        var photo = new EvidenceImageData("image/png", "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=");
        var stock = $"/api/installation-jobs/{jobId}/stock-preparation";
        var acceptance = $"/api/installation-acceptances/{jobId}";
        var line = failed.LineId!.Value;
        async Task<FieldWorkView> Work() => (await Read(await tech.GetAsync(path))).Deserialize<FieldWorkView>(json)!;
        async Task Trip(string step, EvidenceImageData[]? images = null) =>
            Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(path + "/trip/" + step,
                new FieldVersion((await Work()).Revision, images))).StatusCode);
        var original = await Work();
        failed = Assert.Single(original.Devices, row => row.SerialId == failed.SerialId);
        Assert.DoesNotContain(original.Devices, row => row.LineId == null && row.TypeId == failed.TypeId);
        var retained = original.Devices.Where(row => row.PositionConfirmed && row.SerialId != failed.SerialId)
            .Select(row => row.SerialId).Order().ToArray();
        await Read(await tech.PostAsJsonAsync(path + $"/tests/{attemptId}/sensors/{failed.SerialId}/remediations",
            new InstallationTestRemediationInput(original.Revision, Guid.NewGuid(), "unresolved",
                "Confirmed broken connector with no compatible spare on site", null, null, [photo], ConfirmedDamaged: true)));
        var work = await Work();
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(path + "/reports",
            new FieldReportInput(work.Revision, true, null, null, null, [photo]))).StatusCode);
        var verification = work.Verification!.Checks.Where(check => check.Required && check.Kind != "boundary" &&
            !work.Verification.Results.Any(result => result.Id == check.Id))
            .Select(check => new VerificationInput(check.Id, "VERIFIED", check.SurveyValue ?? "Confirmed on site")).ToArray();
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PutAsJsonAsync(path + "/reports/draft",
            new FieldReportInput(work.Revision, false, null, null, null, null, Verification: verification))).StatusCode);
        await RunInstallationBrowserAsync(host, tech, db, jobId, browser, "shortage-report");
        var partial = (await Work()).Reports[0];
        Assert.False(partial.Complete);
        await Trip("start-return");
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(path + "/reports/review",
            new FieldDecision((await Work()).Revision, partial.Id, true, null))).StatusCode);
        work = await Work();
        Assert.Equal("WAITING_SUPPLEMENT", work.Status);
        Assert.Null(work.Trips[0].ReturnedAt);
        var followUp = new InstallationTripRequest(work.Trips[0].Plan.OfficeCode,
            work.Trips[0].Plan.AppointmentAt.AddDays(1), 20, 30);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/trip/schedule",
            new FieldSchedule(work.Revision, followUp))).StatusCode);
        var replacement = await db.Set<InventoryDevice>().AsNoTracking().Where(row =>
            row.ProductId == failed.TypeId && row.Status == InventoryDeviceStatus.Available).OrderBy(row => row.Id).FirstAsync();
        SaveStockPreparation Issue(int revision, string serial) => new(revision, [new(line, failed.TypeId, [serial])], null);
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(stock + "/submit",
            Issue(work.Revision, replacement.DeviceCode))).StatusCode);
        await RunInstallationBrowserAsync(host, tech, db, jobId, browser, "return");
        var returned = await db.Set<InstallationStockSerial>().AsNoTracking().Include(row => row.Device)
            .SingleAsync(row => row.Id == failed.SerialId);
        Assert.NotNull(returned.ReleasedAt);
        Assert.Equal(InventoryDeviceStatus.Damaged, returned.Device.Status);
        work = await Work();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/trip/schedule",
            new FieldSchedule(work.Revision, followUp with { AppointmentAt = work.Trips[0].Plan.AppointmentAt.AddHours(2) }))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(path + "/trip/schedule",
            new FieldSchedule(work.Revision, followUp))).StatusCode);
        work = await Work();
        Assert.Equal(2, work.Trips.Count);
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(stock + "/submit",
            Issue(work.Revision, replacement.DeviceCode))).StatusCode);
        await RunInstallationBrowserAsync(host, tech, db, jobId, browser, "shortage-stock-early", stockSerial: replacement.DeviceCode);
        clock.FixedUtcNow = work.Trips[1].Plan.EarliestDepartureAt;
        var damaged = await Read(await tech.PostAsJsonAsync(stock + "/check-serial", new CheckStockSerial(failed.TypeId, failed.Serial, line)));
        Assert.False(damaged.GetProperty("valid").GetBoolean());
        await RunInstallationBrowserAsync(host, tech, db, jobId, browser, "shortage-stock-issue", stockSerial: replacement.DeviceCode);
        var submitted = await Read(await tech.GetAsync(stock));
        Assert.Equal("STOCK_REVIEW", submitted.GetProperty("jobStatus").GetString());
        var stockReport = submitted.GetProperty("report");
        var review = $"/api/admin/inventory/stock-requests/{stockReport.GetProperty("id").GetInt32()}/review";
        var stockDecision = new ReviewStockPreparation(stockReport.GetProperty("version").GetInt32(), true, null);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(review, stockDecision)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(review, stockDecision)).StatusCode);
        Assert.Equal(1, await db.Set<StockMovement>().CountAsync(row => row.Device.Id == replacement.Id &&
            row.InstallationStockReportId == stockReport.GetProperty("id").GetInt32() && row.Status == InventoryDeviceStatus.Issued));
        clock.FixedUtcNow = followUp.AppointmentAt;
        await Trip("depart");
        await Trip("arrive", [photo]);
        await Trip("start-installation");
        work = await Work();
        var installed = Assert.Single(work.Devices, row => row.Serial == replacement.DeviceCode);
        Assert.Equal(retained, work.Devices.Where(row => row.PositionConfirmed).Select(row => row.SerialId).Order().ToArray());
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(path + "/reports",
            new FieldReportInput(work.Revision, true, null, null, null, [photo]))).StatusCode);
        using var placement = await tech.PutAsJsonAsync(path + $"/devices/{installed.SerialId}",
            new FieldSetup(work.Revision, "sensor", null, failed.Latitude, failed.Longitude, [], false, null,
                PositionAdjustmentReason: failed.PositionAdjustmentReason, ProposedPointKey: failed.ProposedPointKey));
        Assert.True(placement.StatusCode == HttpStatusCode.NoContent, await placement.Content.ReadAsStringAsync());
        var version = (await Read(await tech.PutAsJsonAsync(path + $"/connections/sensor-gateways/{sensorGateway.SerialId}",
            new FieldClusterInput((await Work()).Revision, uavGatewaySerialId, [new(installed.SerialId, SignalPin: "GPIO4")]))))
            .Deserialize<FieldConfigurationVersion>(json)!;
        var execution = Guid.NewGuid();
        var prepare = new PrepareInstallationTest(execution, (await Work()).Revision);
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(path + "/tests", prepare)).StatusCode);
        var ackPath = $"/api/device/installation-configurations/{version.Id}/acknowledge";
        var ack = new FieldConfigurationAcknowledgement(version.Version, version.Hash);
        await Read(await ground.PostAsJsonAsync(ackPath, ack));
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(path + "/tests", prepare)).StatusCode);
        await Read(await uav.PostAsJsonAsync(ackPath, ack));
        var test = await Read(await tech.PostAsJsonAsync(path + "/tests", prepare));
        var device = $"/api/device/installation-tests/{test.GetProperty("id").GetInt32()}/events";
        async Task<JsonElement> Event(InstallationTestDeviceEvent input) =>
            (await Read(await uav.PostAsJsonAsync(device, input))).GetProperty("attempt");
        var flight = await Event(new(execution, "flight-start", null));
        var measured = flight.GetProperty("flightStartedAt").GetDateTimeOffset();
        var sync = Guid.NewGuid();
        await Event(new(execution, "flight-end", sync));
        await Event(new(execution, "sync-start", sync));
        var records = passingRecords.Select(row => row with { MeasuredAt = measured }).Concat(
            version.Configuration.Sensors.Single().Channels.Select(channel => new InstallationTestRecord(
                channel.ChannelCode, version.Id, version.Hash, installed.SerialId, channel.ChannelCode, "new-flight", 20, measured))).ToArray();
        await Event(new(execution, "records", sync, Records: records));
        var result = await Event(new(execution, "sync-complete", sync, ReceiptKeys: records.Select(row => row.Key).ToArray()));
        Assert.Equal(4, result.GetProperty("results").EnumerateArray().Count(row => row.GetProperty("status").GetString() == "Passed"));
        await RunInstallationBrowserAsync(host, tech, db, jobId, browser, "shortage-complete");
        work = await Work();
        Assert.Equal(2, work.Reports.Count);
        Assert.True(work.Reports[0].Complete);
        Assert.Equal(partial.Id, work.Reports[1].Id);
        Assert.Contains(work.Faults, fault => fault.SerialId == failed.SerialId && fault.ReplacementSerial == replacement.DeviceCode);
        await Trip("start-return");
        await RunInstallationBrowserAsync(host, tech, db, jobId, browser, "review", "admin@example.com", work.Reports[0].Id);
        await RunInstallationBrowserAsync(host, tech, db, jobId, browser, "acceptance", "owner@example.com");
        using var owner = await Login("owner@example.com", host);
        var accepted = await Read(await owner.GetAsync(acceptance));
        Assert.Equal("Accepted", accepted.GetProperty("round").GetProperty("outcome").GetString());
        Assert.Contains(accepted.GetProperty("jobStatus").GetString(), new[] { "AWAITING_CONTRACT_CONFIRMATION", "AWAITING_RENTAL_BALANCE" });
        Assert.False(await db.Set<RentalContract>().AnyAsync(row => row.InstallationJobId == jobId));
    }

    private static async Task<int[]> SeedWarehouseReconciliationAsync(AppDbContext db, int jobId, int referenceSerialId)
    {
        var reference = await db.Set<InstallationStockSerial>().AsNoTracking().Include(row => row.Device)
            .SingleAsync(row => row.Id == referenceSerialId);
        var trip = await db.Set<InstallationTrip>().AsNoTracking().SingleAsync(row => row.JobId == jobId && row.ReturnedAt == null);
        var placement = await db.Set<InstallationDeviceSetup>().AsNoTracking().FirstAsync(row =>
            row.TripId == trip.Id && row.ZoneId != null && row.Latitude != null);
        var serials = Enumerable.Range(0, 13).Select(index => new InstallationStockSerial
        {
            ReportId = reference.ReportId,
            ProposalLineId = index < 12 ? reference.ProposalLineId : null,
            Device = new InventoryDevice
            {
                ProductId = reference.Device.ProductId, StockImportId = reference.Device.StockImportId,
                DeviceCode = $"RECONCILE-{jobId}-{index}", ImportDate = reference.Device.ImportDate,
                Status = index is 8 or 9 ? InventoryDeviceStatus.Damaged : InventoryDeviceStatus.Issued
            }
        }).ToArray();
        db.AddRange(serials);
        await db.SaveChangesAsync();
        db.AddRange(serials.Where((_, index) => index is < 8 or 10 or 11).Select(serial => new InstallationDeviceSetup
        {
            StockSerialId = serial.Id, TripId = trip.Id, ZoneId = placement.ZoneId,
            Latitude = placement.Latitude, Longitude = placement.Longitude, ConfiguredAt = trip.ArrivedAt!.Value
        }));
        db.AddRange(new[] { 8, 9 }.Select(index => new InstallationDeviceFault
        {
            TripId = trip.Id, StockSerialId = serials[index].Id, ReplacementStockSerialId = serials[index + 2].Id,
            ProposalLineId = reference.ProposalLineId, Reason = "Confirmed connector damage", CreatedAt = trip.ReturnStartedAt!.Value
        }));
        await db.SaveChangesAsync();
        return serials.Select(row => row.Id).ToArray();
    }

    private async Task VerifyFarmActivationAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host,
        HttpClient admin, HttpClient technician, HttpClient gateway, AppDbContext db, string path, int jobId, int testId, string targets, bool verifyMismatch)
    {
        using var owner = await Login("owner@example.com", host);
        var work = (await Read(await technician.GetAsync(path))).Deserialize<FieldWorkView>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var checks = work.Verification!.Checks.Where(check => check.Required && check.Kind != "boundary" &&
            !work.Verification.Results.Any(result => result.Id == check.Id))
            .Select(check => new VerificationInput(check.Id, "VERIFIED", check.SurveyValue ?? "Confirmed on site")).ToArray();
        var photo = new EvidenceImageData("image/png", "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=");
        async Task<int> Revision() => (await Read(await technician.GetAsync(path))).GetProperty("revision").GetInt32();
        Assert.Equal(HttpStatusCode.NoContent, (await technician.PutAsJsonAsync(path + "/reports/draft",
            new FieldReportInput(await Revision(), true, null, null, null, null, Verification: checks))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await technician.PostAsJsonAsync(path + "/reports",
            new FieldReportInput(await Revision(), true, "Installed and tested", null, null, [photo]))).StatusCode);
        var report = await db.InstallationReports.AsNoTracking().Where(x => x.JobId == jobId).OrderByDescending(x => x.Revision).FirstAsync();
        Assert.Equal(testId, JsonDocument.Parse(report.FieldSnapshotJson!).RootElement.GetProperty("basisTestId").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await technician.PostAsJsonAsync(path + "/trip/start-return",
            new FieldVersion(await Revision()))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(path + "/reports/review",
            new FieldDecision(await Revision(), report.Id, true, null))).StatusCode);
        var rental = await db.Set<ElectronicRental>().AsNoTracking().Include(x => x.Documents)
            .SingleAsync(x => x.RequestId == db.InstallationJobs.Where(job => job.Id == jobId).Select(job => job.InstallationRequestId).Single());
        var signed = Assert.Single(rental.Documents, x => x.AcceptedAt != null);
        var contract = $"/api/electronic-rentals/{rental.Id}";
        var moves = await db.Set<StockMovement>().CountAsync();
        var acceptance = $"/api/installation-acceptances/{jobId}";
        var round = (await Read(await owner.GetAsync(acceptance))).GetProperty("round");
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(acceptance + "/decision",
            new AcceptanceDecision(round.GetProperty("id").GetInt32(), round.GetProperty("reportRevision").GetInt32(), true, null))).StatusCode);

        var payments = (await Read(await owner.GetAsync(contract + "/payments"))).EnumerateArray().ToArray();
        var uavSetup = db.Set<InstallationDeviceSetup>().Where(x => x.StockSerial.Report.JobId == jobId &&
            x.EquipmentScope == "FARM" && x.ReleasedAt == null && x.UavId != null);
        var aircraft = verifyMismatch ? await uavSetup.AsNoTracking().SingleAsync() : null;
        if (aircraft is not null)
            await uavSetup.ExecuteUpdateAsync(set => set.SetProperty(x => x.ReleasedAt, DateTimeOffset.UtcNow));
        if (rental.BalanceVnd == 0)
            Assert.Empty(payments);
        else
        {
            var payment = Assert.Single(payments);
            Assert.Equal("PENDING", payment.GetProperty("status").GetString());
            Assert.Equal(rental.BalanceVnd, payment.GetProperty("amountVnd").GetInt64());
            var clock = host.Services.GetRequiredService<TimeProvider>();
            var callback = new PayOsVerifiedWebhook(true, "00", payment.GetProperty("orderCode").GetInt64(), rental.BalanceVnd,
                payment.GetProperty("paymentLinkId").GetString()!, "farm-balance", clock.GetUtcNow().ToString("O"));
            using var payOs = host.CreateClient();
            for (var retry = 0; retry < 2; retry++)
                Assert.Equal(HttpStatusCode.OK, (await payOs.PostAsJsonAsync("/api/payments/payos/webhook", callback,
                    new JsonSerializerOptions())).StatusCode);
        }
        if (aircraft is not null)
        {
            var blocked = await db.Set<ElectronicRental>().AsNoTracking().SingleAsync(x => x.Id == rental.Id);
            Assert.Null(blocked.ActivatedAt);
            Assert.NotNull(blocked.BalanceVerifiedAt);
            Assert.Equal(HttpStatusCode.Forbidden, (await gateway.GetAsync(targets)).StatusCode);
            await db.Set<InstallationDeviceSetup>().Where(x => x.Id == aircraft.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.ReleasedAt, (DateTimeOffset?)null));
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(contract + "/activate", null)).StatusCode);
        }
        var activated = await db.Set<ElectronicRental>().AsNoTracking().Include(x => x.FarmSerials).Include(x => x.Zones)
            .ThenInclude(x => x.Serials).Include(x => x.RentalContract).Include(x => x.Documents).SingleAsync(x => x.Id == rental.Id);
        Assert.NotNull(activated.ActivatedAt);
        Assert.Equal(2, activated.FarmSerials.Count);
        Assert.Equal(new[] { 3, 6, 9 }, activated.Zones.Select(x => x.Months).Order());
        Assert.Equal(activated.Zones.Max(x => x.EndsAt), activated.RentalContract!.EndAt);
        Assert.Equal(activated.Zones.SelectMany(x => x.Serials).Count(), activated.Zones.SelectMany(x => x.Serials).Select(x => x.SetupId).Distinct().Count());
        Assert.Equal(moves, await db.Set<StockMovement>().CountAsync());
        var finalDocument = Assert.Single(activated.Documents, x => x.Id == signed.Id);
        Assert.Equal(signed.Pdf, finalDocument.Pdf);
        Assert.Equal(signed.Sha256, finalDocument.Sha256);
        var testClock = (PaidInstallationWorkflowTests.TestClock)host.Services.GetRequiredService<TimeProvider>();
        async Task<int[]> TargetZones() => (await Read(await gateway.GetAsync(targets))).EnumerateArray()
            .Select(x => x.GetProperty("zoneId").GetInt32()).Distinct().Order().ToArray();
        Assert.Equal(activated.Zones.Select(x => x.ZoneId).Order(), await TargetZones());
        var ordered = activated.Zones.OrderBy(x => x.EndsAt).ToArray();
        var originalTime = testClock.FixedUtcNow;
        try
        {
            testClock.FixedUtcNow = ordered[0].EndsAt.AddSeconds(1);
            Assert.Equal(ordered.Skip(1).Select(x => x.ZoneId).Order(), await TargetZones());
            testClock.FixedUtcNow = ordered[1].EndsAt.AddSeconds(1);
            Assert.Equal(new[] { ordered[2].ZoneId }, await TargetZones());
            testClock.FixedUtcNow = ordered[2].EndsAt.AddSeconds(1);
            Assert.Equal(HttpStatusCode.Forbidden, (await gateway.GetAsync(targets)).StatusCode);
        }
        finally { testClock.FixedUtcNow = originalTime; }
        Assert.False(await db.SensorReadings.AnyAsync(x => x.InstallationJobId == jobId && x.Purpose != SensorReadingPurpose.InstallationTest));
        await VerifyElectronicRentalRepairAsync(host, owner, admin, db, activated, testClock);
    }

    private async Task VerifyElectronicRentalRepairAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host,
        HttpClient owner, HttpClient admin, AppDbContext db, ElectronicRental rental,
        PaidInstallationWorkflowTests.TestClock clock)
    {
        const string incidents = "/api/device-incidents";
        const string reportable = incidents + "/reportable-contracts";
        var contract = rental.RentalContract!;
        var contracts = await Read(await owner.GetAsync(reportable));
        var listed = Assert.Single(contracts.EnumerateArray(), row => row.GetProperty("electronicRentalId").ValueKind == JsonValueKind.Number &&
            row.GetProperty("electronicRentalId").GetInt32() == rental.Id);
        Assert.Equal(contract.Id, listed.GetProperty("id").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(reportable)).StatusCode);
        var devicesPath = $"{reportable}/{contract.Id}/devices";
        async Task<JsonElement[]> Devices(HttpClient client) =>
            (await Read(await client.GetAsync(devicesPath))).GetProperty("devices").EnumerateArray().ToArray();
        var devices = await Devices(owner);
        Assert.Equal(devices.Length, devices.Select(x => x.GetProperty("id").GetInt32()).Distinct().Count());
        foreach (var kind in new[] { "UAV", "UAV_GATEWAY" })
        {
            var shared = Assert.Single(devices, x => x.GetProperty("kind").GetString() == kind);
            Assert.Equal(JsonValueKind.Null, shared.GetProperty("zoneId").ValueKind);
        }
        foreach (var zone in rental.Zones)
        {
            var inZone = devices.Where(x => x.GetProperty("zoneId").ValueKind == JsonValueKind.Number &&
                x.GetProperty("zoneId").GetInt32() == zone.ZoneId).ToArray();
            Assert.Contains(inZone, x => x.GetProperty("kind").GetString() == "SENSOR");
            Assert.Contains(inZone, x => x.GetProperty("kind").GetString() == "SENSOR_GATEWAY");
        }

        var selected = Assert.Single(devices, x => x.GetProperty("kind").GetString() == "UAV");
        var otherZone = rental.Zones.MinBy(x => x.EndsAt)!;
        var zoneDevice = devices.First(x => x.GetProperty("zoneId").ValueKind == JsonValueKind.Number &&
            x.GetProperty("zoneId").GetInt32() == otherZone.ZoneId);
        var serial = selected.GetProperty("serial").GetString();
        Assert.False(string.IsNullOrWhiteSpace(selected.GetProperty("name").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(selected.GetProperty("sku").GetString()));
        var input = new { rentalContractId = contract.Id, stockSerialId = selected.GetProperty("id").GetInt32(),
            farmId = contract.FarmId, zoneId = (int?)null, description = "UAV offline during inspection" };
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(incidents, input with { rentalContractId = int.MaxValue })).StatusCode);
        var unlinkedSerial = await db.Set<InstallationStockSerial>().Where(x => x.Report.JobId != contract.InstallationJobId &&
                x.Report.Status == InstallationStockReportStatus.Approved && x.ReleasedAt == null)
            .Select(x => x.Id).FirstAsync();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await owner.PostAsJsonAsync(incidents, input with { stockSerialId = unlinkedSerial })).StatusCode);
        var returnedSerial = await db.Set<InstallationDeviceSetup>().Where(x =>
                x.StockSerial.Report.JobId == contract.InstallationJobId && x.ReleasedAt != null)
            .Select(x => x.StockSerialId).FirstAsync();
        Assert.DoesNotContain(devices, x => x.GetProperty("id").GetInt32() == returnedSerial);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await owner.PostAsJsonAsync(incidents, input with { stockSerialId = returnedSerial })).StatusCode);
        var otherOwnerEmail = $"other-farm-owner-{Guid.NewGuid():N}@example.test";
        await Read(await factory.CreateFixtureUserAsync(admin, new { email = otherOwnerEmail,
            fullName = "Other farm owner", password = "Test-password-123!", roles = new[] { "FarmOwner" } }));
        using var otherOwner = await Login(otherOwnerEmail, host);
        Assert.Empty((await Read(await otherOwner.GetAsync(reportable))).EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await otherOwner.GetAsync(devicesPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otherOwner.PostAsJsonAsync(incidents, input)).StatusCode);
        foreach (var invalid in new[] { input with { stockSerialId = int.MaxValue }, input with { farmId = int.MaxValue },
                     input with { zoneId = otherZone.ZoneId }, input with { stockSerialId = zoneDevice.GetProperty("id").GetInt32(), zoneId = int.MaxValue } })
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await owner.PostAsJsonAsync(incidents, invalid)).StatusCode);
        var fixedTime = clock.FixedUtcNow;
        var now = clock.GetUtcNow();
        try
        {
            clock.FixedUtcNow = otherZone.EndsAt.AddSeconds(1);
            using var duringZoneExpiry = await Login("owner@example.com", host);
            Assert.DoesNotContain(await Devices(duringZoneExpiry), x => x.GetProperty("id").GetInt32() == zoneDevice.GetProperty("id").GetInt32());
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await duringZoneExpiry.PostAsJsonAsync(incidents,
                input with { stockSerialId = zoneDevice.GetProperty("id").GetInt32() })).StatusCode);
            clock.FixedUtcNow = contract.EndAt.AddSeconds(1);
            using var duringContractExpiry = await Login("owner@example.com", host);
            Assert.Equal(HttpStatusCode.Forbidden, (await duringContractExpiry.GetAsync(devicesPath)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await duringContractExpiry.PostAsJsonAsync(incidents, input)).StatusCode);
        }
        finally { clock.FixedUtcNow = fixedTime; }

        var uavId = selected.GetProperty("uavId").GetInt32();
        var inventoryMovements = await db.Set<StockMovement>().CountAsync();
        await db.Uavs.Where(x => x.Id == uavId).ExecuteUpdateAsync(x => x.SetProperty(u => u.Status, "OFFLINE").SetProperty(u => u.IsActive, false));
        Assert.Equal("OFFLINE", (await Devices(owner)).Single(x => x.GetProperty("id").GetInt32() == input.stockSerialId).GetProperty("status").GetString());
        var incident = await Read(await owner.PostAsJsonAsync(incidents, input));
        var incidentId = incident.GetProperty("id").GetInt32();
        Assert.Equal(JsonValueKind.Null, incident.GetProperty("rentalDeviceAssignmentId").ValueKind);
        Assert.Equal(serial, (await Read(await admin.GetAsync($"{incidents}/{incidentId}"))).GetProperty("installedDevice").GetProperty("serial").GetString());
        var technicianEmail = $"farm-repair-{Guid.NewGuid():N}@example.test";
        var technicianAccount = await Read(await factory.CreateFixtureUserAsync(admin, new { email = technicianEmail,
            fullName = "KTV sửa chữa Farm", password = "Test-password-123!", roles = new[] { "Technician" } }));
        using var technician = await Login(technicianEmail, host);
        var technicianId = technicianAccount.GetProperty("id").GetInt32();
        var job = await Read(await admin.PostAsJsonAsync($"{incidents}/{incidentId}/jobs",
            new { type = "REPAIR", technicianId, departureAt = now.AddDays(12).AddMinutes(-30), scheduledAt = now.AddDays(12),
                scheduledEndAt = now.AddDays(12).AddHours(2), note = "Kiểm tra đầu nối nguồn." }));
        var jobId = job.GetProperty("id").GetInt32();
        var jobPath = $"/api/service-jobs/{jobId}";
        Assert.Equal(serial, (await Read(await technician.GetAsync(jobPath))).GetProperty("installedDevice").GetProperty("serial").GetString());
        Assert.Empty((await Read(await technician.GetAsync(jobPath + "/replacement-options"))).EnumerateArray());
        Assert.Contains((await Read(await owner.GetAsync("/api/service-jobs"))).EnumerateArray(), x => x.GetProperty("id").GetInt32() == jobId);
        var revision = job.GetProperty("revision").GetInt32();
        await Read(await technician.PostAsJsonAsync(jobPath + "/assignment-response", new { expectedRevision = revision++, accept = true }));
        await Read(await technician.PostAsJsonAsync(jobPath + "/start", new { expectedRevision = revision++ }));
        var plansPath = $"/api/operations/service-jobs/{jobId}/plans";
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await technician.PostAsJsonAsync(plansPath,
            new { expectedRevision = revision, note = "Đề nghị đổi serial", uavId, lines = Array.Empty<object>() })).StatusCode);
        var plan = (await Read(await technician.PostAsJsonAsync(plansPath,
            new { expectedRevision = revision++, note = "Sửa đầu nối tại chỗ", lines = Array.Empty<object>() })))[0];
        var planPath = $"/api/operations/service-plans/{plan.GetProperty("id").GetInt32()}";
        await Read(await admin.PostAsJsonAsync(planPath + "/review", new { expectedRevision = revision++, approve = true, note = "Duyệt sửa tại chỗ" }));
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=";
        var evidence = new[] { new EvidenceImageData("image/png", png) };
        await Read(await technician.PostAsJsonAsync(planPath + "/execute", new { expectedRevision = revision++ }));
        var report = await Read(await technician.PostAsJsonAsync(jobPath + "/reports", new { expectedRevision = revision++,
            cause = "Loose connector", work = "Reseated connector", components = "None", testResults = "Bench checks passed",
            notes = "In-place repair", connectivityPassed = true, operationPassed = true, images = evidence }));
        var reportId = report.GetProperty("id").GetInt32();
        await Read(await owner.PostAsJsonAsync(jobPath + "/confirm-operation", new { expectedRevision = revision++, reportId, note = "Đã kiểm tra" }));
        var closed = await Read(await admin.PostAsJsonAsync(jobPath + "/approve", new { expectedRevision = revision, reportId, note = "Đã nghiệm thu" }));
        Assert.Equal("CLOSED", closed.GetProperty("status").GetString());
        Assert.Equal("RESOLVED", (await Read(await owner.GetAsync($"{incidents}/{incidentId}"))).GetProperty("status").GetString());
        Assert.Empty(await db.ServiceDeviceReplacements.AsNoTracking().Where(x => x.JobId == jobId).ToArrayAsync());
        Assert.Empty(await db.RentalDeviceAssignments.AsNoTracking().Where(x => x.ContractId == contract.Id).ToArrayAsync());
        Assert.Equal(rental.FarmSerials.Count, await db.Set<ElectronicRentalFarmSerial>().CountAsync(x => x.ElectronicRentalId == rental.Id));
        Assert.Equal(inventoryMovements, await db.Set<StockMovement>().CountAsync());
        Assert.Equal(devices.Select(x => x.GetProperty("id").GetInt32()).Order(),
            (await Devices(owner)).Select(x => x.GetProperty("id").GetInt32()).Order());
        Assert.NotNull(await db.Set<ElectronicRental>().Where(x => x.Id == rental.Id).Select(x => x.ActivatedAt).SingleAsync());
    }

    private async Task VerifyTestReportAcceptanceAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host,
        HttpClient tech, HttpClient admin, AppDbContext db, string path, int jobId, int revision, string replacementSerial, string browser,
        HttpClient gateway, InstallationTestRecord[] testRecords)
    {
        var clock = (PaidInstallationWorkflowTests.TestClock)host.Services.GetRequiredService<TimeProvider>();
        using var owner = await Login("owner@example.com", host);
        var acceptance = "/api/installation-acceptances/" + jobId;
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(acceptance)).StatusCode);
        var work = (await Read(await tech.GetAsync(path))).Deserialize<FieldWorkView>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var verification = work.Verification!.Checks.Where(check => check.Required && check.Kind != "boundary" &&
            !work.Verification.Results.Any(result => result.Id == check.Id))
            .Select(check => new VerificationInput(check.Id, "VERIFIED", check.SurveyValue ?? "Confirmed on site")).ToArray();
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PutAsJsonAsync(path + "/reports/draft",
            new FieldReportInput(revision++, true, null, null, null, null, Verification: verification))).StatusCode);
        var photo = new EvidenceImageData("image/png", "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=");
        var report = new FieldReportInput(revision, true, "Installed and tested", null, null, [photo]);
        var submission = await Task.WhenAll(tech.PostAsJsonAsync(path + "/reports", report), tech.PostAsJsonAsync(path + "/reports", report));
        Assert.Single(submission, response => response.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(submission, response => response.StatusCode == HttpStatusCode.Conflict);
        var first = (await Read(await tech.GetAsync(path))).GetProperty("reports")[0].GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(acceptance)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(path + "/reports/" + first)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(path + "/reports/review",
            new FieldDecision(++revision, first, false, "Clarify the installation evidence"))).StatusCode);
        revision++;
        await RunInstallationBrowserAsync(host, tech, db, jobId, browser, "report");
        var revised = await Read(await tech.GetAsync(path));
        revision = revised.GetProperty("revision").GetInt32();
        var second = revised.GetProperty("reports")[0].GetProperty("id").GetInt32();
        Assert.NotEqual(first, second);
        var original = await Read(await admin.GetAsync(path + "/reports/" + first));
        Assert.Equal("RETURNED", original.GetProperty("report").GetProperty("status").GetString());
        Assert.Equal("Installed and tested", original.GetProperty("report").GetProperty("notes").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(path + "/trip/start-return", new FieldVersion(revision))).StatusCode);
        await RunInstallationBrowserAsync(host, tech, db, jobId, browser, "review", "admin@example.com", second);
        var approved = await Read(await owner.GetAsync(acceptance));
        Assert.Equal(4, approved.GetProperty("testPassed").GetInt32());
        Assert.Equal(4, approved.GetProperty("testTotal").GetInt32());
        Assert.Contains(approved.GetProperty("devices").EnumerateArray(), device => device.GetProperty("serial").GetString() == replacementSerial);
        Assert.False(approved.TryGetProperty("tests", out _));
        Assert.False(approved.TryGetProperty("faults", out _));
        if (Environment.GetEnvironmentVariable("B931_OWNER_DECISION") == "dispute")
        {
            await RunInstallationBrowserAsync(host, tech, db, jobId, browser, "dispute", "owner@example.com");
            var complaint = await Read(await admin.GetAsync(acceptance));
            var round = complaint.GetProperty("round");
            Assert.Equal("Disputed", round.GetProperty("outcome").GetString());
            Assert.Equal("Please verify sensor position", round.GetProperty("note").GetString());
            Assert.Equal(second, round.GetProperty("reportId").GetInt32());
            Assert.Equal("AWAITING_ACCEPTANCE_RESOLUTION", complaint.GetProperty("jobStatus").GetString());
            Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(path + "/trip/finish-return",
                new FieldVersion(complaint.GetProperty("jobRevision").GetInt32()))).StatusCode);
            var returned = await Read(await admin.GetAsync(acceptance));
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(acceptance + "/resolution",
                new AcceptanceResolution(round.GetProperty("id").GetInt32(),
                    returned.GetProperty("jobRevision").GetInt32(), "OnSite", "Verify placement at the farm"))).StatusCode);
            var supplement = await Read(await tech.GetAsync(path));
            Assert.Equal("WAITING_SUPPLEMENT", supplement.GetProperty("status").GetString());
            Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(path + "/trip/depart",
                new FieldVersion(supplement.GetProperty("revision").GetInt32()))).StatusCode);
            var plan = supplement.GetProperty("trips")[0].GetProperty("plan");
            var followUp = new InstallationTripRequest(plan.GetProperty("officeCode").GetString()!,
                plan.GetProperty("appointmentAt").GetDateTimeOffset().AddDays(1), 20, 30);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(path + "/trip/schedule",
                new FieldSchedule(supplement.GetProperty("revision").GetInt32(), followUp))).StatusCode);
            var scheduled = await Read(await tech.GetAsync(path));
            Assert.Equal(2, scheduled.GetProperty("trips").GetArrayLength());
            Assert.Equal("READY_TO_TRAVEL", scheduled.GetProperty("status").GetString());
            clock.FixedUtcNow = followUp.AppointmentAt;
            foreach (var action in new[] { "depart", "arrive", "start-installation" })
            {
                var current = await Read(await tech.GetAsync(path));
                Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(path + "/trip/" + action,
                    new FieldVersion(current.GetProperty("revision").GetInt32(), action == "arrive" ? [photo] : null))).StatusCode);
            }
            var installation = await Read(await tech.GetAsync(path));
            var currentRevision = installation.GetProperty("revision").GetInt32();
            Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync(path + "/reports",
                new FieldReportInput(currentRevision, true, null, null, null, [photo]))).StatusCode);
            var execution = Guid.NewGuid();
            var attempt = await Read(await tech.PostAsJsonAsync(path + "/tests", new PrepareInstallationTest(execution, currentRevision)));
            var testPath = "/api/device/installation-tests/" + attempt.GetProperty("id").GetInt32() + "/events";
            async Task<JsonElement> Send(InstallationTestDeviceEvent entry) =>
                (await Read(await gateway.PostAsJsonAsync(testPath, entry))).GetProperty("attempt");
            var flight = await Send(new(execution, "flight-start", null));
            var sync = Guid.NewGuid();
            await Send(new(execution, "flight-end", sync));
            await Send(new(execution, "sync-start", sync));
            var records = testRecords.Select(row => row with
            {
                MeasuredAt = flight.GetProperty("flightStartedAt").GetDateTimeOffset()
            }).ToArray();
            await Send(new(execution, "records", sync, Records: records));
            var synchronized = await Send(new(execution, "sync-complete", sync, ReceiptKeys: records.Select(row => row.Key).ToArray()));
            var results = synchronized.GetProperty("results").EnumerateArray().ToArray();
            Assert.Equal(4, results.Length);
            Assert.All(results, row => Assert.Equal("Passed", row.GetProperty("status").GetString()));
            currentRevision = (await Read(await tech.GetAsync(path))).GetProperty("revision").GetInt32();
            Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync(path + "/reports",
                new FieldReportInput(currentRevision, true, "Follow-up test completed", null, null, [photo]))).StatusCode);
            var submitted = await Read(await tech.GetAsync(path));
            var followUpReport = submitted.GetProperty("reports")[0].GetProperty("id").GetInt32();
            await RunInstallationBrowserAsync(host, tech, db, jobId, browser, "review", "admin@example.com", followUpReport);
            using var followUpOwner = await Login("owner@example.com", host);
            var next = await Read(await followUpOwner.GetAsync(acceptance));
            Assert.Contains(next.GetProperty("history").EnumerateArray(), item =>
                item.GetProperty("outcome").GetString() == "Disputed" && item.GetProperty("note").GetString() == "Please verify sensor position");
            await RunInstallationBrowserAsync(host, tech, db, jobId, browser, "acceptance", "owner@example.com");
            Assert.Equal("Accepted", (await Read(await followUpOwner.GetAsync(acceptance))).GetProperty("round").GetProperty("outcome").GetString());
            return;
        }
        await RunInstallationBrowserAsync(host, tech, db, jobId, browser, "acceptance", "owner@example.com");
        var accepted = await Read(await owner.GetAsync(acceptance));
        Assert.Equal("Accepted", accepted.GetProperty("round").GetProperty("outcome").GetString());
        Assert.Contains(accepted.GetProperty("jobStatus").GetString(), new[] { "AWAITING_CONTRACT_CONFIRMATION", "AWAITING_RENTAL_BALANCE" });
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(acceptance + "/decision",
            new AcceptanceDecision(accepted.GetProperty("round").GetProperty("id").GetInt32(), 2, true, null))).StatusCode);
        var field = await Read(await tech.GetAsync(path));
        var damaged = field.GetProperty("stockReturns").EnumerateArray().First(row => row.GetProperty("condition").GetString() == "damaged");
        var serialId = damaged.GetProperty("serialId").GetInt32();
        var inventory = await db.Set<InstallationStockSerial>().AsNoTracking().Where(row => row.Id == serialId)
            .Select(row => new { row.Device.ProductId, row.Device.DeviceCode, row.InventoryDeviceId }).SingleAsync();
        await RunInstallationBrowserAsync(host, tech, db, jobId, browser, "return");
        await RunInstallationBrowserAsync(host, tech, db, jobId, browser, "warehouse", "admin@example.com",
            stockProduct: inventory.ProductId, stockSerial: inventory.DeviceCode);
        Assert.Equal(InventoryDeviceStatus.Available, await db.Set<InventoryDevice>().Where(row => row.Id == inventory.InventoryDeviceId)
            .Select(row => row.Status).SingleAsync());
    }

    private static async Task RunInstallationBrowserAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host,
        HttpClient technician, AppDbContext db, int jobId, string script, string phase, string? email = null, int? reportId = null,
        int? stockProduct = null, string? stockSerial = null)
    {
        var start = new System.Diagnostics.ProcessStartInfo("node") { UseShellExecute = false };
        start.ArgumentList.Add(script);
        start.Environment["B931_API_ORIGIN"] = technician.BaseAddress!.GetLeftPart(UriPartial.Authority);
        var assigned = await db.InstallationJobs.Where(job => job.Id == jobId).Select(job => job.TechnicianId).SingleAsync();
        start.Environment["B931_TECH_EMAIL"] = email ?? await db.Users.Where(user => user.Id == assigned).Select(user => user.Email).SingleAsync();
        start.Environment["B931_FIXTURE_PASSWORD"] = "Test-password-123!";
        start.Environment["B931_JOB_ID"] = jobId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        start.Environment["B931_BROWSER_PHASE"] = phase;
        if (reportId is int id) start.Environment["B931_REPORT_ID"] = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (stockProduct is int product) start.Environment["B931_STOCK_PRODUCT"] = product.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (stockSerial is not null) start.Environment["B931_STOCK_SERIAL"] = stockSerial;
        var clock = (PaidInstallationWorkflowTests.TestClock)host.Services.GetRequiredService<TimeProvider>();
        if (phase is "report" or "review" or "acceptance" or "dispute" or "return" or "warehouse")
            clock.FixedUtcNow = clock.GetUtcNow().AddMinutes(1);
        using var browser = System.Diagnostics.Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try { await browser.WaitForExitAsync(timeout.Token); }
        finally { if (!browser.HasExited) browser.Kill(entireProcessTree: true); }
        Assert.Equal(0, browser.ExitCode);
    }

    private static async Task<int> SeedForeignStockSerialAsync(AppDbContext db, int jobId, FieldDevice gateway, int actor, DateTimeOffset now)
    {
        var report = await db.Set<InstallationStockReport>().Include(row => row.Job).ThenInclude(job => job.InstallationRequest)
            .ThenInclude(request => request.Proposal).SingleAsync(row => row.Serials.Any(serial => serial.Id == gateway.SerialId));
        var request = report.Job.InstallationRequest;
        var proposal = request.Proposal;
        var foreignLine = new ProposalLine { EquipmentScope = "FARM", DeviceType = gateway.Name, Quantity = 1 };
        var foreignRequest = new InstallationRequest
        {
            FarmId = request.FarmId, OwnerId = request.OwnerId, SubmittedByUserId = request.SubmittedByUserId,
            Status = InstallationRequestStatus.APPROVED, SubmittedAt = now,
            Proposal = new DeviceProposal
            {
                ConsultationId = proposal.ConsultationId, SurveyId = proposal.SurveyId, Revision = proposal.Revision + 1,
                CreatedByUserId = proposal.CreatedByUserId, CreatedAt = now, Lines = [foreignLine],
            }
        };
        var stock = await db.Set<InventoryDevice>().SingleAsync(item =>
            item.ProductId == gateway.TypeId && item.Status == InventoryDeviceStatus.Available);
        stock.Status = InventoryDeviceStatus.Issued;
        var serial = new InstallationStockSerial
        {
            Device = stock, Report = new InstallationStockReport
            {
                Job = new InstallationJob { InstallationRequest = foreignRequest, TechnicianId = actor, CreatedAt = now, Status = InstallationJobStatus.READY_TO_TRAVEL },
                TechnicianId = actor, HoldId = report.HoldId, Status = InstallationStockReportStatus.Approved, Version = 1
            }
        };
        db.Add(serial);
        await db.SaveChangesAsync();
        serial.ProposalLineId = foreignLine.Id;
        await db.SaveChangesAsync();
        Assert.NotEqual(jobId, serial.Report.JobId);
        return serial.Id;
    }

    internal static async Task<OnlineReportDeviceRecommendation> ImportTestProduct(HttpClient admin, int quantity = 2, string title = "Soil monitor")
    {
        var sku = Guid.NewGuid().ToString("N");
        // The general catalog requires a listed capability when publishing a product fixture.
        var measurements = title == "Soil monitor" ? new[] { "soil_moisture" } : new[] { "telemetry" };
        await Read(await admin.PostAsJsonAsync("/api/admin/inventory/imports", new
        {
            quantity, entries = new[] { new { sku, batchCode = "LOT", title, measurements,
                technicalSpecifications = title == "Soil monitor" ? "Thông số cảm biến kiểm thử" : "Thông số thiết bị kiểm thử",
                image = new { contentType = "image/png", dataBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=" } } }
        }));
        var stock = await Read(await admin.GetAsync("/api/admin/inventory/products"));
        var typeId = stock.EnumerateArray().Single(x => x.GetProperty("sku").GetString() == sku.ToUpperInvariant()).GetProperty("id").GetInt32();
        var created = await Read(await admin.PostAsJsonAsync("/api/admin/public-devices", new
        {
            expectedRevision = 0, title, body = "Field monitoring", inventoryDeviceTypeId = typeId,
            estimatedMonthlyRentVnd = 12000, measurementsJson = JsonSerializer.Serialize(measurements), allowRental = true
        }));
        await Read(await admin.PostAsJsonAsync($"/api/admin/public-devices/{created.GetProperty("id").GetInt32()}/publish", new { expectedRevision = 1, confirmSpecifications = true }));
        return new(created.GetProperty("id").GetInt32(), 1, null, MonthlyRentVnd: 12000);
    }
}
