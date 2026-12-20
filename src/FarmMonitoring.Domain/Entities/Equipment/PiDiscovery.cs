namespace FarmMonitoring.Domain.Entities;

// A discovery is not a registered gateway and cannot authenticate to device APIs.
public sealed class PiDiscovery
{
    public string Fingerprint { get; set; } = "";
    public string? Challenge { get; set; }
    public DateTimeOffset ChallengeUntil { get; set; }
    public string? BoardSerial { get; set; }
    public string? Model { get; set; }
    public int? PreviousCredentialId { get; set; }
    public bool? PreviousCredentialActive { get; set; }
    public string? ProofHash { get; set; }
    public bool CanBlink { get; set; }
    public DateTimeOffset? SeenAt { get; set; }
    public Guid? VerificationId { get; set; }
    public int? VerifiedBy { get; set; }
    public int? TargetId { get; set; }
    public string? Pattern { get; set; }
    public DateTimeOffset? VerifyUntil { get; set; }
    public bool Shown { get; set; }
    public Guid? PairingId { get; set; }
    public GatewayPairing? Pairing { get; set; }
}
