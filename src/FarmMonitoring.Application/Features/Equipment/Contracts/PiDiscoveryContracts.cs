namespace FarmMonitoring.Application.Features.Equipment;

public sealed record PiHello(string PublicKey);
public sealed record PiChallenge(string Challenge);
public sealed record PiAnnouncement(string PublicKey, string Challenge, string BoardSerial, string Model,
    string ProofHash, bool CanBlink, Guid? Shown, string Signature);
public sealed record PiIdentification(string GatewayCode, string SerialNumber, bool RePair = false);
public sealed record PiInstruction(string Status, Guid? VerificationId = null, string? Pattern = null,
    Guid? PairingId = null, int? GatewayId = null, string? GatewayCode = null);
public sealed record PiCandidate(string Fingerprint, string BoardSerial, string Model, DateTimeOffset SeenAt,
    bool CanBlink, Guid? VerificationId, int? TargetId, bool Shown, DateTimeOffset? VerifyUntil, bool RePair, int? BoundGatewayId);
public sealed record PiConfirmation(string GatewayCode, string SerialNumber, string BoardSerial,
    Guid VerificationId, string Pattern, bool RePair = false);
