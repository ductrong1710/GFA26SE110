namespace FarmMonitoring.Domain.Entities;

public enum RentalRenewalStatus
{
    PendingAdminApproval, PendingOwnerConfirmation, PendingPayment, PaymentReconciliation,
    Completed, Rejected, Cancelled, PaymentException
}

public sealed class RentalRenewal
{
    public int Id { get; set; }
    public int ElectronicRentalId { get; set; }
    public int RentalZoneId { get; set; }
    public ElectronicRentalZone RentalZone { get; set; } = null!;
    public int OwnerId { get; set; }
    public int CreatedById { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset OldEndsAt { get; set; }
    public int Months { get; set; }
    public int Days { get; set; }
    public bool Assisted { get; set; }
    public RentalRenewalStatus Status { get; set; }
    public int QuoteVersion { get; set; } = 1;
    public string QuoteJson { get; set; } = "";
    public string QuoteHash { get; set; } = "";
    public long AmountVnd { get; set; }
    public DateTimeOffset? DeadlineAt { get; set; }
    public int? ReviewedById { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
    public DateTimeOffset? OwnerConfirmedAt { get; set; }
    public string? AssistedReason { get; set; }
    public string? Issue { get; set; }
    public DateTimeOffset? CancellationRequestedAt { get; set; }
    public int? ResolvedById { get; set; }
    public string? ResolutionNote { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public DateTimeOffset? EffectiveFrom { get; set; }
    public DateTimeOffset? EffectiveUntil { get; set; }
    public byte[]? AppendixPdf { get; set; }
    public string? AppendixHash { get; set; }
}

public sealed class RentalRenewalReminder
{
    public int RentalZoneId { get; set; }
    public DateTimeOffset EndsAt { get; set; }
    public int RecipientId { get; set; }
}
