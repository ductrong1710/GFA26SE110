namespace FarmMonitoring.Application.Interfaces;

public sealed record SendRentalPaymentEmail(long OrderCode, Guid RequestId, int? ExpectedLastAttemptId, bool ConfirmUncertain = false);
public sealed record RentalEmailAttempt(int Id, long OrderCode, string Recipient, string AdminName, string Status,
    DateTimeOffset RequestedAt, DateTimeOffset? SentAt, string? Error);
public sealed record RentalEmailOverview(string? Recipient, bool CanSend, string? DisabledReason,
    string Status, int SuccessCount, RentalEmailAttempt? Latest, IReadOnlyList<RentalEmailAttempt> History);

public interface IRentalPaymentEmailService
{
    Task<RentalEmailOverview> GetAsync(int consultationId, int proposalId, CancellationToken ct);
    Task<RentalEmailAttempt> SendAsync(int consultationId, int proposalId, int adminId, SendRentalPaymentEmail request, CancellationToken ct);
}