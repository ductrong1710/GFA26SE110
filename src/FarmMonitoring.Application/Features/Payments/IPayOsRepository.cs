using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;

namespace FarmMonitoring.Application.Interfaces;

public sealed record PayOsPublicReceipt(long OrderCode, long AmountVnd, string PaymentType, DateTimeOffset? PaidAt);

public interface IPayOsRepository
{
    Task<PagedResult<PaymentListItem>> ListPaymentsAsync(PaymentListQuery query, CancellationToken ct) =>
        throw new NotSupportedException();
    Task<(PayOsTransaction Transaction, bool Created)> ReserveAsync(int consultationId, int revision, int actor, DateTimeOffset now, CancellationToken ct);
    Task<int?> FindApprovedRentalProposalIdAsync(int consultationId, CancellationToken ct);
    Task<(PayOsTransaction Transaction, bool Created)> ReserveRentalDepositAsync(int consultationId, int proposalId, int actor, DateTimeOffset now, CancellationToken ct, bool firstOnly = false);
    Task<PayOsTransaction?> CurrentRentalAttemptAsync(int proposalId, CancellationToken ct) => LatestRentalAttemptAsync(proposalId, ct);
    Task<PayOsTransaction[]> RentalLifecycleAttemptsAsync(int consultationId, int proposalId, bool resume, CancellationToken ct, bool adjustment = false) =>
        throw new NotSupportedException();
    Task ChangeRentalLifecycleAsync(int consultationId, int proposalId, int actor, string? cancellationReason,
        IReadOnlyDictionary<long, PayOsProviderStatus> verified, DateTimeOffset now, CancellationToken ct, string? adjustmentReason = null) =>
        throw new NotSupportedException();
    Task<bool> CanRequestRentalAdjustmentAsync(int consultationId, int proposalId, CancellationToken ct) => Task.FromResult(false);
    Task<bool> HasSupersededPaymentAsync(int consultationId, CancellationToken ct) => Task.FromResult(false);
    Task<PayOsTransaction?> FindBlockedRentalCheckoutAsync(long orderCode, CancellationToken ct) => Task.FromResult<PayOsTransaction?>(null);
    Task MarkBlockedRentalCheckoutAsync(long orderCode, CancellationToken ct) => Task.CompletedTask;
    Task NotifyRentalLinkFailureAsync(int consultationId, CancellationToken ct);
    Task RecordDepositConfigurationFailureAsync(int consultationId, int proposalId, DateTimeOffset now, CancellationToken ct) =>
        NotifyRentalLinkFailureAsync(consultationId, ct);
    Task<PayOsTransaction?> LatestRentalAttemptAsync(int proposalId, CancellationToken ct);
    Task SaveLinkAsync(long orderCode, string paymentLinkId, string checkoutUrl, string qrCode, DateTimeOffset? expiresAt, CancellationToken ct);
    Task MarkUncertainAsync(long orderCode, CancellationToken ct);
    Task<PayOsTransaction?> FindAsync(long orderCode, int actor, bool administrator, CancellationToken ct);
    Task<string?> GetPublicStatusAsync(string token, CancellationToken ct);
    Task<PayOsPublicReceipt?> GetPublicReceiptAsync(string token, CancellationToken ct);
    Task<bool> ApplyVerifiedAsync(PayOsVerifiedWebhook webhook, DateTimeOffset verifiedAt, CancellationToken ct);
    Task ApplyReconciliationAsync(long orderCode, PayOsProviderStatus status, DateTimeOffset verifiedAt, CancellationToken ct);
}
