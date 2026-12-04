namespace FarmMonitoring.Domain.Entities;

public sealed class RentalPaymentEmail
{
    public int Id { get; set; }
    public long PayOsTransactionId { get; init; }
    public Guid RequestId { get; init; }
    public string Recipient { get; init; } = "";
    public int AdminId { get; init; }
    public DateTimeOffset RequestedAt { get; init; }
    public DateTimeOffset ResolveAfter { get; init; }
    public string Status { get; set; } = "SENDING";
    public DateTimeOffset? SentAt { get; set; }
    public string? Error { get; set; }
}