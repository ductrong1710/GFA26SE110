namespace FarmMonitoring.Application.Features.Equipment;

public sealed record PairingInvitation(Guid PairingId, string Ticket, DateTimeOffset ExpiresAt);
public sealed record PairingStatus(Guid Id, int GatewayId, string GatewayCode, string SerialNumber,
    string Status, string? BoardSerial, DateTimeOffset? SeenAt, DateTimeOffset ExpiresAt, bool RePair);
public sealed record PairingApproval(string BoardSerial, string GatewayCode, string SerialNumber);
public sealed record PairingPoll(string Proof, string BoardSerial, string? Ticket = null, string? ReceivedKey = null);
public sealed record PairingDelivery(string Status, int GatewayId, string GatewayCode, string? ApiKey = null);

public interface IGatewayPairingRepository
{
    Task<PiChallenge> ChallengeAsync(string fingerprint, CancellationToken ct);
    Task<PiInstruction> AnnounceAsync(string fingerprint, PiAnnouncement input, CancellationToken ct);
    Task<PiCandidate[]> DiscoveriesAsync(int actor, CancellationToken ct);
    Task IdentifyAsync(int gatewayId, string fingerprint, PiIdentification device, int actor, CancellationToken ct);
    Task ConfirmAsync(int gatewayId, string fingerprint, PiConfirmation input, int actor, CancellationToken ct);
    Task<PairingStatus[]> ListAsync(DateTimeOffset now, CancellationToken ct);
    Task CreateAsync(GatewayPairingDraft draft, CancellationToken ct);
    Task ReviewAsync(int gatewayId, Guid id, int actor, PairingApproval? approval, CancellationToken ct);
    Task<PairingDelivery> PollAsync(Guid id, PairingPoll poll, CancellationToken ct);
}

public sealed record GatewayPairingDraft(Guid Id, int GatewayId, int Actor, string TicketHash,
    DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, string GatewayCode, string SerialNumber);
public sealed record PairingDevice(string GatewayCode, string SerialNumber);
