namespace FarmMonitoring.Domain.Entities;

public enum ZoneExpansionStatus { Survey, EstimatedQuote, QuoteClosed, Installation, FinalQuote, AwaitingPayment, Paid, Activated, Exception, ContractExpired }
public enum ZoneExpansionQuoteKind { Estimate, Final }

public sealed class RentalZoneExpansion
{
    public int Id { get; set; }
    public int ConsultationId { get; set; }
    public Consultation Consultation { get; set; } = null!;
    public int ElectronicRentalId { get; set; }
    public ElectronicRental Rental { get; set; } = null!;
    public int? ProposalId { get; set; }
    public DeviceProposal? Proposal { get; set; }
    public int? ZoneId { get; set; }
    public Zone? Zone { get; set; }
    public int? AcceptanceId { get; set; }
    public InstallationAcceptance? Acceptance { get; set; }
    public int RequestedMonths { get; set; }
    public int RequestedDays { get; set; }
    public string ZoneName { get; set; } = "";
    public ZoneExpansionStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ActivatedAt { get; set; }
    public DateTimeOffset? WarrantyEndsAt { get; set; }
    public string? Note { get; set; }
}

public sealed class RentalZoneExpansionQuote
{
    public int Id { get; set; }
    public int ExpansionId { get; set; }
    public RentalZoneExpansion Expansion { get; set; } = null!;
    public ZoneExpansionQuoteKind Kind { get; set; }
    public int Version { get; set; }
    public int ProposalId { get; set; }
    public int? HoldId { get; set; }
    public int? AcceptanceId { get; set; }
    public int TermsVersionId { get; set; }
    public DateOnly RentDate { get; set; }
    public long AmountVnd { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public string SnapshotJson { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public int? AcceptedById { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public string? Consent { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public byte[]? AppendixPdf { get; set; }
    public string? AppendixSha256 { get; set; }
}
