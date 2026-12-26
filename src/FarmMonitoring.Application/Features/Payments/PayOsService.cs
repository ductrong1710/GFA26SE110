using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;

namespace FarmMonitoring.Application.Features.Consultations;

public sealed class PaymentListQuery : PageQuery
{
    public string? PaymentType { get; init; }
    public string? Status { get; init; }
    public long? OrderCode { get; init; }
}

public sealed record PaymentListItem(long OrderCode, int ConsultationId, int? RentalProposalId, string CustomerName,
    string PaymentType, long AmountVnd, string Status, DateTimeOffset CreatedAt, DateTimeOffset? PaidAt,
    DateTimeOffset ExpiresAt, int? ElectronicRentalId = null, int? ZoneExpansionId = null, int? CropConversionId = null);

public sealed record PayOsCheckout(long OrderCode, string PaymentLinkId, string CheckoutUrl, string QrCode, string Status, DateTimeOffset ExpiresAt);
public sealed record PayOsTransactionView(long OrderCode, string? PaymentLinkId, long AmountVnd, string Status, string CheckoutUrl, string? QrCode, DateTimeOffset ExpiresAt, DateTimeOffset? PaidAt, long? ProviderAmountVnd, string? ProviderCode, string? ProviderReference, DateTimeOffset? ActualLinkExpiresAt = null);
public sealed record CancelRentalRequest(bool CustomerDeclined, string? Reason);
public sealed record PayOsAck(int Error, string Message, object? Data);

public sealed class PayOsService(IPayOsRepository repository, IPayOsClient client, ICurrentUser user, TimeProvider clock, IRentalPaymentEmailService? rentalEmail = null)
{
    public static readonly TimeSpan RentalLinkLifetime = TimeSpan.FromHours(48);
    public bool ManualCheckoutOnly => client.ManualCheckoutOnly;

    public static void ValidateRentalLink(PayOsLinkResult link, DateTimeOffset requestedExpiry, DateTimeOffset now)
    {
        if (link.ExpiresAt > requestedExpiry || (link.ExpiresAt ?? requestedExpiry) <= now ||
            string.IsNullOrWhiteSpace(link.PaymentLinkId) || !Uri.TryCreate(link.CheckoutUrl, UriKind.Absolute, out var url) ||
            url.Scheme != Uri.UriSchemeHttps)
            throw new ConflictException("Link PayOS không hợp lệ hoặc cần được đối soát.");
    }

    public static bool IsUnresolved(FarmMonitoring.Domain.Entities.PayOsTransaction x) => x.Status is "CREATING" or "PENDING" or "RECONCILIATION_REQUIRED";
    public static string DisplayStatus(FarmMonitoring.Domain.Entities.PayOsTransaction x, DateTimeOffset now) =>
        x.Status == "PENDING" && x.ExpiresAt <= now ? "RECONCILIATION_REQUIRED" : x.Status;
    public async Task<PayOsCheckout> CheckoutAsync(int id, int revision, CancellationToken ct)
    {
        if (revision <= 0) throw new BusinessRuleException("Cần cung cấp phiên bản dự kiến.");
        if (!client.IsConfigured) throw new BusinessRuleException("Chưa cấu hình PayOS.");
        var now = clock.GetUtcNow();
        var (row, created) = await repository.ReserveAsync(id, revision, user.UserId ?? throw new AuthException("Vui lòng đăng nhập."), now, ct);
        if (!created) return new(row.OrderCode, row.PaymentLinkId ?? "", row.CheckoutUrl, row.QrCode ?? "", row.Status, row.ExpiresAt);
        try
        {
            var link = await client.CreatePaymentLinkAsync(row.OrderCode, row.AmountVnd, $"TVVU-{row.OrderCode}", row.PublicStatusToken!, row.ExpiresAt, ct);
            var requestedExpiry = row.ExpiresAt;
            await repository.SaveLinkAsync(row.OrderCode, link.PaymentLinkId, link.CheckoutUrl, link.QrCode, link.ExpiresAt, ct);
            if (link.ExpiresAt > requestedExpiry)
                throw new ConflictException("PayOS trả về thời hạn vượt giới hạn đã yêu cầu. Hãy đối soát đơn trước khi tiếp tục.");
            return new(row.OrderCode, link.PaymentLinkId, link.CheckoutUrl, link.QrCode, "PENDING", link.ExpiresAt ?? row.ExpiresAt);
        }
        catch
        {
            // Provider timeout may have created a link. Keep the order locked for explicit reconciliation.
            await repository.MarkUncertainAsync(row.OrderCode, CancellationToken.None);
            throw;
        }
    }

    public Task<PayOsCheckout?> CheckoutRentalDepositAsync(int consultationId, int proposalId, CancellationToken ct) =>
        CheckoutRentalDepositAsync(consultationId, proposalId, user.UserId ?? throw new AuthException("Vui lòng đăng nhập."), false, ct);

    private async Task<PayOsCheckout?> CheckoutRentalDepositAsync(int consultationId, int proposalId, int actor,
        bool firstOnly, CancellationToken ct)
    {
        if (await repository.HasSupersededPaymentAsync(consultationId, ct))
            throw new ConflictException("Cần đối soát khoản thanh toán của phương án đã thay thế.");
        if (!client.IsConfigured)
        {
            await repository.RecordDepositConfigurationFailureAsync(consultationId, proposalId, clock.GetUtcNow(), ct);
            throw new BusinessRuleException("Chưa cấu hình PayOS.");
        }
        var now = clock.GetUtcNow();
        var previous = await repository.CurrentRentalAttemptAsync(proposalId, ct);
        if (firstOnly && previous is not null) return null;
        if (previous?.RentalProposal is { } proposal &&
            (proposal.ConsultationId != consultationId || proposal.Status is FarmMonitoring.Domain.Entities.ProposalStatus.WAITING_CUSTOMER_RESPONSE or FarmMonitoring.Domain.Entities.ProposalStatus.CANCELLED or FarmMonitoring.Domain.Entities.ProposalStatus.SUPERSEDED))
            throw new ConflictException("Phương án không còn chờ đặt cọc.");
        if (previous is not null && previous.Status != "SUCCEEDED")
        {
            var provider = await client.GetPaymentStatusAsync(previous.OrderCode, ct);
            await repository.ApplyReconciliationAsync(previous.OrderCode, provider, now, ct);
            previous = await repository.LatestRentalAttemptAsync(proposalId, ct);
            if (previous is { Status: "SUCCEEDED" }) return CheckoutView(previous);
            if (previous is { Status: "PENDING" } && previous.ExpiresAt > now && !string.IsNullOrWhiteSpace(previous.CheckoutUrl))
                return CheckoutView(previous);
            if (!IsInactiveUnpaid(provider, previous!.OrderCode, previous.PaymentLinkId, previous.AmountVnd) ||
                previous.Status is "RECONCILIATION_REQUIRED" or "CREATING")
                throw new ConflictException("PayOS chưa xác minh được giao dịch trước đó. Chưa tạo link mới.");
        }
        var (row, created) = await repository.ReserveRentalDepositAsync(consultationId, proposalId, actor, now, ct, firstOnly);
        if (!created) return CheckoutView(row);
        PayOsLinkResult link;
        try
        {
            var requestedExpiry = row.ExpiresAt;
            link = await client.CreatePaymentLinkAsync(row.OrderCode, row.AmountVnd, $"TCDT-{row.OrderCode}",
                row.PublicStatusToken!, requestedExpiry, ct);
            ValidateRentalLink(link, requestedExpiry, clock.GetUtcNow());
            await repository.SaveLinkAsync(row.OrderCode, link.PaymentLinkId, link.CheckoutUrl, link.QrCode,
                link.ExpiresAt == requestedExpiry ? null : link.ExpiresAt, ct);
            if (await repository.HasSupersededPaymentAsync(consultationId, ct))
            {
                await ProtectCurrentRentalCheckoutAsync(row.OrderCode, ct);
                throw new ConflictException("Cần đối soát khoản thanh toán của phương án đã thay thế.");
            }
        }
        catch
        {
            await repository.MarkUncertainAsync(row.OrderCode, CancellationToken.None);
            await repository.NotifyRentalLinkFailureAsync(consultationId, CancellationToken.None);
            throw;
        }
        if (rentalEmail is not null)
        {
            try
            {
                await rentalEmail.SendAsync(consultationId, proposalId, actor,
                    new(row.OrderCode, Guid.ParseExact(row.PublicStatusToken![..32], "N"), null), ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // A verified checkout stays valid if email delivery fails.
            }
        }
        return new(row.OrderCode, link.PaymentLinkId, link.CheckoutUrl, link.QrCode, "PENDING", link.ExpiresAt ?? row.ExpiresAt);
    }

    public async Task<PayOsCheckout> RentalDepositCheckoutViewAsync(int consultationId, int proposalId, CancellationToken ct)
    {
        _ = user.UserId ?? throw new AuthException("Vui lòng đăng nhập.");
        var row = await repository.LatestRentalAttemptAsync(proposalId, ct);
        if (row is null || row.RentalProposal?.ConsultationId != consultationId)
            throw new NotFoundException("Không tìm thấy giao dịch đặt cọc.");
        if (row.RentalProposal.Status == FarmMonitoring.Domain.Entities.ProposalStatus.SUPERSEDED ||
            await repository.HasSupersededPaymentAsync(consultationId, ct))
            return CheckoutView(row) with { CheckoutUrl = "", QrCode = "" };
        return CheckoutView(row);
    }

    public async Task TryCheckoutApprovedRentalAsync(int consultationId, CancellationToken ct)
    {
        if (ManualCheckoutOnly) return;
        var proposalId = await repository.FindApprovedRentalProposalIdAsync(consultationId, ct);
        if (proposalId is null || await repository.LatestRentalAttemptAsync(proposalId.Value, ct) is not null) return;
        await RecoverFirstRentalDepositAsync(consultationId, proposalId.Value,
            user.UserId ?? throw new AuthException("Vui lòng đăng nhập."), ct);
    }

    public async Task RecoverFirstRentalDepositAsync(int consultationId, int proposalId, int actor, CancellationToken ct)
    {
        if (ManualCheckoutOnly) return;
        try { await CheckoutRentalDepositAsync(consultationId, proposalId, actor, true, ct); }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Approval and stock reservation are already committed.
        }
    }

    public async Task TryCheckoutRentalDepositAsync(int consultationId, int proposalId, CancellationToken ct)
    {
        if (ManualCheckoutOnly) return;
        try { await CheckoutRentalDepositAsync(consultationId, proposalId, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { }
    }

    public async Task<PayOsCheckout?> ResumeRentalAsync(int consultationId, int proposalId, CancellationToken ct)
    {
        await ChangeRentalAsync(consultationId, proposalId, null, ct);
        if (ManualCheckoutOnly) return null;
        try { return await CheckoutRentalDepositAsync(consultationId, proposalId, ct); }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }

    public Task CancelRentalAsync(int consultationId, int proposalId, CancelRentalRequest request, CancellationToken ct)
    {
        var reason = request.Reason?.Trim();
        if (!request.CustomerDeclined || string.IsNullOrEmpty(reason) || reason.Length > 1000)
            throw new FluentValidation.ValidationException("Xác nhận khách không còn nhu cầu và nhập lý do hủy tối đa 1.000 ký tự.");
        return ChangeRentalAsync(consultationId, proposalId, reason, ct);
    }

    public Task<bool> CanRequestAdjustmentAsync(int id, int proposalId, CancellationToken ct) => repository.CanRequestRentalAdjustmentAsync(id, proposalId, ct);

    public Task RequestAdjustmentAsync(int id, int proposalId, RequestRentalAdjustment request, CancellationToken ct)
    {
        var reason = request.Reason?.Trim();
        if (!request.CustomerConfirmed || string.IsNullOrEmpty(reason) || reason.Length > 1000)
            throw new FluentValidation.ValidationException("Xác nhận khách muốn điều chỉnh và nhập nội dung tối đa 1.000 ký tự.");
        return ChangeRentalAsync(id, proposalId, null, ct, reason);
    }

    private async Task ChangeRentalAsync(int consultationId, int proposalId, string? cancellationReason, CancellationToken ct, string? adjustmentReason = null)
    {
        var actor = user.UserId ?? throw new AuthException("Vui lòng đăng nhập.");
        if (cancellationReason is null && await repository.HasSupersededPaymentAsync(consultationId, ct))
            throw new ConflictException("Cần đối soát khoản thanh toán của phương án đã thay thế.");
        var attempts = await repository.RentalLifecycleAttemptsAsync(consultationId, proposalId, cancellationReason is null && adjustmentReason is null, ct, adjustmentReason is not null);
        if (attempts.Length > 0 && !client.IsConfigured)
            throw new ConflictException("PayOS chưa được cấu hình để đối soát giao dịch.");
        var verified = new Dictionary<long, PayOsProviderStatus>();
        foreach (var attempt in attempts)
        {
            PayOsProviderStatus status;
            try
            {
                status = await VerifyRentalLinkAsync(client, attempt.OrderCode, attempt.PaymentLinkId,
                    attempt.AmountVnd, cancel: cancellationReason is not null || adjustmentReason is not null, ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                throw new ConflictException("Chưa thể xác minh trạng thái giao dịch đặt cọc với PayOS.");
            }
            if (status.Status == "Paid")
            {
                await repository.ApplyReconciliationAsync(attempt.OrderCode, status, clock.GetUtcNow(), ct);
                throw new ConflictException("PayOS ghi nhận thanh toán. Không thể thay đổi phương án.");
            }
            if (!IsInactiveUnpaid(status, attempt.OrderCode, attempt.PaymentLinkId, attempt.AmountVnd))
                throw new ConflictException("Giao dịch đặt cọc chưa được xác nhận là chưa thanh toán và hết hiệu lực.");
            verified.Add(attempt.OrderCode, status);
        }
        await repository.ChangeRentalLifecycleAsync(consultationId, proposalId, actor, cancellationReason, verified, clock.GetUtcNow(), ct, adjustmentReason);
    }

    public static async Task<PayOsProviderStatus?> TryReadInterruptedCheckoutAsync(IPayOsClient provider, long orderCode,
        long amount, CancellationToken ct)
    {
        try
        {
            var proof = await provider.GetPaymentStatusAsync(orderCode, ct);
            if (proof.OrderCode != orderCode || proof.AmountVnd != amount) return null;
            if (proof.Status == "Pending" && (string.IsNullOrWhiteSpace(proof.PaymentLinkId) ||
                !Uri.TryCreate(proof.CheckoutUrl, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps))
                return null;
            return proof;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    public static async Task<PayOsProviderStatus> VerifyRentalLinkAsync(IPayOsClient client, long order, string? link, long amount,
        bool cancel, CancellationToken ct)
    {
        var status = await client.GetPaymentStatusAsync(order, ct);
        if (cancel && status is { Status: "Pending", AmountPaid: 0 } && status.OrderCode == order &&
            status.AmountVnd == amount && !string.IsNullOrWhiteSpace(status.PaymentLinkId) &&
            (link is null || status.PaymentLinkId == link))
        {
            await client.CancelPaymentLinkAsync(order, ct);
            status = await client.GetPaymentStatusAsync(order, ct);
        }
        return status;
    }

    public static bool IsInactiveUnpaid(PayOsProviderStatus status, long order, string? link, long amount) =>
        status.OrderCode == order && status.AmountVnd == amount && status.AmountPaid == 0 &&
        (status.Status is "Expired" or "Cancelled" && !string.IsNullOrWhiteSpace(status.PaymentLinkId) &&
            (link is null || status.PaymentLinkId == link) ||
         status.Status == "Failed" && link is null && string.IsNullOrWhiteSpace(status.PaymentLinkId));

    private static PayOsCheckout CheckoutView(FarmMonitoring.Domain.Entities.PayOsTransaction row) =>
        new(row.OrderCode, row.PaymentLinkId ?? "", row.CheckoutUrl, row.QrCode ?? "", row.Status, row.ExpiresAt);

    public async Task<PayOsAck> WebhookAsync(string rawJson, CancellationToken ct)
    {
        var webhook = await client.VerifyWebhookAsync(rawJson, ct);
        if (webhook.OrderCode <= 0) return new(0, "Đã tiếp nhận yêu cầu đăng ký webhook.", null);
        var handled = await repository.ApplyVerifiedAsync(webhook, clock.GetUtcNow(), ct);
        if (handled && webhook.Success && webhook.Code == "00")
            await ProtectCurrentRentalCheckoutAsync(webhook.OrderCode, ct);
        // Unknown orders include PayOS's URL registration test callback and are safely acknowledged without creating receipts.
        return new(0, handled ? "Đã xử lý webhook." : "Đã tiếp nhận webhook.", null);
    }

    public async Task<PayOsTransactionView> StatusAsync(long orderCode, int actor, bool administrator, CancellationToken ct)
    {
        var row = await repository.FindAsync(orderCode, actor, administrator, ct) ?? throw new NotFoundException("Không tìm thấy giao dịch thanh toán.");
        return await PaymentViewAsync(row, ct);
    }

    public async Task<PayOsTransactionView> ReconcileAsync(long orderCode, int actor, CancellationToken ct)
    {
        var row = await repository.FindAsync(orderCode, actor, true, ct) ?? throw new NotFoundException("Không tìm thấy giao dịch thanh toán.");
        var provider = await client.GetPaymentStatusAsync(orderCode, ct);
        await repository.ApplyReconciliationAsync(orderCode, provider, clock.GetUtcNow(), ct);
        await ProtectCurrentRentalCheckoutAsync(orderCode, ct);
        var updated = await repository.FindAsync(orderCode, actor, true, ct) ?? row;
        return await PaymentViewAsync(updated, ct);
    }

    public async Task<string> PublicStatusAsync(string token, CancellationToken ct) =>
        await repository.GetPublicStatusAsync(token, ct) ?? throw new NotFoundException("Không tìm thấy trạng thái thanh toán.");

    private async Task ProtectCurrentRentalCheckoutAsync(long orderCode, CancellationToken ct)
    {
        if (await repository.FindBlockedRentalCheckoutAsync(orderCode, ct) is not { } candidate) return;
        try
        {
            var provider = await VerifyRentalLinkAsync(client, candidate.OrderCode, candidate.PaymentLinkId,
                candidate.AmountVnd, cancel: true, ct);
            if (provider.Status == "Paid")
                await repository.ApplyReconciliationAsync(candidate.OrderCode, provider, clock.GetUtcNow(), ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Keep the hold and block checkout while the provider outcome is uncertain.
        }
        await repository.MarkBlockedRentalCheckoutAsync(candidate.OrderCode, ct);
    }

    private async Task<PayOsTransactionView> PaymentViewAsync(FarmMonitoring.Domain.Entities.PayOsTransaction row, CancellationToken ct)
    {
        var view = View(row);
        if (row.RentalProposal is { } proposal &&
            (proposal.Status == FarmMonitoring.Domain.Entities.ProposalStatus.SUPERSEDED ||
             await repository.HasSupersededPaymentAsync(proposal.ConsultationId, ct)))
            return view with { CheckoutUrl = "", QrCode = null };
        return view;
    }

    private static PayOsTransactionView View(FarmMonitoring.Domain.Entities.PayOsTransaction x) =>
        new(x.OrderCode, x.PaymentLinkId, x.AmountVnd, x.Status, x.CheckoutUrl, x.QrCode, x.ExpiresAt, x.PaidAt, x.ProviderAmountVnd, x.ProviderCode, x.ProviderReference);
}
