namespace FarmMonitoring.Domain.Entities;

public enum RentalSupplementStatus { Submitted, Returned, Quoted, WaitingServicePayment, ReadyForInstallation, WaitingRentalConfirmation, WaitingRentalPayment, Finalizing, Rejected, Cancelled, Activated, Exception }

public sealed class RentalSupplement
{
    public int Id { get; set; }
    public int RentalZoneId { get; set; }
    public ElectronicRentalZone RentalZone { get; set; } = null!;
    public int OwnerId { get; set; }
    public RentalSupplementStatus Status { get; set; }
    public int Revision { get; set; } = 1;
    public string? ReviewReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public int? AcceptanceId { get; set; }
    public DateTimeOffset? ActivatedAt { get; set; }
    public DateTimeOffset? WarrantyEndsAt { get; set; }
    public List<RentalSupplementLine> Lines { get; set; } = [];
    public List<RentalSupplementQuote> Quotes { get; set; } = [];
    public List<RentalSupplementFinalQuote> FinalQuotes { get; set; } = [];
}

public sealed class RentalSupplementLine
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public int ProductId { get; set; }
    public PublicContent Product { get; set; } = null!;
    public int Quantity { get; set; }
}

public sealed class RentalSupplementQuote
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public int Version { get; set; }
    public int HoldId { get; set; }
    public RentalStockHold Hold { get; set; } = null!;
    public int TermsVersionId { get; set; }
    public RentalTermsVersion TermsVersion { get; set; } = null!;
    public string SnapshotJson { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public int? AcceptedById { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public string? Consent { get; set; }
    public int? DeclinedById { get; set; }
    public DateTimeOffset? DeclinedAt { get; set; }
    public string? DeclineReason { get; set; }
}

public sealed class RentalSupplementFinalQuote
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public int Version { get; set; }
    public int AcceptanceId { get; set; }
    public DateOnly RentDate { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public long AmountVnd { get; set; }
    public string SnapshotJson { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public int? AcceptedById { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public string? Consent { get; set; }
    public byte[]? ConfirmationPdf { get; set; }
    public string? PdfSha256 { get; set; }
}
