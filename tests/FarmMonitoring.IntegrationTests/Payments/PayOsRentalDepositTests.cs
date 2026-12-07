using System.Net.Mail;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Alerts;
using FarmMonitoring.Infrastructure.BackgroundJobs;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.CropFlex;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public sealed class PayOsRentalDepositTests : IAsyncLifetime
{
    private readonly ApiFactory factory = new();

    public Task InitializeAsync() => factory.InitializeAsync();
    public Task DisposeAsync() => factory.DisposeAsync().AsTask();

    [Fact]
    public async Task Admin_only_checkout_and_reconciliation_endpoints()
    {
        const string path = "/api/consultations/10/proposals/20/deposit-payment";
        const string route = "/api/consultations/10/proposals/20/";
        using var guest = factory.CreateApiClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.PostAsync(path, null)).StatusCode);
        using var engineer = await Login("engineer@example.com");
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync(path + "/details")).StatusCode);
        var adjustment = new RequestRentalAdjustment("Đổi thời hạn thuê", true);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsJsonAsync(route + "request-adjustment", adjustment)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.PostAsJsonAsync(route + "request-adjustment", adjustment)).StatusCode);
        using var owner = await Login("owner@example.com");
        var email = new SendRentalPaymentEmail(1, Guid.NewGuid(), null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.PostAsJsonAsync(path + "/email", email)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsJsonAsync(path + "/email", email)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(path + "/email", email)).StatusCode);
        using var admin = await Login("admin@example.com");
        var technicianEmail = $"email-tech-{Guid.NewGuid():N}@example.test";
        using var created = await factory.CreateFixtureUserAsync(admin, new
        {
            email = technicianEmail, fullName = "Email fixture technician",
            password = "Test-password-123!", roles = new[] { "Technician" }
        });
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        using var technician = await Login(technicianEmail);
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.PostAsJsonAsync(path + "/email", email)).StatusCode);
        foreach (var client in new[] { owner, technician })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/payments/payos")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(path + "/details")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(path, null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(route + "request-adjustment", adjustment)).StatusCode);
            foreach (var action in new[] { "resume-rental", "cancel-rental" })
                Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(route + action, new CancelRentalRequest(true, "Test"))).StatusCode);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync(
            "/api/consultations/2147483647/proposals/20/deposit-payment/email", email)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync("/api/payments/payos")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync(path + "/details")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsync(path, null)).StatusCode);
        foreach (var action in new[] { "resume-rental", "cancel-rental" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsJsonAsync(route + action, new CancelRentalRequest(true, "Test"))).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await guest.PostAsJsonAsync(route + action, new CancelRentalRequest(true, "Test"))).StatusCode);
        }
    }

    [Fact]
    public async Task Schema76_upgrade_adds_shared_transaction_type_without_new_payment_store()
    {
        await using var historical = new ApiFactory { InitialMigration = "20261130070409_RentalDepositPolicies" };
        await historical.InitializeAsync();
        await using var scope = historical.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await MigrationCheckpoint.AssertAppliedAsync(db, 76);
        await db.GetService<IMigrator>().MigrateAsync("20261130080305_RentalDepositReminder");
        await MigrationCheckpoint.AssertAppliedAsync(db, 78);
        Assert.True(await db.Database.SqlQuery<bool>($"SELECT to_regclass('public.payos_transactions') IS NOT NULL AS \"Value\"").SingleAsync());
        Assert.False(await db.Database.SqlQuery<bool>($"SELECT to_regclass('public.rental_deposit_payments') IS NOT NULL AS \"Value\"").SingleAsync());
    }

    [Theory]
    [InlineData("Paid")]
    [InlineData("PaidOnly")]
    [InlineData("RecoverMissingCheckout")]
    [InlineData("RecoverLostCheckout")]
    [InlineData("RecoverUnconfiguredCheckout")]
    [InlineData("Expired")]
    [InlineData("Pending")]
    [InlineData("Unknown")]
    [InlineData("Timeout")]
    [InlineData("WrongAmount")]
    [InlineData("Resume")]
    [InlineData("ResumeStock")]
    [InlineData("ResumeError")]
    [InlineData("CancelActive")]
    [InlineData("CancelExpired")]
    [InlineData("CancelFailed")]
    [InlineData("CancelPaid")]
    [InlineData("CancelUnknown")]
    [InlineData("CancelRace")]
    [InlineData("AdjustOnline")]
    [InlineData("AdjustDraft")]
    [InlineData("AdjustDraftAgain")]
    [InlineData("AdjustDraftLinkFailure")]
    [InlineData("AdjustDraftLifecycle")]
    [InlineData("AdjustReturning")]
    [InlineData("AdjustCompleted")]
    [InlineData("AdjustExpired")]
    [InlineData("AdjustFailed")]
    [InlineData("AdjustTimeout")]
    [InlineData("AdjustPaid")]
    [InlineData("AdjustRace")]
    public async Task Verified_payment_confirms_hold_once_and_mismatched_amount_needs_reconciliation(string outcome)
    {
        var now = DateTimeOffset.UtcNow;
        long orderCode;
        int proposalId;
        int holdId;
        int typeId;
        int reportId;
        int consultationId;
        var serial = "B0632-" + Guid.NewGuid().ToString("N");
        int adminId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            adminId = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
            var engineerId = await db.Users.Where(x => x.Email == "engineer@example.com").Select(x => x.Id).SingleAsync();
            var consultation = new Consultation { CustomerName = "Deposit test", Email = "deposit-prospect@example.test", Phone = "0901234567", FarmLocation = "Test",
                ServiceNeed = "Rental", Content = "Rental deposit", Channel = outcome.StartsWith("AdjustDraft", StringComparison.Ordinal) ? "ONLINE" : null, Status = ConsultationStatus.IN_PROGRESS, EngineerId = engineerId, CreatedAt = now };
            var survey = new FarmSurvey { Consultation = consultation, Revision = 1, EngineerId = engineerId,
                FarmName = "Test", FarmLocation = "Test", CreatedAt = now };
            var proposal = new DeviceProposal { Consultation = consultation, Survey = survey, Revision = 1, CreatedByUserId = engineerId,
                CreatedAt = now, Status = ProposalStatus.WAITING_DEPOSIT, ApprovedRentalZonesJson = "[]" };
            db.Add(proposal);
            await db.SaveChangesAsync();
            proposalId = proposal.Id;
            consultationId = consultation.Id;
            const string draftSource = """
                {"farmName":"Vườn nguồn","address":"Cần Thơ","declaredArea":1,"areaUnit":"ha","crop":"Mít","description":"Cần theo dõi","monitoringNeeds":"Độ ẩm","requestedInstallationAt":"2099-01-01T00:00:00Z","verification":"CUSTOMER","surveyChannel":"ONLINE",
                 "boundary":{"type":"Polygon","coordinates":[[[105,10],[105.001,10],[105.001,10.001],[105,10.001],[105,10]]]},
                 "zones":[{"key":"583404d0-909f-4724-81dc-85027b00d112","name":"Zone nguồn","crop":"Mít","power":"GRID","declaredAreaHa":0.2,"growth":"Trưởng thành","description":"Zone nguồn","cropCondition":"Tốt","notes":"Không có",
                   "verification":"CUSTOMER","rentalMonths":3},
                  {"key":"583404d0-909f-4724-81dc-85027b00d113","name":"Zone hai","crop":"Mít","power":"GRID","declaredAreaHa":0.2,"growth":"Trưởng thành","description":"Zone hai","cropCondition":"Tốt","notes":"Không có","verification":"CUSTOMER","rentalMonths":3}],
                 "images":[{"contentType":"image/png","dataBase64":"iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII="}],"rentalPlanVersion":1}
                """;
            var report = new OnlineConsultationReport { ConsultationId = consultationId, EngineerId = engineerId,
                Revision = 1, Version = 1, Status = OnlineReportStatus.Approved, ReviewedAt = now,
                ReviewerId = adminId, ContentJson = outcome.StartsWith("AdjustDraft", StringComparison.Ordinal) ? draftSource : outcome.StartsWith("Adjust", StringComparison.Ordinal) ? "{\"rentalPlanVersion\":1}" : "{}", CreatedAt = now };
            var type = new InventoryDeviceType { Title = "Stock fixture", Sku = serial };
            db.AddRange(report, type);
            await db.SaveChangesAsync();
            reportId = report.Id;
            proposal.SourceReportId = reportId;
            if (outcome.StartsWith("Recover", StringComparison.Ordinal))
            {
                proposal.PlanConfirmedAt = now.AddMinutes(-5);
                proposal.PlanConfirmedByUserId = adminId;
            }
            typeId = type.Id;
            if (outcome is "Expired" or "CancelActive")
                db.Add(new PublicContent { InventoryDeviceTypeId = typeId, Kind = PublicContentKind.DEVICE,
                    Title = "Stock fixture", Published = true, Available = true, AllowRental = true,
                    EstimatedMonthlyRentVnd = 55000 });
            if (outcome.StartsWith("Resume", StringComparison.Ordinal))
            {
                var item = new OnlineReportDeviceRecommendation(1, 1, null, InventoryDeviceTypeId: typeId);
                proposal.ApprovedRentalZonesJson = JsonSerializer.Serialize(new[]
                {
                    new ApprovedRentalZone(Guid.NewGuid(), 1, "Zone A", 3, 55000, 165000, null,
                        [new ApprovedRentalDevice(item, 165000)])
                }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            }
            db.Add(new StockImport { ActorId = adminId, CreatedAt = now,
                Devices = [new() { ProductId = typeId, DeviceCode = serial, Status = InventoryDeviceStatus.Available }] });
            await db.SaveChangesAsync();
            await CheckStock(1);
            var hold = new RentalStockHold { DeviceProposalId = proposal.Id, Status = RentalStockHoldStatus.Temporary, CreatedAt = now,
                Lines = [new() { InventoryDeviceTypeId = typeId, Sku = serial, Quantity = 1 }] };
            db.Add(hold);
            await db.SaveChangesAsync();
            holdId = hold.Id;
            var policyId = await db.Set<RentalDepositPolicyVersion>().Where(x => x.Id == 1).Select(x => x.Id).SingleAsync();
            db.Add(new RentalDeposit { HoldId = hold.Id, PolicyVersionId = policyId, RateBps = 3000, RentalVnd = 165000,
                CropFlexFeeVnd = 16500, DepositVnd = 49500, InitialPaymentVnd = 66000, RemainingVnd = 115500, CreatedAt = now });
            await db.SaveChangesAsync();
        }
        await CheckStock(0);
        if (outcome.StartsWith("Recover", StringComparison.Ordinal))
        {
            var checkoutProvider = new AdjustedCheckoutProvider
            {
                IsConfigured = outcome != "RecoverUnconfiguredCheckout",
                LoseFirstResponse = outcome == "RecoverLostCheckout"
            };
            async Task Worker()
            {
                await using var workerScope = factory.Services.CreateAsyncScope();
                var repository = workerScope.ServiceProvider.GetRequiredService<ConsultationRepository>();
                var checkoutService = new PayOsService(repository, checkoutProvider, new Actor(adminId), TimeProvider.System);
                await repository.RecoverRentalDepositsAsync(checkoutService, checkoutProvider, now.AddMinutes(5), default);
            }
            if (outcome == "RecoverMissingCheckout")
                await Task.WhenAll(Worker(), Worker());
            else
                await Worker();
            await Worker();

            await using var verification = factory.Services.CreateAsyncScope();
            var db = verification.ServiceProvider.GetRequiredService<AppDbContext>();
            var attempts = await db.Set<PayOsTransaction>().Where(x => x.RentalProposalId == proposalId).ToArrayAsync();
            if (outcome == "RecoverUnconfiguredCheckout")
            {
                Assert.Empty(attempts);
                Assert.Equal(0, checkoutProvider.Creates);
                Assert.Equal(1, await NoticeCount("Chưa tạo được link đặt cọc thuê thiết bị"));
                var overview = await verification.ServiceProvider.GetRequiredService<IProposalRepository>().GetDepositOverviewAsync(proposalId, default);
                Assert.Equal("LINK_CREATION_FAILED", overview!.PaymentStatus);
            }
            else
            {
                var attempt = Assert.Single(attempts);
                Assert.Equal("PENDING", attempt.Status);
                Assert.False(string.IsNullOrWhiteSpace(attempt.CheckoutUrl));
                Assert.Equal(1, checkoutProvider.Creates);
            }
            Assert.Equal(1, await db.Set<RentalStockHold>().CountAsync(x => x.DeviceProposalId == proposalId && x.Status == RentalStockHoldStatus.Temporary));
            return;
        }
        var provider = new DepositProvider { FailNew = outcome == "ResumeError" };
        async Task<PayOsCheckout?> Checkout()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var repo = scope.ServiceProvider.GetRequiredService<IPayOsRepository>();
            return await new PayOsService(repo, provider, new Actor(adminId), TimeProvider.System)
                .CheckoutRentalDepositAsync(consultationId, proposalId, default);
        }
        await Assert.ThrowsAsync<TimeoutException>(Checkout);
        Assert.Equal(1, await NoticeCount("Chưa tạo được link đặt cọc thuê thiết bị"));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(OnlineReportStatus.Approved, await db.Set<OnlineConsultationReport>().Where(x => x.Id == reportId).Select(x => x.Status).SingleAsync());
            Assert.Equal(ProposalStatus.WAITING_DEPOSIT, await db.DeviceProposals.Where(x => x.Id == proposalId).Select(x => x.Status).SingleAsync());
            Assert.Equal(RentalStockHoldStatus.Temporary, await db.Set<RentalStockHold>().Where(x => x.Id == holdId).Select(x => x.Status).SingleAsync());
        }
        await CheckStock(0);

        await RunDeadline(now.AddHours(12).AddSeconds(-1));
        Assert.Equal(0, await NoticeCount("Yêu cầu tạo link thanh toán"));
        await Task.WhenAll(RunDeadline(now.AddHours(12)), RunDeadline(now.AddHours(12)));
        Assert.Equal(0, await NoticeCount("Nhắc khách hàng thanh toán đặt cọc"));
        Assert.Equal(0, await NoticeCount("Yêu cầu tạo link thanh toán"));
        await RunDeadline(now.AddHours(50));
        Assert.Equal(0, await NoticeCount("Yêu cầu tạo link thanh toán"));
        Assert.Equal(0, await NoticeCount("Đặt cọc hết hạn, chờ xử lý"));
        await CheckStock(0);

        async Task<PayOsCheckout?> Resume()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            return await new PayOsService(scope.ServiceProvider.GetRequiredService<IPayOsRepository>(), provider,
                new Actor(adminId), TimeProvider.System).ResumeRentalAsync(consultationId, proposalId, default);
        }

        async Task Cancel(CancelRentalRequest request)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await new PayOsService(scope.ServiceProvider.GetRequiredService<IPayOsRepository>(), provider,
                new Actor(adminId), TimeProvider.System).CancelRentalAsync(consultationId, proposalId, request, default);
        }

        var cancel = new CancelRentalRequest(true, "Khách đã xác nhận không thuê.");
        async Task CheckCancelled()
        {
            await CheckStock(1);
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var proposal = await db.DeviceProposals.SingleAsync(x => x.Id == proposalId);
            Assert.Equal(ProposalStatus.CANCELLED, proposal.Status);
            Assert.Equal("[]", proposal.ApprovedRentalZonesJson);
            Assert.Equal(ConsultationStatus.CANCELLED, await db.Consultations.Where(x => x.Id == consultationId).Select(x => x.Status).SingleAsync());
            Assert.Equal(OnlineReportStatus.Approved, await db.Set<OnlineConsultationReport>().Where(x => x.Id == reportId).Select(x => x.Status).SingleAsync());
            Assert.Equal(RentalStockHoldStatus.Released, await db.Set<RentalStockHold>().Where(x => x.Id == holdId).Select(x => x.Status).SingleAsync());
            var history = await db.Set<ConsultationHistory>().SingleAsync(x => x.ConsultationId == consultationId && x.Action == ConsultationAction.RENTAL_CANCELLED);
            Assert.Equal(adminId, history.UserId);
            Assert.Contains(cancel.Reason!, history.Notes);
            Assert.Equal(66000, await db.Set<RentalDeposit>().Where(x => x.HoldId == holdId).Select(x => x.InitialPaymentVnd).SingleAsync());
            await Assert.ThrowsAsync<FarmMonitoring.Application.Common.ConflictException>(Checkout);
            await Assert.ThrowsAsync<FarmMonitoring.Application.Common.ConflictException>(Resume);
        }

        async Task Adjust(RequestRentalAdjustment request)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await new PayOsService(scope.ServiceProvider.GetRequiredService<IPayOsRepository>(), provider,
                new Actor(adminId), TimeProvider.System).RequestAdjustmentAsync(consultationId, proposalId, request, default);
        }

        async Task<RentalAdjustmentView> CheckAdjustment(string expectedStatus)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var adjustment = await scope.ServiceProvider.GetRequiredService<IConsultationRepository>()
                .GetRentalAdjustmentAsync(consultationId, default);
            Assert.NotNull(adjustment);
            Assert.Equal(expectedStatus, adjustment.Status);
            Assert.Equal(reportId, adjustment.SourceReportId);
            Assert.Equal(proposalId, adjustment.SourceProposalId);
            Assert.Equal("Đổi thời hạn thuê", adjustment.Reason);
            var proposal = await db.DeviceProposals.SingleAsync(x => x.Id == proposalId);
            Assert.Equal(ProposalStatus.SUPERSEDED, proposal.Status);
            Assert.Equal("[]", proposal.ApprovedRentalZonesJson);
            Assert.Equal(ConsultationStatus.IN_PROGRESS, await db.Consultations.Where(x => x.Id == consultationId).Select(x => x.Status).SingleAsync());
            Assert.Equal(OnlineReportStatus.Approved, await db.Set<OnlineConsultationReport>().Where(x => x.Id == reportId).Select(x => x.Status).SingleAsync());
            Assert.Equal(RentalStockHoldStatus.Released, await db.Set<RentalStockHold>().Where(x => x.Id == holdId).Select(x => x.Status).SingleAsync());
            Assert.Equal(66000, await db.Set<RentalDeposit>().Where(x => x.HoldId == holdId).Select(x => x.InitialPaymentVnd).SingleAsync());
            await CheckStock(1);
            return adjustment;
        }

        var adjustmentRequest = new RequestRentalAdjustment("Đổi thời hạn thuê", true);
        if (outcome == "AdjustFailed")
        {
            await Adjust(adjustmentRequest);
            await CheckAdjustment("WAITING_ASSIGNMENT");
            Assert.Equal(0, provider.Cancellations);
            return;
        }

        if (outcome == "CancelFailed")
        {
            await Cancel(cancel);
            await CheckCancelled();
            Assert.Equal(0, provider.Cancellations);
            return;
        }

        // Provider confirms the first attempt failed. The immediate retry creates a link, but its response is lost.
        await Assert.ThrowsAsync<TimeoutException>(Checkout);
        var restored = Assert.IsType<PayOsCheckout>(await Checkout());
        var repeated = Assert.IsType<PayOsCheckout>(await Checkout());
        Assert.Equal(restored, repeated);
        Assert.Equal(2, provider.Creates);
        Assert.Equal(provider.OrderCode, restored.OrderCode);
        Assert.Equal(provider.LinkId, restored.PaymentLinkId);
        if (outcome == "Pending")
        {
            await using var readScope = factory.Services.CreateAsyncScope();
            var overview = await readScope.ServiceProvider.GetRequiredService<IProposalRepository>()
                .GetDepositOverviewAsync(proposalId, default);
            Assert.Equal(new RentalDepositOverview("Temporary", "PENDING", 3000, 165000, 16500, 49500, 66000, 115500), overview);
            var details = await readScope.ServiceProvider.GetRequiredService<IProposalRepository>()
                .GetRentalPaymentDetailsAsync(proposalId, default);
            Assert.Equal(overview, details.DepositOverview);
            await CheckRentalEmailAsync(consultationId, proposalId, adminId, restored, now);
            var activeHold = Assert.Single(details.Holds);
            Assert.Equal(activeHold.Id, details.CurrentHoldId);
            Assert.Equal(restored.OrderCode, details.CurrentCheckout?.OrderCode);
            Assert.Equal(2, details.Transactions.Count);
            Assert.All(details.Transactions, payment => Assert.Equal(activeHold.Id, payment.HoldId));
            using var admin = await Login("admin@example.com");
            using var response = await admin.GetAsync($"/api/consultations/{consultationId}/proposals/{proposalId}/deposit-payment/details");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var payments = await admin.GetAsync($"/api/payments/payos?search={restored.OrderCode}&paymentType=RENTAL_DEPOSIT&status=PENDING&pageSize=1");
            Assert.Equal(HttpStatusCode.OK, payments.StatusCode);
            var paymentBody = await payments.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(restored.OrderCode, paymentBody.GetProperty("data")[0].GetProperty("orderCode").GetInt64());
            Assert.False(paymentBody.GetProperty("data")[0].TryGetProperty("checkoutUrl", out _));

            using var consultations = await admin.GetAsync("/api/consultations?payment=DEPOSIT_WAITING&pageSize=100");
            Assert.Equal(HttpStatusCode.OK, consultations.StatusCode);
            var consultationBody = await consultations.Content.ReadFromJsonAsync<JsonElement>();
            var item = Assert.Single(consultationBody.GetProperty("data").EnumerateArray(), x => x.GetProperty("id").GetInt32() == consultationId);
            Assert.Equal("PENDING", item.GetProperty("rentalPaymentStatus").GetString());
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(
                $"/api/consultations/{int.MaxValue}/proposals/{proposalId}/deposit-payment/details")).StatusCode);
        }
        Assert.Equal(provider.Url, restored.CheckoutUrl);
        orderCode = restored.OrderCode;
        var link = restored.PaymentLinkId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var attempts = await db.Set<PayOsTransaction>().Where(x => x.RentalProposalId == proposalId).OrderBy(x => x.Id).ToArrayAsync();
            Assert.Equal(2, attempts.Length);
            Assert.Equal("FAILED", attempts[0].Status);
            Assert.Equal(TimeSpan.FromHours(48), attempts[1].ExpiresAt - attempts[1].CreatedAt);
            Assert.Equal(attempts[1].ExpiresAt, restored.ExpiresAt);
            using var guest = factory.CreateApiClient();
            var publicStatus = await guest.GetAsync("/api/payments/payos/public/" + attempts[1].PublicStatusToken);
            Assert.Equal(HttpStatusCode.OK, publicStatus.StatusCode);
            var publicData = (await publicStatus.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
            Assert.Equal("PENDING", publicData.GetProperty("status").GetString());
            Assert.Single(publicData.EnumerateObject());
            var token = attempts[1].PublicStatusToken!;
            var changed = (token[0] == 'a' ? "b" : "a") + token[1..];
            Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync("/api/payments/payos/public/" + changed)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync("/api/payments/payos/public/invalid-token")).StatusCode);
            var prior = await guest.GetFromJsonAsync<JsonElement>("/api/payments/payos/public/" + attempts[0].PublicStatusToken);
            Assert.Equal("FAILED", prior.GetProperty("data").GetProperty("status").GetString());
        }

        async Task CheckStock(int expected)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var stock = scope.ServiceProvider.GetRequiredService<IInventoryRepository>();
            Assert.Equal(expected, (await stock.ProductsAsync(false, default)).Single(x => x.Id == typeId).AvailableQuantity);
            var device = await db.Set<InventoryDevice>().SingleAsync(x => x.ProductId == typeId);
            Assert.Equal(serial, device.DeviceCode);
            Assert.Equal(InventoryDeviceStatus.Available, device.Status);
            if (outcome is "Expired" or "CancelActive")
            {
                var productId = await db.PublicContent.Where(x => x.InventoryDeviceTypeId == typeId).Select(x => x.Id).SingleAsync();
                using var guest = factory.CreateApiClient();
                var publicDevice = (await guest.GetFromJsonAsync<JsonElement>($"/api/public-devices/{productId}")).GetProperty("data");
                Assert.Equal(expected, publicDevice.GetProperty("availableQuantity").GetInt32());
                var home = (await guest.GetFromJsonAsync<JsonElement>("/api/public-devices")).GetProperty("data");
                Assert.Equal(expected, Assert.Single(home.EnumerateArray(), item => item.GetProperty("id").GetInt32() == productId)
                    .GetProperty("availableQuantity").GetInt32());
                using var engineer = await Login("engineer@example.com");
                var catalog = (await engineer.GetFromJsonAsync<JsonElement>("/api/consultations/rental-catalog")).GetProperty("data");
                var items = catalog.EnumerateArray().Where(item => item.GetProperty("id").GetInt32() == productId).ToArray();
                if (expected == 0) Assert.Empty(items);
                else Assert.Equal(expected, Assert.Single(items).GetProperty("availableQuantity").GetInt32());
            }
        }

        var callback = new PayOsVerifiedWebhook(true, "00", orderCode, 66000, link, "provider-reference",
            now.AddMinutes(2).AddHours(7).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        async Task RunDeadline(DateTimeOffset at)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ConsultationRepository>()
                .ProcessRentalDepositDeadlinesAsync(provider, at, default);
        }

        async Task<int> NoticeCount(string subject)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var prefix = $"Yêu cầu tư vấn #{consultationId}.";
            var messages = await db.Notifications.Where(x => x.UserId == adminId && x.Subject == subject && x.Message.StartsWith(prefix))
                .Select(x => new { x.Message, x.NavigationPath }).ToArrayAsync();
            if (subject is "Chưa tạo được link đặt cọc thuê thiết bị" or "Nhắc khách hàng thanh toán đặt cọc" or "Đặt cọc hết hạn, chờ xử lý")
                Assert.All(messages, notification =>
                {
                    Assert.Equal($"/app/payments/rental-deposits/{consultationId}/{proposalId}", notification.NavigationPath);
                    Assert.DoesNotContain("/app/", notification.Message);
                });
            return messages.Length;
        }

        const string reminder = "Nhắc khách hàng thanh toán đặt cọc";
        const string released = "Đặt cọc hết hạn, chờ xử lý";
        if (outcome.StartsWith("Adjust", StringComparison.Ordinal))
        {
            if (outcome is "AdjustReturning" or "AdjustCompleted")
            {
                await using var setup = factory.Services.CreateAsyncScope();
                var db = setup.ServiceProvider.GetRequiredService<AppDbContext>();
                var lead = await db.Consultations.SingleAsync(x => x.Id == consultationId);
                lead.Channel = "ON_SITE";
                db.Add(new SiteVisitProposal { ConsultationId = consultationId, Revision = 1, CreatedBy = lead.EngineerId!.Value,
                    CreatedAt = now.AddDays(-1), Channel = "ON_SITE", ReviewStatus = "APPROVED", ScheduledAt = now.AddDays(-1),
                    ProposedAt = now.AddHours(-2), DepartedAt = now.AddHours(-3), ReturnStartedAt = now.AddMinutes(-30),
                    ReturnedAt = outcome == "AdjustCompleted" ? now.AddMinutes(-10) : null,
                    WorkStatus = outcome == "AdjustCompleted" ? "COMPLETED" : "RETURNING", AmountVnd = 145000,
                    Payment = new SiteVisitPayment { PaidAmountVnd = 145000, PaidAt = now.AddDays(-1), VerifiedAt = now.AddDays(-1) } });
                await db.SaveChangesAsync();
            }

            provider.Outcome = outcome switch { "AdjustExpired" => "Expired", "AdjustTimeout" => "Timeout", "AdjustPaid" => "Paid", _ => "Pending" };
            if (outcome == "AdjustExpired")
                await RunDeadline(restored.ExpiresAt);
            if (outcome == "AdjustRace")
                provider.AfterCancel = async () =>
                {
                    await using var race = factory.Services.CreateAsyncScope();
                    await race.ServiceProvider.GetRequiredService<IPayOsRepository>()
                        .ApplyVerifiedAsync(callback, now.AddMinutes(3), default);
                };
            if (outcome is "AdjustTimeout" or "AdjustPaid" or "AdjustRace")
            {
                await Assert.ThrowsAsync<ConflictException>(() => Adjust(adjustmentRequest));
                await CheckStock(0);
                await using var rejected = factory.Services.CreateAsyncScope();
                Assert.Null(await rejected.ServiceProvider.GetRequiredService<IConsultationRepository>()
                    .GetRentalAdjustmentAsync(consultationId, default));
                return;
            }

            await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => Adjust(new("  ", true)));
            await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => Adjust(new("Đổi thời hạn thuê", false)));
            if (outcome == "AdjustOnline")
            {
                var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
                {
                    try { await Adjust(adjustmentRequest); return true; }
                    catch (ConflictException) { return false; }
                }));
                Assert.Single(results, result => result);
            }
            else await Adjust(adjustmentRequest);
            await CheckAdjustment(outcome == "AdjustReturning" ? "WAITING_RETURN" : "WAITING_ASSIGNMENT");

            if (outcome == "AdjustReturning")
            {
                using var engineer = await Login("engineer@example.com");
                using var beforeReturn = await Login("admin@example.com");
                using var premature = await beforeReturn.PostAsJsonAsync($"/api/consultations/{consultationId}/assign", new { engineerId = 1 });
                Assert.Equal(HttpStatusCode.Conflict, premature.StatusCode);
                using var finish = await engineer.PostAsJsonAsync($"/api/consultations/{consultationId}/site-visit/finish-return", new { expectedRevision = 1 });
                Assert.True(finish.IsSuccessStatusCode, await finish.Content.ReadAsStringAsync());
                await using var returned = factory.Services.CreateAsyncScope();
                var returnedItem = await FindConsultationSummaryAsync(
                    returned.ServiceProvider.GetRequiredService<IConsultationRepository>(), consultationId);
                Assert.Equal("SUCCEEDED", returnedItem.SiteVisitPaymentStatus);
                Assert.Equal("WAITING_ASSIGNMENT", returnedItem.RentalAdjustmentStatus);
                await CheckAdjustment("WAITING_ASSIGNMENT");
            }
            if (outcome.StartsWith("AdjustDraft", StringComparison.Ordinal))
                await CheckAdjustmentDraftAsync(consultationId, reportId, typeId, adminId, restored, outcome);
            if (outcome == "AdjustOnline")
            {
                await Assert.ThrowsAsync<ConflictException>(Checkout);
                await Assert.ThrowsAsync<ConflictException>(Resume);
                await Assert.ThrowsAsync<ConflictException>(() => Cancel(cancel));
                using var admin = await Login("admin@example.com");
                var route = $"/api/consultations/{consultationId}/proposals/{proposalId}/deposit-payment";
                using var emailResponse = await admin.PostAsJsonAsync(route + "/email", new SendRentalPaymentEmail(orderCode, Guid.NewGuid(), null));
                Assert.Equal(HttpStatusCode.Conflict, emailResponse.StatusCode);
                using var materialize = await admin.PostAsync($"/api/consultations/{consultationId}/online-report/{reportId}/materialize-rental", null);
                Assert.Equal(HttpStatusCode.Conflict, materialize.StatusCode);
                await using var late = factory.Services.CreateAsyncScope();
                var repository = late.ServiceProvider.GetRequiredService<ConsultationRepository>();
                await repository.ApplyVerifiedAsync(callback, now.AddMinutes(3), default);
                await repository.ApplyVerifiedAsync(callback, now.AddMinutes(4), default);
                var db = late.ServiceProvider.GetRequiredService<AppDbContext>();
                Assert.Equal("RECONCILIATION_REQUIRED", await db.Set<PayOsTransaction>().Where(x => x.OrderCode == orderCode).Select(x => x.Status).SingleAsync());
                Assert.Equal(1, await db.Notifications.CountAsync(x => x.UserId == adminId && x.Channel == NotificationChannel.WEB &&
                    x.Subject == "Cần đối soát đặt cọc đến muộn" && x.Message.StartsWith($"Yêu cầu tư vấn #{consultationId}:")));
                // The admin list sorts oldest first. Reproduce the full-suite failure with
                // enough older leads to put this exact consultation outside the first page.
                db.Consultations.AddRange(Enumerable.Range(1, 100).Select(number => new Consultation
                {
                    CustomerName = $"Older customer {number}", Phone = "0901234567", FarmLocation = "Test farm",
                    ServiceNeed = "Monitoring", Content = "Pagination fixture", Status = ConsultationStatus.COMPLETED,
                    CreatedAt = now.AddYears(-1)
                }));
                await db.SaveChangesAsync();
                var firstPage = await repository.ListAsync(0, true, new ConsultationQuery { PageSize = 100 }, default);
                Assert.Equal(100, firstPage.Items.Count);
                Assert.DoesNotContain(firstPage.Items, item => item.Id == consultationId);
                var summary = await FindConsultationSummaryAsync(repository, consultationId);
                Assert.Equal("SUPERSEDED", summary.RentalPaymentStatus);
                Assert.Equal("WAITING_ASSIGNMENT", summary.RentalAdjustmentStatus);
                await CheckAdjustment("WAITING_ASSIGNMENT");
            }
            return;
        }
        await RunDeadline(restored.ExpiresAt.AddHours(-12).AddSeconds(-1));
        Assert.Equal(0, await NoticeCount(reminder));
        await Task.WhenAll(RunDeadline(restored.ExpiresAt.AddHours(-12)), RunDeadline(restored.ExpiresAt.AddHours(-12)));
        await RunDeadline(restored.ExpiresAt.AddHours(-1));
        Assert.Equal(1, await NoticeCount(reminder));

        var resumeMail = new RentalEmailSender();
        async Task<RentalEmailAttempt> SendResumeEmail(long code)
        {
            await using var mailScope = factory.Services.CreateAsyncScope();
            return await new RentalPaymentEmailService(mailScope.ServiceProvider.GetRequiredService<AppDbContext>(), resumeMail,
                new EmailDeliverySettings(), new RentalEmailClock(now)).SendAsync(consultationId, proposalId, adminId,
                    new SendRentalPaymentEmail(code, Guid.NewGuid(), null), default);
        }
        if (outcome == "Resume")
            Assert.Equal("SENT", (await SendResumeEmail(restored.OrderCode)).Status);

        if (outcome.StartsWith("Resume", StringComparison.Ordinal) || outcome == "CancelExpired")
        {
            provider.Outcome = "Expired";
            await RunDeadline(restored.ExpiresAt);
            await RunDeadline(restored.ExpiresAt.AddHours(24));
            await CheckStock(0);
            if (outcome == "CancelExpired")
            {
                await Cancel(cancel);
                await CheckCancelled();
                return;
            }

            string? snapshot;
            await using (var prepareScope = factory.Services.CreateAsyncScope())
            {
                var db = prepareScope.ServiceProvider.GetRequiredService<AppDbContext>();
                snapshot = await db.DeviceProposals.Where(x => x.Id == proposalId).Select(x => x.ApprovedRentalZonesJson).SingleAsync();
                var oldPolicy = await db.Set<RentalDepositPolicyVersion>().OrderByDescending(x => x.Id).FirstAsync();
                db.Add(new RentalDepositPolicyVersion { Id = oldPolicy.Id + 1, RateBps = 7500, EffectiveAt = now, ChangeReason = "new" });
                if (outcome == "ResumeStock")
                    await db.Set<InventoryDevice>().Where(x => x.ProductId == typeId)
                        .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, InventoryDeviceStatus.Damaged));
                await db.SaveChangesAsync();
            }

            if (outcome == "ResumeStock")
            {
                var error = await Assert.ThrowsAsync<FarmMonitoring.Application.Common.ConflictException>(Resume);
                Assert.Contains(serial, error.Message);
                Assert.Contains("khả dụng 0, thiếu 1", error.Message);
            }
            else if (outcome == "ResumeError")
            {
                Assert.Null(await Resume());
                await CheckStock(0);
            }
            else
            {
                var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
                {
                    try { return await Resume(); }
                    catch (FarmMonitoring.Application.Common.ConflictException) { return null; }
                }));
                var resumed = Assert.Single(results, result => result is not null)!;
                Assert.NotEqual(restored.OrderCode, resumed.OrderCode);
                await CheckStock(0);
            }

            await using var verifyScope = factory.Services.CreateAsyncScope();
            var verify = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var after = await verify.DeviceProposals.SingleAsync(x => x.Id == proposalId);
            Assert.Equal(snapshot, after.ApprovedRentalZonesJson);
            var holds = await verify.Set<RentalStockHold>().Where(x => x.DeviceProposalId == proposalId).OrderBy(x => x.Id).ToArrayAsync();
            var orders = await verify.Set<PayOsTransaction>().Where(x => x.RentalProposalId == proposalId).OrderBy(x => x.Id).ToArrayAsync();
            Assert.Equal("EXPIRED", orders[1].Status);
            Assert.Single(holds);
            Assert.Equal(holdId, holds[0].Id);
            Assert.Equal(outcome == "ResumeStock" ? 2 : 3, orders.Length);
            if (outcome != "ResumeStock")
            {
                var newDeposit = await verify.Set<RentalDeposit>().SingleAsync(x => x.HoldId == holds[0].Id);
                Assert.Equal(3000, newDeposit.RateBps);
                Assert.Equal(66000, newDeposit.InitialPaymentVnd);
                Assert.Equal(RentalStockHoldStatus.Temporary, holds[0].Status);
                Assert.Equal(outcome == "ResumeError" ? "RECONCILIATION_REQUIRED" : "PENDING", orders[2].Status);
                Assert.Null(orders[2].RentalReminderAt);
                if (outcome == "Resume")
                {
                    var repository = verifyScope.ServiceProvider.GetRequiredService<IPayOsRepository>();
                    var newest = await repository.ListPaymentsAsync(new PaymentListQuery { PaymentType = "RENTAL_DEPOSIT", Search = consultationId.ToString(), PageSize = 1 }, default);
                    var previous = await repository.ListPaymentsAsync(new PaymentListQuery { PaymentType = "RENTAL_DEPOSIT", Search = consultationId.ToString(), PageSize = 1, Page = 2 }, default);
                    Assert.Equal(3, newest.TotalItems);
                    Assert.Equal(orders[2].OrderCode, Assert.Single(newest.Items).OrderCode);
                    Assert.Equal(orders[1].OrderCode, Assert.Single(previous.Items).OrderCode);
                    Assert.Equal("EXPIRED", previous.Items[0].Status);
                    await Assert.ThrowsAsync<ConflictException>(() => SendResumeEmail(orders[1].OrderCode));
                    Assert.Equal("SENT", (await SendResumeEmail(orders[2].OrderCode)).Status);
                    Assert.Collection(resumeMail.Messages,
                        email => Assert.Contains(restored.CheckoutUrl, email.Body),
                        email => Assert.Contains(orders[2].CheckoutUrl, email.Body));
                    var emailOverview = await new RentalPaymentEmailService(verify, resumeMail, new EmailDeliverySettings(),
                        new RentalEmailClock(now)).GetAsync(consultationId, proposalId, default);
                    Assert.Equal(1, emailOverview.SuccessCount);
                    Assert.Equal(new[] { orders[2].OrderCode, orders[1].OrderCode }, emailOverview.History.Select(x => x.OrderCode));
                }
                Assert.Equal(TimeSpan.FromHours(48), orders[2].ExpiresAt - orders[2].CreatedAt);
            }
            else Assert.Equal(ProposalStatus.WAITING_CUSTOMER_RESPONSE, after.Status);
            return;
        }

        if (outcome.StartsWith("Cancel", StringComparison.Ordinal))
        {
            provider.Outcome = outcome == "CancelPaid" ? "Paid" : outcome == "CancelUnknown" ? "Unknown" : "Pending";
            provider.PaidAt = callback.TransactionDateTime;
            if (outcome == "CancelActive")
            {
                await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => Cancel(cancel with { CustomerDeclined = false }));
                await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => Cancel(cancel with { Reason = " " }));
                await Cancel(cancel);
                await CheckCancelled();
                Assert.Equal(1, provider.Cancellations);
                return;
            }
            provider.AfterCancel = outcome == "CancelRace" ? async () =>
            {
                await using var webhookScope = factory.Services.CreateAsyncScope();
                await webhookScope.ServiceProvider.GetRequiredService<IPayOsRepository>()
                    .ApplyVerifiedAsync(callback, now.AddMinutes(3), default);
            } : null;
            await Assert.ThrowsAsync<FarmMonitoring.Application.Common.ConflictException>(() => Cancel(cancel));
            await CheckStock(0);
            await using var cancelScope = factory.Services.CreateAsyncScope();
            var cancelDb = cancelScope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(ConsultationStatus.IN_PROGRESS, await cancelDb.Consultations.Where(x => x.Id == consultationId).Select(x => x.Status).SingleAsync());
            Assert.Equal(outcome == "CancelUnknown" ? RentalStockHoldStatus.Temporary : RentalStockHoldStatus.Confirmed,
                await cancelDb.Set<RentalStockHold>().Where(x => x.Id == holdId).Select(x => x.Status).SingleAsync());
            return;
        }

        provider.Outcome = outcome == "PaidOnly" ? "Paid" : outcome;
        provider.PaidAt = callback.TransactionDateTime;
        if (outcome == "PaidOnly")
        {
            await RunDeadline(restored.ExpiresAt);
            await CheckStock(0);
            await using var paidScope = factory.Services.CreateAsyncScope();
            var db = paidScope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(RentalStockHoldStatus.Confirmed, await db.Set<RentalStockHold>().Where(x => x.Id == holdId).Select(x => x.Status).SingleAsync());
            Assert.Equal(ProposalStatus.DEPOSIT_CONFIRMED, await db.DeviceProposals.Where(x => x.Id == proposalId).Select(x => x.Status).SingleAsync());
            await RunDeadline(restored.ExpiresAt.AddMinutes(1));
            Assert.Equal(0, await NoticeCount(released));
            Assert.Equal(1, await NoticeCount(reminder));
            return;
        }
        if (outcome != "Paid")
        {
            await RunDeadline(restored.ExpiresAt);
            var releaseExpected = outcome is "Expired" or "Pending";
            await CheckStock(0);
            await RunDeadline(restored.ExpiresAt.AddMinutes(1));
            Assert.Equal(releaseExpected ? 1 : 0, await NoticeCount(released));
            Assert.Equal(outcome == "Pending" ? 1 : 0, provider.Cancellations);
            await using var finalScope = factory.Services.CreateAsyncScope();
            var db = finalScope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(OnlineReportStatus.Approved, await db.Set<OnlineConsultationReport>().Where(x => x.Id == reportId).Select(x => x.Status).SingleAsync());
            Assert.Equal(ConsultationStatus.IN_PROGRESS, await db.Consultations.Where(x => x.Id == consultationId).Select(x => x.Status).SingleAsync());
            var proposal = await db.DeviceProposals.SingleAsync(x => x.Id == proposalId);
            Assert.Equal("[]", proposal.ApprovedRentalZonesJson);
            Assert.Equal(66000, await db.Set<RentalDeposit>().Where(x => x.HoldId == holdId).Select(x => x.InitialPaymentVnd).SingleAsync());
            Assert.Equal(releaseExpected ? ProposalStatus.WAITING_CUSTOMER_RESPONSE : ProposalStatus.WAITING_DEPOSIT, proposal.Status);
            Assert.Equal(releaseExpected ? "EXPIRED" : "RECONCILIATION_REQUIRED", await db.Set<PayOsTransaction>()
                .Where(x => x.OrderCode == orderCode).Select(x => x.Status).SingleAsync());
            if (releaseExpected)
            {
                await finalScope.ServiceProvider.GetRequiredService<IPayOsRepository>()
                    .ApplyVerifiedAsync(callback, restored.ExpiresAt.AddMinutes(2), default);
                Assert.Equal("RECONCILIATION_REQUIRED", await db.Set<PayOsTransaction>()
                    .Where(x => x.OrderCode == orderCode).Select(x => x.Status).SingleAsync());
                await CheckStock(0);
            }
            return;
        }

        await using var scopeA = factory.Services.CreateAsyncScope();
        await using var scopeB = factory.Services.CreateAsyncScope();
        var repoA = scopeA.ServiceProvider.GetRequiredService<IPayOsRepository>();
        var repoB = scopeB.ServiceProvider.GetRequiredService<IPayOsRepository>();
        await using var reconcileScope = factory.Services.CreateAsyncScope();
        var reconcileService = new PayOsService(reconcileScope.ServiceProvider.GetRequiredService<IPayOsRepository>(),
            provider, new Actor(adminId), new RentalEmailClock(now.AddMinutes(3)));
        var manual = reconcileService.ReconcileAsync(orderCode, adminId, default);
        var worker = RunDeadline(restored.ExpiresAt);
        Assert.All(await Task.WhenAll(repoA.ApplyVerifiedAsync(callback, now.AddMinutes(3), default),
            repoB.ApplyVerifiedAsync(callback, now.AddMinutes(4), default)), Assert.True);

        Assert.Equal("SUCCEEDED", (await manual).Status);
        await worker;
        Assert.Equal(0, await NoticeCount(released));
        await CheckStock(0);
        await using (var duplicateScope = factory.Services.CreateAsyncScope())
            Assert.True(await duplicateScope.ServiceProvider.GetRequiredService<IPayOsRepository>()
                .ApplyVerifiedAsync(callback, now.AddMinutes(5), default));
        await CheckStock(0);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(ProposalStatus.DEPOSIT_CONFIRMED, await db.DeviceProposals.Where(x => x.Id == proposalId).Select(x => x.Status).SingleAsync());
            Assert.Equal(RentalStockHoldStatus.Confirmed, await db.Set<RentalStockHold>().Where(x => x.Id == holdId).Select(x => x.Status).SingleAsync());
            Assert.Equal("SUCCEEDED", await db.Set<PayOsTransaction>().Where(x => x.OrderCode == orderCode).Select(x => x.Status).SingleAsync());
            var notification = await db.Notifications.SingleAsync(x => x.UserId == adminId && x.Channel == NotificationChannel.WEB &&
                x.Subject == "Khách hàng đã đặt cọc thuê thiết bị" && x.Message.StartsWith("Yêu cầu tư vấn #" + consultationId + ":"));
            Assert.Contains(await db.Consultations.Where(x => x.Id == consultationId).Select(x => x.CustomerName).SingleAsync(), notification.Message);
            Assert.Contains("VNĐ lúc", notification.Message);
            var list = await scope.ServiceProvider.GetRequiredService<IPayOsRepository>()
                .ListPaymentsAsync(new PaymentListQuery { OrderCode = orderCode }, default);
            Assert.Equal("SUCCEEDED", Assert.Single(list.Items).Status);
            var leads = await scope.ServiceProvider.GetRequiredService<IConsultationRepository>()
                .ListAsync(0, true, new ConsultationQuery { Payment = "DEPOSIT_PAID", PageSize = 100 }, default);
            Assert.Equal("SUCCEEDED", Assert.Single(leads.Items, x => x.Id == consultationId).RentalPaymentStatus);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            adminId = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
            var secondConsultationId = await db.DeviceProposals.Where(x => x.Id == proposalId).Select(x => x.ConsultationId).SingleAsync();
            var secondProposal = new DeviceProposal { ConsultationId = secondConsultationId, SurveyId = await db.DeviceProposals.Where(x => x.Id == proposalId).Select(x => x.SurveyId).SingleAsync(),
                Revision = 2, CreatedByUserId = adminId, CreatedAt = now, Status = ProposalStatus.WAITING_DEPOSIT, ApprovedRentalZonesJson = "[]" };
            db.Add(secondProposal);
            await db.SaveChangesAsync();
            var secondHold = new RentalStockHold { DeviceProposalId = secondProposal.Id, Status = RentalStockHoldStatus.Temporary, CreatedAt = now };
            db.Add(secondHold);
            await db.SaveChangesAsync();
            var policyId = await db.Set<RentalDepositPolicyVersion>().Where(x => x.Id == 1).Select(x => x.Id).SingleAsync();
            db.Add(new RentalDeposit { HoldId = secondHold.Id, PolicyVersionId = policyId, RateBps = 3000, RentalVnd = 100000,
                CropFlexFeeVnd = 0, DepositVnd = 30000, InitialPaymentVnd = 30000, RemainingVnd = 70000, CreatedAt = now });
            var badOrder = now.ToUnixTimeMilliseconds() * 1000 + Random.Shared.Next(1000);
            db.Add(new PayOsTransaction { OrderCode = badOrder, PaymentType = "RENTAL_DEPOSIT", RentalProposalId = secondProposal.Id,
                RentalStockHoldId = secondHold.Id, AmountVnd = 30000, PaymentLinkId = "bad-link", CreatedBy = adminId,
                CreatedAt = now.AddMinutes(-1), ExpiresAt = now.AddHours(48), Status = "PENDING" });
            await db.SaveChangesAsync();
            var repo = scope.ServiceProvider.GetRequiredService<IPayOsRepository>();
            await repo.ApplyVerifiedAsync(callback with { OrderCode = badOrder, PaymentLinkId = "bad-link", Amount = 30001 }, now.AddMinutes(3), default);
            Assert.Equal(ProposalStatus.WAITING_DEPOSIT, await db.DeviceProposals.Where(x => x.Id == secondProposal.Id).Select(x => x.Status).SingleAsync());
            Assert.Equal(RentalStockHoldStatus.Temporary, await db.Set<RentalStockHold>().Where(x => x.Id == secondHold.Id).Select(x => x.Status).SingleAsync());
            Assert.Equal("RECONCILIATION_REQUIRED", await db.Set<PayOsTransaction>().Where(x => x.OrderCode == badOrder).Select(x => x.Status).SingleAsync());
        }
    }

    internal sealed record Actor(int? UserId) : ICurrentUser;

    private sealed class DepositProvider : IPayOsClient
    {
        public bool IsConfigured => true;
        public string LinkId { get; } = Guid.NewGuid().ToString("N");
        public string Url => $"https://payos.invalid/{LinkId}";
        public string Outcome { get; set; } = "Pending";
        public string PaidAt { get; set; } = "";
        public int Cancellations { get; private set; }
        public Func<Task>? AfterCancel { get; set; }
        public bool FailNew { get; init; }
        public async Task CancelPaymentLinkAsync(long orderCode, CancellationToken ct)
        {
            Assert.Equal(OrderCode, orderCode);
            Cancellations++;
            Outcome = "Cancelled";
            if (AfterCancel is not null) await AfterCancel();
        }

        public int Creates { get; private set; }
        public long OrderCode { get; private set; }

        public Task<PayOsLinkResult> CreatePaymentLinkAsync(long orderCode, long amountVnd, string description,
            string publicStatusToken, DateTimeOffset expiresAt, CancellationToken ct)
        {
            Assert.Equal(66000, amountVnd);
            Creates++;
            if (Creates == 2) OrderCode = orderCode;
            if (Creates > 2 && !FailNew)
                return Task.FromResult(new PayOsLinkResult(LinkId + "-new", Url + "/new", "", expiresAt));
            throw new TimeoutException();
        }

        public Task<PayOsProviderStatus> GetPaymentStatusAsync(long orderCode, CancellationToken ct) =>
            Task.FromResult(orderCode == OrderCode
                ? Outcome == "Timeout" ? throw new TimeoutException() :
                    new PayOsProviderStatus(Outcome == "WrongAmount" ? "Expired" : Outcome, Outcome == "Paid" ? 66000 : 0,
                        LinkId, "", PaidAt, orderCode, Outcome == "WrongAmount" ? 66001 : 66000, Url)
                : new PayOsProviderStatus("Failed", 0, "", "", "", orderCode, 66000));

        public Task<PayOsVerifiedWebhook> VerifyWebhookAsync(string rawJson, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task Rental_migrations_upgrade_schema74_and_preserve_history()
    {
        await using var historical = new ApiFactory { InitialMigration = "20261130045817_ApprovedSurveyRentalProposals" };
        await historical.InitializeAsync();
        await using var scope = historical.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await MigrationCheckpoint.AssertAppliedAsync(db, 74);
        var historicalUsers = await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Email).ToArrayAsync();
        await db.GetService<IMigrator>().MigrateAsync("20261130080305_RentalDepositReminder");
        await MigrationCheckpoint.AssertAppliedAsync(db, 78);
        Assert.Equal(historicalUsers, await db.Users.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Email).ToArrayAsync());
        var users = await db.Users.CountAsync();
        var actor = await db.Users.Where(x => x.Email == "admin@example.com").Select(x => x.Id).SingleAsync();
        var now = DateTimeOffset.UtcNow;
        var siteVisit = new SiteVisitProposal
        {
            Consultation = new Consultation { CustomerName = "Existing customer", Phone = "0901234567",
                FarmLocation = "Test", ServiceNeed = "Site visit", Content = "Migration fixture", CreatedAt = now },
            Revision = 1, CreatedAt = now, CreatedBy = actor, AmountVnd = 165000, ProposedAt = now.AddDays(1)
        };
        var existing = new PayOsTransaction { Proposal = siteVisit, OrderCode = 912345, AmountVnd = 165000,
            CheckoutUrl = "https://payos.invalid/existing", CreatedAt = now, ExpiresAt = now.AddHours(24),
            CreatedBy = actor, Status = "PENDING" };
        db.Add(siteVisit);
        await db.SaveChangesAsync();
        existing.Id = await db.Database.SqlQuery<long>($"""
            INSERT INTO payos_transactions ("OrderCode", "ProposalId", "AmountVnd", "CheckoutUrl", "CreatedAt", "ExpiresAt", "CreatedBy", "Status", "PaymentType")
            VALUES ({existing.OrderCode}, {siteVisit.Id}, {existing.AmountVnd}, {existing.CheckoutUrl}, {existing.CreatedAt},
                    {existing.ExpiresAt}, {existing.CreatedBy}, {existing.Status}, 'SITE_VISIT')
            RETURNING "Id" AS "Value"
            """).AsAsyncEnumerable().FirstAsync();
        var payments = await db.Set<PayOsTransaction>().CountAsync();
        await db.GetService<IMigrator>().MigrateAsync("20261130090151_RentalPaymentEmailHistory");
        await MigrationCheckpoint.AssertAppliedAsync(db, 79);
        await db.GetService<IMigrator>().MigrateAsync("20261130092312_RentalAdjustments");
        await MigrationCheckpoint.AssertAppliedAsync(db, 80);
        Assert.Equal(0, await db.Set<RentalAdjustment>().CountAsync());
        Assert.Equal(users, await db.Users.CountAsync());
        Assert.Equal(payments, await db.Set<PayOsTransaction>().CountAsync());
        Assert.Equal(existing.Id, await db.Database.SqlQuery<long>($"""
            SELECT "Id" AS "Value" FROM payos_transactions
            WHERE "OrderCode" = {existing.OrderCode} AND "ProposalId" = {siteVisit.Id}
            """).SingleAsync());
        await db.GetService<IMigrator>().MigrateAsync();
        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
        var preserved = await db.Set<PayOsTransaction>().AsNoTracking().SingleAsync(x => x.Id == existing.Id);
        Assert.Equal(existing.CheckoutUrl, preserved.CheckoutUrl);
        Assert.Equal(existing.AmountVnd, preserved.AmountVnd);
        Assert.Equal(existing.Status, preserved.Status);
        Assert.Equal("SITE_VISIT", preserved.PaymentType);
        Assert.Equal(0, await db.Set<RentalPaymentEmail>().CountAsync());
    }

    private static async Task<ConsultationSummary> FindConsultationSummaryAsync(IConsultationRepository repository, int consultationId)
    {
        const int pageSize = 100;
        for (var pageNumber = 1; ; pageNumber++)
        {
            var page = await repository.ListAsync(0, true, new ConsultationQuery { Page = pageNumber, PageSize = pageSize }, default);
            var summary = page.Items.SingleOrDefault(item => item.Id == consultationId);
            if (summary is not null)
                return summary;
            Assert.True(pageNumber * pageSize < page.TotalItems, $"Consultation #{consultationId} was absent from all admin list pages.");
        }
    }

    private async Task CheckRentalEmailAsync(int consultationId, int proposalId, int adminId, PayOsCheckout checkout, DateTimeOffset now)
    {
        var sender = new RentalEmailSender();
        var clock = new RentalEmailClock(now);
        async Task<RentalEmailAttempt> Send(SendRentalPaymentEmail request)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            return await new RentalPaymentEmailService(scope.ServiceProvider.GetRequiredService<AppDbContext>(), sender,
                new EmailDeliverySettings(), clock).SendAsync(consultationId, proposalId, adminId, request, default);
        }

        var request = new SendRentalPaymentEmail(checkout.OrderCode, Guid.NewGuid(), null);
        sender.Configured = false;
        await Assert.ThrowsAsync<ConflictException>(() => Send(request));
        sender.Configured = true;
        await Assert.ThrowsAsync<ConflictException>(() => Send(request with { OrderCode = checkout.OrderCode - 1 }));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sender.Deliver = async () => { entered.SetResult(); await gate.Task; };
        var pending = Send(request);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(8));
        try
        {
            var same = await Send(request);
            Assert.Equal("SENDING", same.Status);
            await Assert.ThrowsAsync<ConflictException>(() => Send(request with { RequestId = Guid.NewGuid() }));
        }
        finally { gate.TrySetResult(); }
        var sent = await pending;
        Assert.Equal("SENT", sent.Status);
        Assert.NotNull(sent.SentAt);
        Assert.Equal("deposit-prospect@example.test", sent.Recipient);
        Assert.False(string.IsNullOrWhiteSpace(sent.AdminName));
        Assert.Equal(sent.Id, (await Send(request)).Id);
        var message = Assert.Single(sender.Messages);
        Assert.Equal(sent.Recipient, message.Recipient);
        Assert.Contains(checkout.CheckoutUrl, message.Body);
        Assert.Contains("Giá/tháng", message.HtmlBody);
        Assert.Contains("Thanh toán đặt cọc", message.HtmlBody);
        foreach (var fragment in new[] { "165.000 VNĐ", "30%", "49.500 VNĐ", "16.500 VNĐ", "66.000 VNĐ", "115.500 VNĐ", "giờ Việt Nam" })
            Assert.Contains(fragment, message.Body);

        sender.Deliver = () => throw new SmtpException(SmtpStatusCode.MailboxUnavailable, "secret-transport-detail");
        var failed = await Send(request with { RequestId = Guid.NewGuid(), ExpectedLastAttemptId = sent.Id });
        Assert.Equal("FAILED", failed.Status);
        Assert.DoesNotContain("secret-transport-detail", failed.Error);
        sender.Deliver = () => Task.CompletedTask;
        var afterFailure = await Send(request with { RequestId = Guid.NewGuid(), ExpectedLastAttemptId = failed.Id });
        Assert.Equal("SENT", afterFailure.Status);
        sender.Deliver = () => throw new TimeoutException("secret-timeout");
        var unknown = await Send(request with { RequestId = Guid.NewGuid(), ExpectedLastAttemptId = afterFailure.Id });
        Assert.Equal("UNKNOWN", unknown.Status);
        var retry = request with { RequestId = Guid.NewGuid(), ExpectedLastAttemptId = unknown.Id };
        await Assert.ThrowsAsync<ConflictException>(() => Send(retry));
        sender.Deliver = () => Task.CompletedTask;
        var repeated = await Send(retry with { ConfirmUncertain = true });
        Assert.Equal("SENT", repeated.Status);
        Assert.All(sender.Messages, email => Assert.Equal(message.Body, email.Body));

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var service = new RentalPaymentEmailService(db, sender, new EmailDeliverySettings(), clock);
        var overview = await service.GetAsync(consultationId, proposalId, default);
        Assert.Equal(3, overview.SuccessCount);
        Assert.Equal(5, overview.History.Count);
        Assert.Equal(adminId, await db.Set<RentalPaymentEmail>().Where(x => x.Id == sent.Id).Select(x => x.AdminId).SingleAsync());
        Assert.False(await db.Users.AnyAsync(x => x.Email == sent.Recipient));
        var order = await db.Set<PayOsTransaction>().SingleAsync(x => x.OrderCode == checkout.OrderCode);
        Assert.Equal("PENDING", order.Status);
        Assert.Equal(checkout.CheckoutUrl, order.CheckoutUrl);
        Assert.Equal(checkout.ExpiresAt, order.ExpiresAt);
        Assert.Equal(RentalStockHoldStatus.Temporary, await db.Set<RentalStockHold>()
            .Where(x => x.Id == order.RentalStockHoldId).Select(x => x.Status).SingleAsync());
        var orderRows = db.Set<PayOsTransaction>().Where(x => x.Id == order.Id);
        foreach (var status in new[] { "CREATING", "RECONCILIATION_REQUIRED", "SUCCEEDED", "CANCELLED" })
        {
            await orderRows.ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, status));
            Assert.False((await service.GetAsync(consultationId, proposalId, default)).CanSend);
            await Assert.ThrowsAsync<ConflictException>(() => Send(request with { RequestId = Guid.NewGuid(), ExpectedLastAttemptId = repeated.Id }));
        }
        await orderRows.ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "PENDING"));
        var leads = db.Consultations.Where(x => x.Id == consultationId);
        foreach (var address in new string?[] { null, "invalid-email" })
        {
            await leads.ExecuteUpdateAsync(set => set.SetProperty(x => x.Email, address));
            Assert.False((await service.GetAsync(consultationId, proposalId, default)).CanSend);
            await Assert.ThrowsAsync<ConflictException>(() => Send(request with { RequestId = Guid.NewGuid(), ExpectedLastAttemptId = repeated.Id }));
        }
        await leads.ExecuteUpdateAsync(set => set.SetProperty(x => x.Email, sent.Recipient));
        clock.Now = checkout.ExpiresAt;
        Assert.False((await service.GetAsync(consultationId, proposalId, default)).CanSend);
        await Assert.ThrowsAsync<ConflictException>(() => Send(request with { RequestId = Guid.NewGuid(), ExpectedLastAttemptId = repeated.Id }));
    }

    private sealed class RentalEmailClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public Action? OnRead { get; set; }
        public override DateTimeOffset GetUtcNow()
        {
            OnRead?.Invoke();
            return Now;
        }
    }

    private sealed class RentalEmailSender : IEmailSender
    {
        public bool Configured { get; set; } = true;
        public bool IsConfigured => Configured;
        public List<EmailMessage> Messages { get; } = [];
        public Func<Task> Deliver { get; set; } = () => Task.CompletedTask;
        public Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            Messages.Add(message);
            return Deliver().WaitAsync(ct);
        }
    }

    private async Task CheckAdjustmentDraftAsync(int consultationId, int reportId, int typeId, int adminId, PayOsCheckout previousCheckout, string outcome)
    {
        using var admin = await Login("admin@example.com");
        using var engineer = await Login("engineer@example.com");
        var otherEmail = $"adjust-other-{Guid.NewGuid():N}@example.test";
        using var create = await factory.CreateFixtureUserAsync(admin, new { email = otherEmail, fullName = otherEmail,
            password = "Test-password-123!", roles = new[] { "FarmEngineer" } });
        Assert.True(create.IsSuccessStatusCode);
        using var other = await Login(otherEmail);
        var path = $"/api/consultations/{consultationId}";
        var candidates = (await admin.GetFromJsonAsync<JsonElement>(path + "/assignment-candidates")).GetProperty("data");
        var original = candidates[0];
        Assert.True(original.GetProperty("originalSurveyEngineer").GetBoolean());
        var originalId = original.GetProperty("id").GetInt32();
        var otherId = Assert.Single(candidates.EnumerateArray(), item => item.GetProperty("fullName").GetString() == otherEmail).GetProperty("id").GetInt32();
        async Task Assign(int id, int? previous)
        {
            using var response = await admin.PostAsJsonAsync(path + "/assign", new { engineerId = id, expectedEngineerId = previous });
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        }

        async Task<int> Start(HttpClient client) =>
            (await client.GetFromJsonAsync<JsonElement>(path)).GetProperty("data").GetProperty("assignment").GetProperty("id").GetInt32();

        var probeId = 0;
        async Task<int> Workload()
        {
            var data = (await admin.GetFromJsonAsync<JsonElement>($"/api/consultations/{probeId}/assignment-candidates")).GetProperty("data");
            return Assert.Single(data.EnumerateArray(), item => item.GetProperty("id").GetInt32() == originalId)
                .GetProperty("openCount").GetInt32();
        }

        await using (var workload = factory.Services.CreateAsyncScope())
        {
            var db = workload.ServiceProvider.GetRequiredService<AppDbContext>();
            var assigned = Enumerable.Range(0, 10).Select(i => new Consultation { CustomerName = "Workload",
                Phone = "0901234567", FarmLocation = "Test", ServiceNeed = "Consultation", Content = $"Workload {i}",
                EngineerId = otherId, Status = ConsultationStatus.IN_PROGRESS, CreatedAt = DateTimeOffset.UtcNow }).ToArray();
            db.AddRange(assigned);
            await db.SaveChangesAsync();
            using var full = await admin.PostAsJsonAsync(path + "/assign", new { engineerId = otherId, expectedEngineerId = originalId });
            Assert.Equal(HttpStatusCode.Conflict, full.StatusCode);
            probeId = assigned[1].Id;
            assigned[0].Status = ConsultationStatus.COMPLETED;
            await db.SaveChangesAsync();
            var users = db.Users.Where(x => x.Id == otherId);
            await users.ExecuteUpdateAsync(update => update.SetProperty(x => x.IsActive, false));
            using var inactive = await admin.PostAsJsonAsync(path + "/assign", new { engineerId = otherId, expectedEngineerId = originalId });
            Assert.False(inactive.IsSuccessStatusCode);
            await users.ExecuteUpdateAsync(update => update.SetProperty(x => x.IsActive, true));
        }

        await Assign(otherId, originalId);
        var declined = await Start(other);
        using var noReason = await other.PostAsJsonAsync(path + "/assignment-response", new { assignmentId = declined, accept = false });
        Assert.False(noReason.IsSuccessStatusCode);
        using var decline = await other.PostAsJsonAsync(path + "/assignment-response", new { assignmentId = declined, accept = false, reason = "Bận công tác" });
        Assert.True(decline.IsSuccessStatusCode, await decline.Content.ReadAsStringAsync());
        using var rejected = await admin.PostAsJsonAsync(path + "/assign", new { engineerId = otherId });
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);

        await Assign(originalId, null);
        var expired = await Start(engineer);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Set<ConsultationHistory>().Where(x => x.Id == expired)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.CreatedAt, DateTimeOffset.UtcNow.AddHours(-6)));
            await scope.ServiceProvider.GetRequiredService<IConsultationRepository>().ExpireAssignmentsAsync(default);
        }
        using var tooLate = await engineer.PostAsJsonAsync(path + "/assignment-response", new { assignmentId = expired, accept = true });
        Assert.False(tooLate.IsSuccessStatusCode);
        await Assign(originalId, null);
        var baselineWorkload = original.GetProperty("openCount").GetInt32();
        Assert.Equal(baselineWorkload + 1, await Workload());
        var accepted = await Start(engineer);
        var acceptance = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            engineer.PostAsJsonAsync(path + "/assignment-response", new { assignmentId = accepted, accept = true })));
        Assert.Single(acceptance, response => response.IsSuccessStatusCode);

        await using var verify = factory.Services.CreateAsyncScope();
        var context = verify.ServiceProvider.GetRequiredService<AppDbContext>();
        var reports = await context.Set<OnlineConsultationReport>().Where(x => x.ConsultationId == consultationId)
            .OrderBy(x => x.Revision).ToArrayAsync();
        Assert.Equal(2, reports.Length);
        Assert.Equal(reportId, reports[0].Id);
        Assert.Equal(OnlineReportStatus.Approved, reports[0].Status);
        Assert.Equal(OnlineReportStatus.Draft, reports[1].Status);
        Assert.Equal(originalId, reports[1].EngineerId);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var source = JsonSerializer.Deserialize<OnlineReportContent>(reports[0].ContentJson, options)!;
        var draft = JsonSerializer.Deserialize<OnlineReportContent>(reports[1].ContentJson, options)!;
        Assert.Equal(1, draft.DraftStep);
        using var cropFlex = await engineer.GetAsync(path + "/crop-flex-policy");
        Assert.True(cropFlex.IsSuccessStatusCode, await cropFlex.Content.ReadAsStringAsync());
        Assert.Equal(source.Zones.Select(x => x.Key), draft.Zones.Select(x => x.Key));
        Assert.Equal(source.Images!.Single().DataBase64, draft.Images!.Single().DataBase64);
        Assert.Equal(JsonSerializer.Serialize(source.Boundary), JsonSerializer.Serialize(draft.Boundary));
        var save = new SaveOnlineReport(reports[1].Version, draft, 0);
        using var forbidden = await other.PutAsJsonAsync(path + "/online-report/draft", save);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var tampered = await engineer.PutAsJsonAsync(path + "/online-report/draft", save with { Content = draft with { FarmName = "Thay dữ liệu nguồn" } });
        Assert.Equal(HttpStatusCode.Conflict, tampered.StatusCode);
        using var removedZone = await engineer.PutAsJsonAsync(path + "/online-report/draft", save with { Content = draft with { Zones = [] } });
        Assert.Equal(HttpStatusCode.Conflict, removedZone.StatusCode);
        var product = new PublicContent { InventoryDeviceTypeId = typeId, Kind = PublicContentKind.DEVICE,
            Title = "Adjustment fixture device", Published = true, Available = true, AllowRental = true,
            EstimatedMonthlyRentVnd = 25000 };
        context.Add(product);
        await context.SaveChangesAsync();
        var item = new OnlineReportDeviceRecommendation(product.Id, 1, null, MonthlyRentVnd: 1);
        var excess = draft with { Zones = draft.Zones.Select(zone => zone with { DeviceRecommendations = [item] }).ToArray() };
        using var insufficient = await engineer.PutAsJsonAsync(path + "/online-report/draft", save with { Content = excess });
        Assert.Equal(HttpStatusCode.Conflict, insufficient.StatusCode);
        var invalidMonths = draft with { Zones = [draft.Zones[0] with { RentalMonths = 13 }, draft.Zones[1]] };
        using var invalid = await engineer.PutAsJsonAsync(path + "/online-report/draft", save with { Content = invalidMonths });
        Assert.False(invalid.IsSuccessStatusCode);
        var edited = draft with { Zones = [draft.Zones[0] with { RentalMonths = 7, DeviceRecommendations = [item] }, draft.Zones[1]] };
        using var saved = await engineer.PutAsJsonAsync(path + "/online-report/draft", save with { Content = edited });
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());
        using var newSession = await Login("engineer@example.com");
        var refreshed = (await newSession.GetFromJsonAsync<JsonElement>(path + "/online-report")).GetProperty("data")[0];
        Assert.Equal(25000m, refreshed.GetProperty("content").GetProperty("zones")[0].GetProperty("deviceRecommendations")[0].GetProperty("monthlyRentVnd").GetDecimal());
        Assert.Equal(7, refreshed.GetProperty("content").GetProperty("zones")[0].GetProperty("rentalMonths").GetInt32());
        using var submit = await engineer.PostAsJsonAsync(path + "/online-report/submit", new { expectedVersion = reports[1].Version + 1, expectedProcessingVersion = 0 });
        Assert.Equal(HttpStatusCode.Conflict, submit.StatusCode);
        Assert.Equal(1, await context.DeviceProposals.CountAsync(x => x.ConsultationId == consultationId));
        Assert.Equal(1, await context.FarmSurveys.CountAsync(x => x.ConsultationId == consultationId));
        await CheckAdjustmentReviewAsync(context, admin, engineer, consultationId, typeId, adminId, previousCheckout,
            product, edited, refreshed.GetProperty("version").GetInt32(), outcome, Workload, baselineWorkload);
    }

    private async Task CheckAdjustmentReviewAsync(AppDbContext db, HttpClient admin, HttpClient engineer, int id, int typeId,
        int adminId, PayOsCheckout previous, PublicContent product, OnlineReportContent draft, int version, string outcome, Func<Task<int>> workload, int baselineWorkload)
    {
        var basePath = $"/api/consultations/{id}";
        var path = basePath + "/online-report";
        var extra = new InventoryDevice { ProductId = typeId, DeviceCode = Guid.NewGuid().ToString("N"), Status = InventoryDeviceStatus.Available };
        db.Add(new StockImport { ActorId = adminId, CreatedAt = DateTimeOffset.UtcNow, Devices = [extra] });
        await db.SaveChangesAsync();
        var cropFlex = (await engineer.GetFromJsonAsync<JsonElement>(basePath + "/crop-flex-policy")).GetProperty("data");
        var policyVersion = cropFlex.GetProperty("policyVersionId").GetInt32();

        async Task<int> Confirm(int v, decimal price, int priceVersion)
        {
            var item = new OnlineReportDeviceRecommendation(product.Id, 1, null, PriceRevision: priceVersion, MonthlyRentVnd: price);
            var content = draft with { Zones = [draft.Zones[0] with { DeviceRecommendations = [item], CropFlex = new("STANDARD", policyVersion) },
                draft.Zones[1] with { DeviceRecommendations = [item] }] };
            using var response = await engineer.PutAsJsonAsync(path + "/draft", new SaveOnlineReport(v, content, 0, true));
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("version").GetInt32();
        }

        product.EstimatedMonthlyRentVnd = 30000;
        product.Revision++;
        await db.SaveChangesAsync();
        version = await Confirm(version, 30000, product.Revision);
        product.EstimatedMonthlyRentVnd = 31000;
        product.Revision++;
        await db.SaveChangesAsync();
        using var stale = await engineer.PostAsJsonAsync(path + "/submit", new OnlineReportVersion(version, 0));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        version = await Confirm(version, 31000, product.Revision);
        async Task<int> Submit(int v)
        {
            using var response = await engineer.PostAsJsonAsync(path + "/submit", new OnlineReportVersion(v, 0));
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("version").GetInt32();
        }

        if (outcome == "AdjustDraftAgain")
        {
            const string policyPath = "/api/admin/crop-flex-policies/current";
            var currentPolicy = (await admin.GetFromJsonAsync<JsonElement>(policyPath))
                .GetProperty("data").Deserialize<CropFlexPolicy>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            var packages = currentPolicy.Packages;
            using var changed = await admin.PutAsJsonAsync(policyPath, new UpdateCropFlexPolicy(currentPolicy.Id,
                packages.Basic, packages.Standard with { PackageRateBps = packages.Standard.PackageRateBps + 1 },
                packages.Premium, "B06.7 isolated policy change"));
            Assert.True(changed.IsSuccessStatusCode, await changed.Content.ReadAsStringAsync());
            policyVersion = (await changed.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("data").GetProperty("id").GetInt32();
            Assert.NotEqual(currentPolicy.Id, policyVersion);

            using var stalePolicy = await engineer.PostAsJsonAsync(path + "/submit", new OnlineReportVersion(version, 0));
            Assert.Equal(HttpStatusCode.Conflict, stalePolicy.StatusCode);
            Assert.Equal(1, await db.DeviceProposals.CountAsync(x => x.ConsultationId == id));
            version = await Confirm(version, 31000, product.Revision);
        }

        Assert.Equal(baselineWorkload + 1, await workload());
        var firstPending = await Submit(version);
        Assert.Equal(baselineWorkload + 1, await workload());
        Assert.Equal(1, await db.DeviceProposals.CountAsync(x => x.ConsultationId == id));
        using var returned = await admin.PostAsJsonAsync(path + "/review", new ReviewOnlineReport(firstPending, false, "Kiểm tra lại", ExpectedProcessingVersion: 0));
        Assert.True(returned.IsSuccessStatusCode, await returned.Content.ReadAsStringAsync());
        Assert.Equal(baselineWorkload + 1, await workload());
        var returnedVersion = (await returned.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("version").GetInt32();
        version = await Confirm(returnedVersion, 31000, product.Revision);
        var pendingVersion = await Submit(version);
        var expectedPolicy = (await admin.GetFromJsonAsync<JsonElement>("/api/admin/rental-deposit-policies/current")).GetProperty("data");
        var policyId = expectedPolicy.GetProperty("id").GetInt32();
        var rate = expectedPolicy.GetProperty("rateBps").GetInt32();
        var approval = new ReviewOnlineReport(pendingVersion, true, null, policyId, 0);
        using var policyMismatch = await admin.PostAsJsonAsync(path + "/review", approval with { ExpectedDepositPolicyVersionId = policyId + 100 });
        Assert.Equal(HttpStatusCode.Conflict, policyMismatch.StatusCode);
        extra.Status = InventoryDeviceStatus.Damaged;
        await db.SaveChangesAsync();
        using var shortage = await admin.PostAsJsonAsync(path + "/review", approval);
        Assert.Equal(HttpStatusCode.Conflict, shortage.StatusCode);
        Assert.Contains("thiếu 1", await shortage.Content.ReadAsStringAsync());
        Assert.Equal(1, await db.DeviceProposals.CountAsync(x => x.ConsultationId == id));
        Assert.Equal(OnlineReportStatus.Pending, await db.Set<OnlineConsultationReport>().Where(x => x.ConsultationId == id)
            .OrderByDescending(x => x.Revision).Select(x => x.Status).FirstAsync());
        extra.Status = InventoryDeviceStatus.Available;
        product.EstimatedMonthlyRentVnd = 90000;
        product.Revision++;
        await db.SaveChangesAsync();

        var provider = new AdjustedCheckoutProvider { FailFirst = outcome == "AdjustDraftLinkFailure" };
        async Task<bool> Approve()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var actor = new Actor(adminId);
            var service = new OnlineReportService(scope.ServiceProvider.GetRequiredService<IOnlineReportRepository>(), actor);
            try { await service.ReviewAsync(id, approval, default); return true; }
            catch (ConflictException) { return false; }
        }

        Assert.Single(await Task.WhenAll(Approve(), Approve()), x => x);
        Assert.Equal(baselineWorkload, await workload());
        var proposals = await db.DeviceProposals.AsNoTracking().Where(x => x.ConsultationId == id).OrderBy(x => x.Revision).ToArrayAsync();
        Assert.Equal(2, proposals.Length);
        Assert.Equal(ProposalStatus.SUPERSEDED, proposals[0].Status);
        var current = proposals[1];
        Assert.Equal(ProposalStatus.WAITING_DEPOSIT, current.Status);
        var hold = await db.Set<RentalStockHold>().AsNoTracking().Include(x => x.Lines).SingleAsync(x => x.DeviceProposalId == current.Id);
        Assert.Equal(2, Assert.Single(hold.Lines).Quantity);
        var deposit = await db.Set<RentalDeposit>().AsNoTracking().SingleAsync(x => x.HoldId == hold.Id);
        Assert.Equal(310000, deposit.RentalVnd);
        Assert.Equal(rate, deposit.RateBps);
        Assert.Equal((long)Math.Round(deposit.RentalVnd * rate / 10000m, MidpointRounding.AwayFromZero), deposit.DepositVnd);
        Assert.True(deposit.CropFlexFeeVnd > 0);
        Assert.Equal(deposit.DepositVnd + deposit.CropFlexFeeVnd, deposit.InitialPaymentVnd);
        Assert.Null(hold.ExpiresAt);
        Assert.False(await db.Set<PayOsTransaction>().AnyAsync(x => x.RentalProposalId == current.Id));
        var delayedCheckoutAt = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        await db.Set<RentalStockHold>().Where(x => x.Id == hold.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.CreatedAt, delayedCheckoutAt.AddHours(-13)));
        await using (var checkoutScope = factory.Services.CreateAsyncScope())
        {
            var checkout = new PayOsService(checkoutScope.ServiceProvider.GetRequiredService<IPayOsRepository>(), provider,
                new Actor(adminId), new RentalEmailClock(delayedCheckoutAt));
            if (outcome == "AdjustDraftLinkFailure")
                await Assert.ThrowsAsync<TimeoutException>(() => checkout.CheckoutRentalDepositAsync(id, current.Id, default));
            else
            {
                var link = Assert.IsType<PayOsCheckout>(await checkout.CheckoutRentalDepositAsync(id, current.Id, default));
                Assert.Equal(delayedCheckoutAt.AddHours(48), link.ExpiresAt);
                Assert.Equal(link.ExpiresAt, await db.Set<RentalStockHold>().Where(x => x.Id == hold.Id)
                    .Select(x => x.ExpiresAt).SingleAsync());
            }
        }
        if (outcome == "AdjustDraftLinkFailure")
        {
            var uncertain = await db.Set<PayOsTransaction>().AsNoTracking().SingleAsync(x => x.RentalProposalId == current.Id);
            Assert.Equal("RECONCILIATION_REQUIRED", uncertain.Status);
            Assert.True(await db.Notifications.AnyAsync(x => x.UserId == adminId && x.Subject == "Chưa tạo được link đặt cọc thuê thiết bị" &&
                x.Message.StartsWith($"Yêu cầu tư vấn #{id}.")));
            Assert.Equal(RentalStockHoldStatus.Temporary, hold.Status);
            await using var retryScope = factory.Services.CreateAsyncScope();
            var retry = new PayOsService(retryScope.ServiceProvider.GetRequiredService<IPayOsRepository>(), provider,
                new Actor(adminId), TimeProvider.System);
            _ = await retry.CheckoutRentalDepositAsync(id, current.Id, default);
        }
        var attempt = await db.Set<PayOsTransaction>().AsNoTracking().Where(x => x.RentalProposalId == current.Id)
            .OrderByDescending(x => x.Id).FirstAsync();
        Assert.Equal(outcome == "AdjustDraftLinkFailure" ? 2 : 1, provider.Creates);
        Assert.NotEqual(previous.OrderCode, attempt.OrderCode);
        Assert.Equal(deposit.InitialPaymentVnd, attempt.AmountVnd);
        Assert.Equal(TimeSpan.FromHours(48), attempt.ExpiresAt - attempt.CreatedAt);
        Assert.False(await db.Set<RentalAdjustment>().AnyAsync(x => x.ConsultationId == id && x.Status != RentalAdjustmentStatus.COMPLETED));

        await using var late = factory.Services.CreateAsyncScope();
        var lateService = new PayOsService(late.ServiceProvider.GetRequiredService<IPayOsRepository>(), provider, new Actor(adminId), TimeProvider.System);
        if (outcome == "AdjustDraftLifecycle")
        {
            var sender = new RentalEmailSender();
            var email = new RentalPaymentEmailService(db, sender, new EmailDeliverySettings(), new RentalEmailClock(attempt.CreatedAt));
            var firstEmail = await email.SendAsync(id, current.Id, adminId, new(attempt.OrderCode, Guid.NewGuid(), null), default);
            var secondEmail = await email.SendAsync(id, current.Id, adminId, new(attempt.OrderCode, Guid.NewGuid(), firstEmail.Id), default);
            Assert.Equal("SENT", firstEmail.Status);
            Assert.Equal("SENT", secondEmail.Status);
            Assert.Equal(2, sender.Messages.Count);
            Assert.All(sender.Messages, message => Assert.Contains(attempt.CheckoutUrl, message.Body));
            Assert.Equal(attempt.ExpiresAt, await db.Set<PayOsTransaction>().Where(x => x.Id == attempt.Id).Select(x => x.ExpiresAt).SingleAsync());

            product.EstimatedMonthlyRentVnd = 95000;
            product.Revision++;
            await db.SaveChangesAsync();
            var policyUrl = "/api/admin/crop-flex-policies/current";
            var policy = (await admin.GetFromJsonAsync<JsonElement>(policyUrl)).GetProperty("data")
                .Deserialize<CropFlexPolicy>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            using var cropChanged = await admin.PutAsJsonAsync(policyUrl, new UpdateCropFlexPolicy(policy.Id, policy.Packages.Basic,
                policy.Packages.Standard with { PackageRateBps = policy.Packages.Standard.PackageRateBps + 1 },
                policy.Packages.Premium, "B06.7.1 snapshot exercise"));
            Assert.True(cropChanged.IsSuccessStatusCode, await cropChanged.Content.ReadAsStringAsync());
            using var rateChanged = await admin.PutAsJsonAsync("/api/admin/rental-deposit-policies/current",
                new UpdateRentalDepositPolicy(policyId, rate == 4000 ? 4500 : 4000, "B06.7.1 snapshot exercise"));
            Assert.True(rateChanged.IsSuccessStatusCode, await rateChanged.Content.ReadAsStringAsync());
            Assert.NotEqual(deposit.PolicyVersionId, (await rateChanged.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("data").GetProperty("id").GetInt32());

            var emailPath = $"{basePath}/proposals/{current.Id}/deposit-payment/email";
            async Task<string> PaymentState() => JsonSerializer.Serialize(new
            {
                proposals = await db.DeviceProposals.AsNoTracking().Where(x => x.ConsultationId == id).OrderBy(x => x.Id).Select(x => new { x.Id, x.Status }).ToArrayAsync(),
                holds = await db.Set<RentalStockHold>().Where(x => x.DeviceProposalId == current.Id || x.DeviceProposalId == proposals[0].Id).OrderBy(x => x.Id).Select(x => new { x.Id, x.Status, x.ReleasedAt }).ToArrayAsync(),
                orders = await db.Set<PayOsTransaction>().Where(x => x.RentalProposal!.ConsultationId == id).OrderBy(x => x.Id)
                    .Select(x => new { x.Id, x.Status, x.OrderCode, x.ExpiresAt, x.PaidAt, x.CheckoutUrl }).ToArrayAsync(),
            });
            var beforeCrossOrder = await PaymentState();
            using var crossOrder = await admin.PostAsJsonAsync(emailPath, new SendRentalPaymentEmail(previous.OrderCode, Guid.NewGuid(), secondEmail.Id));
            Assert.Equal(HttpStatusCode.Conflict, crossOrder.StatusCode);
            Assert.Contains("Giao dịch đã thay đổi", await crossOrder.Content.ReadAsStringAsync());
            Assert.Equal(beforeCrossOrder, await PaymentState());
            Assert.Equal(2, (await email.GetAsync(id, current.Id, default)).History.Count);
            Assert.Equal("PENDING", await db.Set<PayOsTransaction>().Where(x => x.Id == attempt.Id).Select(x => x.Status).SingleAsync());
            Assert.Equal(RentalStockHoldStatus.Temporary, await db.Set<RentalStockHold>().Where(x => x.Id == hold.Id).Select(x => x.Status).SingleAsync());

            var clock = new RentalEmailClock(attempt.ExpiresAt);
            var repository = late.ServiceProvider.GetRequiredService<ConsultationRepository>();
            await repository.ProcessRentalDepositDeadlinesAsync(provider, clock.GetUtcNow(), default);
            Assert.Equal(RentalStockHoldStatus.Temporary, await db.Set<RentalStockHold>().Where(x => x.Id == hold.Id).Select(x => x.Status).SingleAsync());
            await using var resumeScope = factory.Services.CreateAsyncScope();
            var resume = new PayOsService(resumeScope.ServiceProvider.GetRequiredService<IPayOsRepository>(), provider, new Actor(adminId), clock);
            var requestStartedAt = clock.GetUtcNow();
            var createdAtProvider = requestStartedAt.AddMinutes(5);
            var providerDeadline = requestStartedAt.AddHours(48);
            provider.BeforeLinkResponse = () => clock.Now = createdAtProvider.AddMinutes(10);
            var restarted = Assert.IsType<PayOsCheckout>(await resume.ResumeRentalAsync(id, current.Id, default));
            var responseReceivedAt = clock.GetUtcNow();
            Assert.Equal(requestStartedAt.AddHours(48), providerDeadline);
            Assert.Equal(providerDeadline, restarted.ExpiresAt);
            Assert.Equal(TimeSpan.FromHours(47).Add(TimeSpan.FromMinutes(55)), restarted.ExpiresAt - createdAtProvider);
            Assert.Equal(TimeSpan.FromHours(47).Add(TimeSpan.FromMinutes(45)), restarted.ExpiresAt - responseReceivedAt);
            Assert.NotEqual(attempt.OrderCode, restarted.OrderCode);

            var reminderSubject = "Nhắc khách hàng thanh toán đặt cọc";
            var expiredSubject = "Đặt cọc hết hạn, chờ xử lý";
            Task<int> Notices(string subject) => db.Notifications.CountAsync(x => x.UserId == adminId && x.Subject == subject &&
                x.NavigationPath == $"/app/payments/rental-deposits/{id}/{current.Id}");
            var remindersBefore = await Notices(reminderSubject);
            var expirationsBefore = await Notices(expiredSubject);
            await repository.ProcessRentalDepositDeadlinesAsync(provider, restarted.ExpiresAt.AddHours(-12).AddSeconds(-1), default);
            Assert.Equal(remindersBefore, await Notices(reminderSubject));
            for (var iteration = 0; iteration < 2; iteration++)
                await repository.ProcessRentalDepositDeadlinesAsync(provider, restarted.ExpiresAt.AddHours(-12), default);
            Assert.Equal(remindersBefore + 1, await Notices(reminderSubject));
            var providerCancellations = provider.Cancellations;
            for (var iteration = 0; iteration < 2; iteration++)
                await repository.ProcessRentalDepositDeadlinesAsync(provider, restarted.ExpiresAt, default);
            Assert.Equal(providerCancellations + 1, provider.Cancellations);
            Assert.Equal(expirationsBefore + 1, await Notices(expiredSubject));
            Assert.Equal(remindersBefore + 1, await Notices(reminderSubject));
            clock.Now = restarted.ExpiresAt;

            var resumedHold = await db.Set<RentalStockHold>().AsNoTracking()
                .SingleAsync(x => x.DeviceProposalId == current.Id);
            Assert.Equal(hold.Id, resumedHold.Id);
            var resumedDeposit = await db.Set<RentalDeposit>().AsNoTracking().SingleAsync(x => x.HoldId == resumedHold.Id);
            Assert.Equal(deposit.InitialPaymentVnd, resumedDeposit.InitialPaymentVnd);
            Assert.Equal(deposit.PolicyVersionId, resumedDeposit.PolicyVersionId);
            Assert.Equal(deposit.RateBps, resumedDeposit.RateBps);
            Assert.Equal(deposit.RentalVnd, resumedDeposit.RentalVnd);
            Assert.Equal(deposit.CropFlexFeeVnd, resumedDeposit.CropFlexFeeVnd);
            Assert.Equal(deposit.DepositVnd, resumedDeposit.DepositVnd);
            Assert.Equal(deposit.RemainingVnd, resumedDeposit.RemainingVnd);
            Assert.Equal(current.ApprovedRentalZonesJson, await db.DeviceProposals.Where(x => x.Id == current.Id)
                .Select(x => x.ApprovedRentalZonesJson).SingleAsync());
            Assert.Equal(deposit.InitialPaymentVnd, await db.Set<PayOsTransaction>().Where(x => x.OrderCode == restarted.OrderCode)
                .Select(x => x.AmountVnd).SingleAsync());
            await using var cancelScope = factory.Services.CreateAsyncScope();
            var cancel = new PayOsService(cancelScope.ServiceProvider.GetRequiredService<IPayOsRepository>(), provider, new Actor(adminId), clock);
            await cancel.CancelRentalAsync(id, current.Id, new(true, "Khách không còn nhu cầu"), default);
            Assert.Equal(ProposalStatus.CANCELLED, await db.DeviceProposals.Where(x => x.Id == current.Id).Select(x => x.Status).SingleAsync());
            Assert.Equal(RentalStockHoldStatus.Released, await db.Set<RentalStockHold>().Where(x => x.Id == resumedHold.Id).Select(x => x.Status).SingleAsync());
            Assert.Equal(2, (await email.GetAsync(id, current.Id, default)).History.Count);
            return;
        }
        if (outcome == "AdjustDraftAgain")
        {
            var sender = new RentalEmailSender();
            var clock = new RentalEmailClock(attempt.CreatedAt);
            var emailService = new RentalPaymentEmailService(db, sender, new EmailDeliverySettings(), clock);
            var sent = await emailService.SendAsync(id, current.Id, adminId,
                new(attempt.OrderCode, Guid.NewGuid(), null), default);
            Assert.Equal("SENT", sent.Status);
            Assert.NotNull(sent.SentAt);
            Assert.Single(sender.Messages);
            var remindersAt = attempt.ExpiresAt.AddHours(-12).AddSeconds(1);
            clock.Now = remindersAt;
            var settings = new FarmMonitoring.Application.Features.Rentals.RentalExpirationSettings { IntervalSeconds = 1 };
            using var workerHost = factory.WithWebHostBuilder(builder =>
                builder.ConfigureServices(configuration => configuration.AddSingleton<IPayOsClient>(provider)));
            var services = new ServiceCollection();
            services.AddScoped(_ => workerHost.Services.CreateScope());
            void AddWorkerService<T>() where T : class => services.AddScoped(scope =>
                scope.GetRequiredService<IServiceScope>().ServiceProvider.GetRequiredService<T>());
            AddWorkerService<ConsultationRepository>();
            AddWorkerService<FarmMonitoring.Application.Features.Rentals.RentalExpirationService>();
            AddWorkerService<RentalRenewalRepository>();
            AddWorkerService<ElectronicRentalRepository>();
            AddWorkerService<ZoneExpansionRepository>();
            AddWorkerService<CropConversionRepository>();
            AddWorkerService<RentalSupplementRepository>();
            services.AddSingleton<IPayOsClient>(provider);
            services.AddSingleton<TimeProvider>(clock);
            services.AddScoped(sp => new PayOsService(sp.GetRequiredService<ConsultationRepository>(),
                sp.GetRequiredService<IPayOsClient>(), new Actor(adminId), sp.GetRequiredService<TimeProvider>()));
            await using var workerServices = services.BuildServiceProvider();
            async Task<int> CountReminders() => await db.Notifications.CountAsync(x => x.UserId == adminId &&
                x.Subject == "Nhắc khách hàng thanh toán đặt cọc" && x.Message.StartsWith($"Yêu cầu tư vấn #{id}."));

            async Task RunNewWorkerAsync()
            {
                var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var ticks = 0;
                clock.OnRead = () =>
                {
                    if (Interlocked.Increment(ref ticks) == 2) completed.TrySetResult();
                };
                using var worker = new RentalExpirationWorker(workerServices.GetRequiredService<IServiceScopeFactory>(), settings,
                    Microsoft.Extensions.Logging.Abstractions.NullLogger<RentalExpirationWorker>.Instance);
                await worker.StartAsync(default);
                try { await completed.Task.WaitAsync(TimeSpan.FromSeconds(10)); }
                finally
                {
                    await worker.StopAsync(default);
                    clock.OnRead = null;
                }
            }

            await RunNewWorkerAsync();
            Assert.Equal(1, await CountReminders());
            await RunNewWorkerAsync();
            Assert.Equal(1, await CountReminders());
            await lateService.RequestAdjustmentAsync(id, current.Id, new("Điều chỉnh lần hai", true), default);
            // Make the superseded checkout look due and unreminded to exercise the proposal guard independently.
            var supersededOrder = db.Set<PayOsTransaction>().Where(x => x.Id == attempt.Id);
            await supersededOrder.ExecuteUpdateAsync(update => update.SetProperty(x => x.RentalReminderAt, (DateTimeOffset?)null)
                .SetProperty(x => x.Status, "PENDING"));
            try
            {
                await RunNewWorkerAsync();
                Assert.Equal(1, await CountReminders());
                Assert.Null(await supersededOrder.Select(x => x.RentalReminderAt).SingleAsync());
            }
            finally { await supersededOrder.ExecuteUpdateAsync(update => update.SetProperty(x => x.Status, "CANCELLED")); }
            var detailsPath = $"{basePath}/proposals/{current.Id}/deposit-payment";
            var details = (await admin.GetFromJsonAsync<JsonElement>(detailsPath + "/details")).GetProperty("data");
            Assert.True(details.GetProperty("currentCheckout").ValueKind == JsonValueKind.Null);
            var emailView = details.GetProperty("email");
            Assert.False(emailView.GetProperty("canSend").GetBoolean());
            var stored = Assert.Single(emailView.GetProperty("history").EnumerateArray());
            Assert.Equal(sent.Id, stored.GetProperty("id").GetInt32());
            Assert.Equal("SENT", stored.GetProperty("status").GetString());
            Assert.Equal(sent.SentAt!.Value.ToUnixTimeMilliseconds(), stored.GetProperty("sentAt").GetDateTimeOffset().ToUnixTimeMilliseconds());
            using var resend = await admin.PostAsJsonAsync(detailsPath + "/email",
                new SendRentalPaymentEmail(attempt.OrderCode, Guid.NewGuid(), sent.Id));
            Assert.Equal(HttpStatusCode.Conflict, resend.StatusCode);
            var again = await late.ServiceProvider.GetRequiredService<IConsultationRepository>().GetRentalAdjustmentAsync(id, default);
            Assert.Equal(current.Id, again?.SourceProposalId);
            Assert.Equal(current.SourceReportId, again?.SourceReportId);
            return;
        }
        if (outcome == "AdjustDraftLinkFailure")
        {
            async Task<int[]> DownstreamCounts() =>
                [await db.Users.CountAsync(), await db.InstallationRequests.CountAsync(), await db.InstallationJobs.CountAsync(),
                    await db.InstallationDeviceAllocations.CountAsync(), await db.RentalContracts.CountAsync(),
                    await db.SensorNodes.CountAsync(), await db.SensorChannels.CountAsync(), await db.SensorReadings.CountAsync()];
            var before = await DownstreamCounts();
            var payment = new PayOsVerifiedWebhook(true, "00", attempt.OrderCode, attempt.AmountVnd, attempt.PaymentLinkId!, "new-payment",
                DateTimeOffset.UtcNow.AddHours(7).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            await lateService.WebhookAsync(JsonSerializer.Serialize(payment with { PaymentLinkId = "unrelated-payment-link" }), default);
            Assert.Equal(ProposalStatus.WAITING_DEPOSIT, await db.DeviceProposals.Where(x => x.Id == current.Id).Select(x => x.Status).SingleAsync());
            Assert.Equal(RentalStockHoldStatus.Temporary, await db.Set<RentalStockHold>().Where(x => x.Id == hold.Id).Select(x => x.Status).SingleAsync());
            await lateService.WebhookAsync(JsonSerializer.Serialize(payment), default);
            Assert.Equal(ProposalStatus.DEPOSIT_CONFIRMED, await db.DeviceProposals.Where(x => x.Id == current.Id).Select(x => x.Status).SingleAsync());
            Assert.Equal(ProposalStatus.SUPERSEDED, await db.DeviceProposals.Where(x => x.Id == proposals[0].Id).Select(x => x.Status).SingleAsync());
            Assert.Equal(baselineWorkload, await workload());
            Assert.Equal(before, await DownstreamCounts());
            return;
        }
        var webhook = JsonSerializer.Serialize(new PayOsVerifiedWebhook(true, "00", previous.OrderCode, 66000,
            previous.PaymentLinkId, "late-proof", DateTimeOffset.UtcNow.AddHours(7).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
        await lateService.WebhookAsync(webhook, default);
        Assert.Equal(ProposalStatus.SUPERSEDED, await db.DeviceProposals.Where(x => x.Id == proposals[0].Id).Select(x => x.Status).SingleAsync());
        Assert.Equal(RentalStockHoldStatus.Released, await db.Set<RentalStockHold>().Where(x => x.DeviceProposalId == proposals[0].Id).Select(x => x.Status).SingleAsync());
        Assert.True(await db.Notifications.AnyAsync(x => x.UserId == adminId && x.Subject == "Cần đối soát đặt cọc đến muộn" &&
            x.Message.EndsWith($"Phương án #{proposals[0].Id}, giao dịch #{previous.OrderCode}.")));
        Assert.Equal(1, provider.Cancellations);
        Assert.Equal("RECONCILIATION_REQUIRED", await db.Set<PayOsTransaction>().Where(x => x.Id == attempt.Id).Select(x => x.Status).SingleAsync());
        Assert.Equal(RentalStockHoldStatus.Temporary, await db.Set<RentalStockHold>().Where(x => x.Id == hold.Id).Select(x => x.Status).SingleAsync());
        await Assert.ThrowsAsync<ConflictException>(() => lateService.CheckoutRentalDepositAsync(id, current.Id, default));
    }

    public static IPayOsClient CreateBrowserCheckoutProvider() => new AdjustedCheckoutProvider { ReflectVerifiedWebhook = true };

    internal sealed class AdjustedCheckoutProvider : IPayOsClient
    {
        private readonly Dictionary<long, PayOsProviderStatus> orders = [];
        public Action? BeforeLinkResponse { get; set; }
        public bool FailFirst { get; init; }
        public bool LoseFirstResponse { get; init; }
        public bool ReflectVerifiedWebhook { get; init; }
        public bool IsConfigured { get; init; } = true;
        public int Creates { get; private set; }
        public int Cancellations { get; private set; }

        public void Observe(long orderCode, string status, DateTimeOffset paidAt)
        {
            var order = orders[orderCode];
            orders[orderCode] = order with
            {
                Status = status, AmountPaid = status == "Paid" ? order.AmountVnd : 0,
                Reference = "test-provider-observation", TransactionDateTime = paidAt.ToString("O")
            };
        }

        public Task<PayOsLinkResult> CreatePaymentLinkAsync(long orderCode, long amountVnd, string description,
            string publicStatusToken, DateTimeOffset expiresAt, CancellationToken ct)
        {
            Creates++;
            if (FailFirst && Creates == 1)
            {
                orders.Add(orderCode, new("Failed", 0, "", "", "", orderCode, amountVnd));
                throw new TimeoutException();
            }
            var link = Guid.NewGuid().ToString("N");
            var url = "https://payos.invalid/" + link;
            orders.Add(orderCode, new("Pending", 0, link, "", "", orderCode, amountVnd, url));
            BeforeLinkResponse?.Invoke();
            if (LoseFirstResponse && Creates == 1) throw new TimeoutException();
            return Task.FromResult(new PayOsLinkResult(link, url, "", expiresAt));
        }

        public Task<PayOsProviderStatus> GetPaymentStatusAsync(long orderCode, CancellationToken ct) =>
            Task.FromResult(orders[orderCode]);

        public Task CancelPaymentLinkAsync(long orderCode, CancellationToken ct)
        {
            Cancellations++;
            orders[orderCode] = orders[orderCode] with { Status = "Cancelled" };
            return Task.CompletedTask;
        }

        public Task<PayOsVerifiedWebhook> VerifyWebhookAsync(string rawJson, CancellationToken ct)
        {
            var callback = JsonSerializer.Deserialize<PayOsVerifiedWebhook>(rawJson)!;
            if (ReflectVerifiedWebhook && callback.Success && callback.Code == "00" &&
                orders.TryGetValue(callback.OrderCode, out var order) && order.Status == "Pending" &&
                order.PaymentLinkId == callback.PaymentLinkId && order.AmountVnd == callback.Amount)
                orders[callback.OrderCode] = order with
                {
                    Status = "Paid", AmountPaid = callback.Amount, Reference = callback.Reference,
                    TransactionDateTime = callback.TransactionDateTime
                };
            return Task.FromResult(callback);
        }
    }

    private async Task<HttpClient> Login(string email)
    {
        var client = factory.CreateApiClient();
        using var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("data").GetProperty("accessToken").GetString());
        return client;
    }
}
