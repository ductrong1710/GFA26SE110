using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure;
using Microsoft.Extensions.Options;
using PayOS;
using System.Text.Json;

namespace FarmMonitoring.UnitTests;

public sealed class PayOsServiceTests
{
    [Fact]
    public void Payos_is_optional_for_local_http_when_credentials_are_not_configured()
    {
        var settings = new PayOsSettings
        {
            ReturnUrl = "http://localhost:8081/payments/payos/return",
            CancelUrl = "http://localhost:8081/payments/payos/cancel"
        };

        Assert.True(settings.IsValid());
        Assert.False(settings.IsConfigured);
    }

    [Fact]
    public void Payos_credentials_require_https_redirects_but_webhook_only_configuration_remains_valid()
    {
        var invalidCheckout = new PayOsSettings
        {
            ClientId = "client", ApiKey = "api", ChecksumKey = "checksum",
            ReturnUrl = "http://localhost:8081/payments/payos/return",
            CancelUrl = "http://localhost:8081/payments/payos/cancel"
        };
        var webhookOnly = new PayOsSettings { ClientId = "client", ApiKey = "api", ChecksumKey = "checksum" };

        Assert.False(invalidCheckout.IsValid());
        Assert.False(invalidCheckout.IsConfigured);
        Assert.True(webhookOnly.IsValid());
        Assert.False(webhookOnly.IsConfigured);
    }

    [Fact]
    public async Task Checkout_uses_reserved_proposal_amount_and_reuses_active_link()
    {
        var repository = new FakeRepository();
        var client = new FakeClient();
        var service = new PayOsService(repository, client, new TestUser(9), TimeProvider.System);

        var created = await service.CheckoutAsync(44, 3, default);
        var repeated = await service.CheckoutAsync(44, 3, default);

        Assert.Equal(245000, client.LastAmount);
        Assert.Equal(created.OrderCode, repeated.OrderCode);
        Assert.Equal(1, client.CreateCalls);
        Assert.Equal("PENDING", repeated.Status);
    }

    [Fact]
    public async Task Provider_failure_leaves_order_for_reconciliation_and_does_not_retry_creation()
    {
        var repository = new FakeRepository();
        var client = new FakeClient { CreateException = new TimeoutException("provider timeout") };
        var service = new PayOsService(repository, client, new TestUser(9), TimeProvider.System);

        await Assert.ThrowsAsync<TimeoutException>(() => service.CheckoutAsync(44, 3, default));
        Assert.Equal("RECONCILIATION_REQUIRED", repository.Transaction!.Status);
        await Assert.ThrowsAsync<ConflictException>(() => service.CheckoutAsync(44, 3, default));
        Assert.Equal(1, client.CreateCalls);
    }

    [Fact]
    public async Task Manual_mode_skips_approval_stock_and_worker_but_allows_explicit_deposit()
    {
        var repository = new FakeRepository();
        var client = new FakeClient { ManualCheckoutOnly = true };
        var service = new PayOsService(repository, client, new TestUser(9), TimeProvider.System);
        await service.TryCheckoutApprovedRentalAsync(44, default);
        await service.TryCheckoutRentalDepositAsync(44, 8, default);
        await service.RecoverFirstRentalDepositAsync(44, 8, 9, default);
        Assert.Null(repository.RentalTransaction);
        Assert.Equal(0, client.CreateCalls);
        Assert.NotNull(await service.CheckoutRentalDepositAsync(44, 8, default));
        Assert.Equal(1, client.CreateCalls);
    }

    [Fact]
    public async Task Rental_checkout_uses_saved_snapshot_expires_after_48_hours_and_reuses_reconciled_link()
    {
        var repository = new FakeRepository();
        var client = new FakeClient();
        var service = new PayOsService(repository, client, new TestUser(9), TimeProvider.System);

        var first = await service.CheckoutRentalDepositAsync(44, 8, default);
        var repeated = await service.CheckoutRentalDepositAsync(44, 8, default);

        Assert.Equal(66000, client.LastAmount);
        Assert.Equal(first!.OrderCode, repeated!.OrderCode);
        Assert.Equal(1, client.CreateCalls);
        Assert.InRange((first.ExpiresAt - repository.RentalTransaction!.CreatedAt).TotalHours, 47.99, 48);
        Assert.Equal(first.ExpiresAt, repeated.ExpiresAt);
    }

    [Fact]
    public async Task Lost_create_response_is_reconciled_to_existing_link_before_any_new_order()
    {
        var repository = new FakeRepository();
        var client = new FakeClient { CreateException = new TimeoutException("lost response") };
        var service = new PayOsService(repository, client, new TestUser(9), TimeProvider.System);
        await Assert.ThrowsAsync<TimeoutException>(() => service.CheckoutRentalDepositAsync(44, 8, default));
        var recovered = await service.CheckoutRentalDepositAsync(44, 8, default);
        Assert.Equal("link-1", recovered!.PaymentLinkId);
        Assert.Equal("https://payos.example/checkout", recovered.CheckoutUrl);
        Assert.Equal(1, client.CreateCalls);
    }

    [Fact]
    public async Task Webhook_passes_raw_body_to_signature_verifier_and_acknowledges()
    {
        var repository = new FakeRepository();
        var client = new FakeClient();
        var service = new PayOsService(repository, client, new TestUser(9), TimeProvider.System);
        const string raw = "{\"signature\":\"mock-only\"}";

        var result = await service.WebhookAsync(raw, default);

        Assert.Equal(raw, client.LastWebhookBody);
        Assert.Equal(0, result.Error);
        Assert.Equal(0, repository.WebhookCalls); // registration test payload must not enter payment processing
    }

    [Fact]
    public async Task Signed_payment_webhook_is_applied_by_repository_once()
    {
        var repository = new FakeRepository();
        var client = new FakeClient { Webhook = new PayOsVerifiedWebhook(true, "00", 987654321, 245000, "link-1", "ref-1", "2026-11-18 10:00:00") };
        var service = new PayOsService(repository, client, new TestUser(9), TimeProvider.System);

        var result = await service.WebhookAsync("raw-signed-body", default);

        Assert.Equal(0, result.Error);
        Assert.Equal(1, repository.WebhookCalls);
    }

    [Fact]
    public async Task Sdk_verifies_raw_payos_webhook_signature_without_network_access()
    {
        const string checksum = "unit-test-payOS-checksum-key";
        var client = new PayOSClient(new PayOSOptions { ClientId = "unit-test-client", ApiKey = "unit-test-api-key", ChecksumKey = checksum });
        var data = WebhookData();
        var signature = client.Crypto.CreateSignatureFromObject(data, checksum);
        var raw = JsonSerializer.Serialize(new { code = "00", desc = "success", success = true, data, signature }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var adapter = Adapter(checksum);

        var verified = await adapter.VerifyWebhookAsync(raw, default);

        Assert.True(verified.Success);
        Assert.Equal(987654321, verified.OrderCode);
        Assert.Equal(245000, verified.Amount);
        Assert.Equal("link-1", verified.PaymentLinkId);
    }

    [Fact]
    public async Task Sdk_rejects_invalid_payos_webhook_signature()
    {
        var data = WebhookData();
        var raw = JsonSerializer.Serialize(new { code = "00", desc = "success", success = true, data, signature = "invalid" }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var adapter = Adapter("unit-test-payOS-checksum-key");

        await Assert.ThrowsAsync<PayOS.Exceptions.WebhookException>(() => adapter.VerifyWebhookAsync(raw, default));
    }

    private static PayOsSdkClient Adapter(string checksum) => new(Options.Create(new PayOsSettings
    {
        ClientId = "unit-test-client", ApiKey = "unit-test-api", ChecksumKey = checksum,
        ReturnUrl = "https://example.test/return", CancelUrl = "https://example.test/cancel"
    }));

    private static object WebhookData() => new
    {
        orderCode = 987654321L, amount = 245000L, description = "TVVU-987654321", accountNumber = "12345678",
        reference = "test-provider-reference", transactionDateTime = "2026-11-18 17:00:00", currency = "VND",
        paymentLinkId = "link-1", code = "00", desc = "Thành công", counterAccountBankId = "",
        counterAccountBankName = "", counterAccountName = "", counterAccountNumber = "", virtualAccountName = "", virtualAccountNumber = ""
    };

    private sealed record TestUser(int Id) : ICurrentUser { public int? UserId => Id; }

    private sealed class FakeClient : IPayOsClient
    {
        public bool ManualCheckoutOnly { get; init; }
        public bool IsConfigured => true;
        public int CreateCalls { get; private set; }
        public long LastAmount { get; private set; }
        public string? LastWebhookBody { get; private set; }
        public long LastExpiryUnix { get; private set; }
        public Exception? CreateException { get; init; }
        public PayOsVerifiedWebhook Webhook { get; init; } = new(false, "01", 0, 0, "", "", "");
        public Task<PayOsLinkResult> CreatePaymentLinkAsync(long orderCode, long amountVnd, string description, string publicStatusToken, DateTimeOffset expiresAt, CancellationToken ct)
        {
            CreateCalls++;
            LastAmount = amountVnd;
            LastExpiryUnix = expiresAt.ToUnixTimeSeconds();
            Assert.Matches("^[a-f0-9]{64}$", publicStatusToken);
            if (CreateException is not null) throw CreateException;
            return Task.FromResult(new PayOsLinkResult("link-1", "https://payos.example/checkout", "qr-data", expiresAt));
        }
        public Task<PayOsVerifiedWebhook> VerifyWebhookAsync(string rawJson, CancellationToken ct)
        {
            LastWebhookBody = rawJson;
            return Task.FromResult(Webhook);
        }
        public Task<PayOsProviderStatus> GetPaymentStatusAsync(long orderCode, CancellationToken ct) =>
            Task.FromResult(new PayOsProviderStatus("Pending", 0, "link-1", "", "", orderCode, 66000, "https://payos.example/checkout"));
    }

    private sealed class FakeRepository : IPayOsRepository
    {
        public PayOsTransaction? Transaction { get; private set; }
        public PayOsTransaction? RentalTransaction { get; private set; }
        public int WebhookCalls { get; private set; }
        public Task<int?> FindApprovedRentalProposalIdAsync(int consultationId, CancellationToken ct) => Task.FromResult<int?>(null);
        public Task<(PayOsTransaction Transaction, bool Created)> ReserveRentalDepositAsync(int consultationId, int proposalId, int actor, DateTimeOffset now, CancellationToken ct, bool firstOnly = false)
        {
            if (RentalTransaction is not null) return Task.FromResult((RentalTransaction, false));
            RentalTransaction = new PayOsTransaction { OrderCode = 876543210, PaymentType = "RENTAL_DEPOSIT", RentalProposalId = proposalId,
                RentalStockHoldId = 2, AmountVnd = 66000,
                PublicStatusToken = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(),
                CreatedBy = actor, CreatedAt = now, ExpiresAt = now.AddHours(48), Status = "CREATING" };
            return Task.FromResult((RentalTransaction, true));
        }
        public Task NotifyRentalLinkFailureAsync(int consultationId, CancellationToken ct) => Task.CompletedTask;
        public Task<PayOsTransaction?> LatestRentalAttemptAsync(int proposalId, CancellationToken ct) => Task.FromResult(RentalTransaction);
        public Task<(PayOsTransaction Transaction, bool Created)> ReserveAsync(int consultationId, int revision, int actor, DateTimeOffset now, CancellationToken ct)
        {
            if (Transaction is not null)
            {
                if (Transaction.Status == "RECONCILIATION_REQUIRED") throw new ConflictException("unresolved");
                return Task.FromResult((Transaction, false));
            }
            Transaction = new PayOsTransaction { OrderCode = 987654321, ProposalId = 1, AmountVnd = 245000,
                PublicStatusToken = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(),
                CreatedBy = actor, CreatedAt = now, ExpiresAt = now.AddMinutes(30), Status = "CREATING" };
            return Task.FromResult((Transaction, true));
        }
        public Task SaveLinkAsync(long orderCode, string paymentLinkId, string checkoutUrl, string qrCode, DateTimeOffset? expiresAt, CancellationToken ct)
        {
            var target = RentalTransaction?.OrderCode == orderCode ? RentalTransaction : Transaction;
            target!.PaymentLinkId = paymentLinkId; target.CheckoutUrl = checkoutUrl; target.QrCode = qrCode; target.Status = "PENDING";
            if (expiresAt is not null) target.ExpiresAt = expiresAt.Value;
            return Task.CompletedTask;
        }
        public Task MarkUncertainAsync(long orderCode, CancellationToken ct)
        {
            var target = RentalTransaction?.OrderCode == orderCode ? RentalTransaction : Transaction;
            target!.Status = "RECONCILIATION_REQUIRED";
            return Task.CompletedTask;
        }
        public Task<PayOsTransaction?> FindAsync(long orderCode, int actor, bool administrator, CancellationToken ct) => Task.FromResult(Transaction);
        public Task<string?> GetPublicStatusAsync(string token, CancellationToken ct) => Task.FromResult<string?>(Transaction?.Status);
        public Task<PayOsPublicReceipt?> GetPublicReceiptAsync(string token, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> ApplyVerifiedAsync(PayOsVerifiedWebhook webhook, DateTimeOffset verifiedAt, CancellationToken ct) { WebhookCalls++; return Task.FromResult(false); }
        public Task ApplyReconciliationAsync(long orderCode, PayOsProviderStatus status, DateTimeOffset verifiedAt, CancellationToken ct)
        {
            var target = RentalTransaction?.OrderCode == orderCode ? RentalTransaction : Transaction;
            if (target is not null && status.OrderCode == orderCode && status.AmountVnd == target.AmountVnd && status.Status == "Pending")
            {
                target.PaymentLinkId = status.PaymentLinkId;
                target.CheckoutUrl = status.CheckoutUrl ?? "";
                target.Status = "PENDING";
            }
            return Task.CompletedTask;
        }
    }
}
