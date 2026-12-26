namespace FarmMonitoring.Domain.Entities;

public sealed class GatewayPairing
{
    public Guid Id { get; set; }
    public int GatewayId { get; set; }
    public string GatewayCode { get; set; } = "";
    public string SerialNumber { get; set; } = "";
    public int CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public string? InvitationHash { get; set; }
    public int? PreviousCredentialId { get; set; }
    public bool? PreviousCredentialActive { get; set; }
    public string? ProofHash { get; set; }
    public string? BoardSerial { get; set; }
    public DateTimeOffset? SeenAt { get; set; }
    public int? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public byte[]? DeliverySalt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public int? ClosedBy { get; set; }
    public int? CredentialId { get; set; }
}
