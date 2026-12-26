using FarmMonitoring.Application.Interfaces;
using Microsoft.Extensions.Options;
using System.Text.Json;
using PayOS;
using PayOS.Models.V2.PaymentRequests;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using FarmMonitoring.Infrastructure.BackgroundJobs;

namespace FarmMonitoring.Infrastructure;

public sealed class PayOsSettings
{
    public string ClientId { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public string ChecksumKey { get; set; } = "";
    public string ReturnUrl { get; set; } = "";
    public string CancelUrl { get; set; } = "";

    public bool IsConfigured => HasCredentials && IsHttps(ReturnUrl) && IsHttps(CancelUrl);
    // A deployment can configure its public callback routes before enabling payments.
    // Credentials without checkout routes still support webhook verification and reconciliation.
    public bool IsValid()
    {
        var noCredentials = string.IsNullOrWhiteSpace(ClientId) && string.IsNullOrWhiteSpace(ApiKey) && string.IsNullOrWhiteSpace(ChecksumKey);
        if (noCredentials) return true;

        var noRedirects = string.IsNullOrWhiteSpace(ReturnUrl) && string.IsNullOrWhiteSpace(CancelUrl);
        return HasCredentials && (noRedirects || (IsHttps(ReturnUrl) && IsHttps(CancelUrl)));
    }

    private bool HasCredentials => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(ChecksumKey);
    private static bool IsHttps(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
}

public sealed class PayOsSdkClient(IOptions<PayOsSettings> options, ILogger<PayOsSdkClient>? logger = null,
    IHostEnvironment? environment = null) : IPayOsClient
{
    private readonly PayOsSettings settings = options.Value;
    public bool ManualCheckoutOnly => environment?.IsDevelopment() == true;
    public bool IsConfigured => !SmtpEmailSender.IsTestProcess(environment) && settings.IsConfigured;

    private PayOSClient Client(bool offlineVerification = false)
    {
        if (!offlineVerification && SmtpEmailSender.IsTestProcess(environment))
            throw new InvalidOperationException("Test payments require a PayOS mock.");
        if (string.IsNullOrWhiteSpace(settings.ClientId) || string.IsNullOrWhiteSpace(settings.ApiKey) || string.IsNullOrWhiteSpace(settings.ChecksumKey))
            throw new InvalidOperationException("PayOS credentials are not configured.");
        return new PayOSClient(new PayOSOptions { ClientId = settings.ClientId, ApiKey = settings.ApiKey, ChecksumKey = settings.ChecksumKey });
    }

    public async Task<PayOsLinkResult> CreatePaymentLinkAsync(long orderCode, long amountVnd, string description, string publicStatusToken, DateTimeOffset expiresAt, CancellationToken ct)
    {
        if (!IsConfigured) throw new InvalidOperationException("PayOS requires credentials and HTTPS ReturnUrl and CancelUrl.");
        var response = await Client().PaymentRequests.CreateAsync(new CreatePaymentLinkRequest
        {
            OrderCode = orderCode, Amount = amountVnd, Description = description,
            ReturnUrl = AddToken(settings.ReturnUrl, publicStatusToken), CancelUrl = AddToken(settings.CancelUrl, publicStatusToken), ExpiredAt = expiresAt.ToUnixTimeSeconds()
        });
        return new(response.PaymentLinkId, response.CheckoutUrl, response.QrCode,
            response.ExpiredAt is long epoch ? DateTimeOffset.FromUnixTimeSeconds(epoch) : expiresAt);
    }

    private static string AddToken(string url, string token)
    {
        var builder = new UriBuilder(url);
        var query = System.Web.HttpUtility.ParseQueryString(builder.Query);
        query["token"] = token;
        builder.Query = query.ToString();
        return builder.Uri.ToString();
    }

    public async Task<PayOsVerifiedWebhook> VerifyWebhookAsync(string rawJson, CancellationToken ct)
    {
        PayOS.Models.Webhooks.WebhookData webhook;
        try
        {
            webhook = await Client(offlineVerification: true).Webhooks.VerifyAsync(rawJson);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning("PayOS webhook signature or payload verification failed. ExceptionType={ExceptionType}", ex.GetType().Name);
            throw;
        }
        using var envelope = JsonDocument.Parse(rawJson);
        var root = envelope.RootElement;
        var envelopeSuccess = root.TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.True
            && root.TryGetProperty("code", out var code) && code.GetString() == "00";
        logger?.LogInformation("PayOS webhook signature verified. CallbackKind={CallbackKind}; ProviderSuccess={ProviderSuccess}; ProviderCodeIsSuccess={ProviderCodeIsSuccess}",
            webhook.OrderCode <= 0 ? "Registration" : "Payment", envelopeSuccess, webhook.Code == "00");
        return new(envelopeSuccess && webhook.Code == "00", webhook.Code, webhook.OrderCode,
            webhook.Amount, webhook.PaymentLinkId ?? "", webhook.Reference ?? "", webhook.TransactionDateTime ?? "");
    }

    public async Task CancelPaymentLinkAsync(long orderCode, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await Client().PaymentRequests.CancelAsync(orderCode, "Đã hết hạn đặt cọc thuê");
    }

    public async Task CancelSiteVisitPaymentLinkAsync(long orderCode, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await Client().PaymentRequests.CancelAsync(orderCode, "Khách hàng đã chuyển sang tư vấn trực tuyến");
    }

    public async Task<PayOsProviderStatus> GetPaymentStatusAsync(long orderCode, CancellationToken ct)
    {
        var result = await Client().PaymentRequests.GetAsync(orderCode);
        var transaction = result.Transactions?.LastOrDefault();
        return new(result.Status.ToString(), result.AmountPaid, result.Id, transaction?.Reference ?? "",
            transaction?.TransactionDateTime ?? "", result.OrderCode, result.Amount, $"https://pay.payos.vn/web/{result.Id}");
    }
}
