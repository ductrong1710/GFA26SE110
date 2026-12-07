namespace FarmMonitoring.Application.Features.Rentals;

public sealed record RentalExceptionEvidence(string Status, string? Reason, DateTimeOffset TermStartsAt, DateTimeOffset TermEndsAt,
    int? ZoneId, int? InstallationJobId, DateTimeOffset? ActivatedAt, RentalExceptionAcceptance? Acceptance,
    RentalExceptionQuote[] Quotes, RentalExceptionPayment[] Payments, RentalExceptionHold[] Holds,
    RentalExceptionSerial[] Serials, bool CanRetryActivation, string RetryCondition);

public sealed record RentalExceptionQuote(string Kind, int Version, string Sha256, long AmountVnd,
    DateTimeOffset ExpiresAt, DateTimeOffset? AcceptedAt, int? HoldId, DateTimeOffset? DeclinedAt = null, string? DeclineReason = null);
public sealed record RentalExceptionPayment(string OrderCode, string Kind, int QuoteVersion, string Status,
    string? LinkId, string? ProviderReference, long AmountVnd, long? VerifiedAmountVnd, DateTimeOffset ExpiresAt,
    DateTimeOffset? PaidAt, DateTimeOffset? WebhookReceivedAt, DateTimeOffset? VerifiedAt);
public sealed record RentalExceptionHoldLine(string? Sku, int Quantity);
public sealed record RentalExceptionHold(int Id, string Status, DateTimeOffset? ExpiresAt, DateTimeOffset? ConfirmedAt,
    DateTimeOffset? ReleasedAt, string? ReleaseReason, RentalExceptionHoldLine[] Lines);
public sealed record RentalExceptionSerial(int StockSerialId, string Serial, string? Sku, string StockStatus, DateTimeOffset? IssuedAt,
    DateTimeOffset? InstalledAt, DateTimeOffset? SetupReleasedAt, DateTimeOffset? TripReturnedAt,
    DateTimeOffset? HqReceivedAt, DateTimeOffset? EntitlementRecordedAt);
public sealed record RentalExceptionAcceptance(int Id, string Outcome, int ReportRevision, DateTimeOffset? DecidedAt);
