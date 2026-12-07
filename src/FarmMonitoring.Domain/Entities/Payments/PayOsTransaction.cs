namespace FarmMonitoring.Domain.Entities;

public sealed class PayOsTransaction
{
    public long Id { get; set; }
    public long OrderCode { get; set; }
    public string PaymentType { get; set; } = "SITE_VISIT";
    public string? PublicStatusToken { get; set; }
    public string? PaymentLinkId { get; set; }
    public int? ProposalId { get; set; }
    public int? RentalProposalId { get; set; }
    public int? RentalStockHoldId { get; set; }
    public int? ElectronicRentalId { get; set; }
    public int? RentalSupplementQuoteId { get; set; }
    public int? RentalSupplementFinalQuoteId { get; set; }
    public int? ZoneExpansionQuoteId { get; set; }
    public int? RentalRenewalId { get; set; }
    public int? CropConversionId { get; set; }
    public string? CropConversionResultHash { get; set; }
    public ElectronicRental? ElectronicRental { get; set; }
    public long AmountVnd { get; set; }
    public string CheckoutUrl { get; set; } = "";
    public string? QrCode { get; set; }
    public string Status { get; set; } = "CREATING";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RentalReminderAt { get; set; }
    public DateTimeOffset? RentalExpiryNotifiedAt { get; set; }
    public DateTimeOffset? LatePaymentNoticeAt { get; set; }
    public DateTimeOffset? PaidAt { get; set; }
    public DateTimeOffset? VerifiedAt { get; set; }
    public DateTimeOffset? WebhookReceivedAt { get; set; }
    public string? ProviderReference { get; set; }
    public string? ProviderPaymentLinkId { get; set; }
    public string? ProviderCode { get; set; }
    public long? ProviderAmountVnd { get; set; }
    public string? ProviderTransactionDateTime { get; set; }
    public int CreatedBy { get; set; }
    public SiteVisitProposal Proposal { get; set; } = null!;
    public DeviceProposal? RentalProposal { get; set; }
}
