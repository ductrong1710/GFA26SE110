using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Features.Equipment;

public sealed partial class GatewayPairingService(IGatewayPairingRepository repository, ICurrentUser actor, TimeProvider clock)
{
    private int Admin => actor.UserId ?? throw AccessDeniedException.OutsideScope();

    public Task<PairingStatus[]> ListAsync(CancellationToken ct) => repository.ListAsync(clock.GetUtcNow(), ct);

    public async Task<PairingInvitation> CreateAsync(int gatewayId, PairingDevice device, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var draft = new GatewayPairingDraft(Guid.NewGuid(), gatewayId, Admin, Hash(ticket),
            now, now.AddHours(1), device.GatewayCode, device.SerialNumber);
        await repository.CreateAsync(draft, ct);
        return new(draft.Id, ticket, draft.ExpiresAt);
    }

    public Task ReviewAsync(int gatewayId, Guid id, PairingApproval? approval, CancellationToken ct) =>
        repository.ReviewAsync(gatewayId, id, Admin, approval, ct);

    public Task<PairingDelivery> PollAsync(Guid id, PairingPoll poll, CancellationToken ct)
    {
        if (!Regex.IsMatch(poll.Proof ?? "", @"\A[0-9a-f]{64}\z") ||
            !Regex.IsMatch(poll.BoardSerial ?? "", @"\A[0-9a-f]{16}\z") || poll.BoardSerial == "0000000000000000" ||
            poll.Ticket is not null && !Regex.IsMatch(poll.Ticket, @"\A[0-9A-F]{64}\z") ||
            poll.ReceivedKey is not null && !Regex.IsMatch(poll.ReceivedKey, @"\A[A-Za-z0-9_-]{43}\z"))
            throw AccessDeniedException.OutsideScope();
        return repository.PollAsync(id, poll, ct);
    }

    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(value)));

    public static bool Matches(string expected, string actual) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(actual));

    // A fresh server nonce plus the private, device-generated 256-bit proof permits
    // identical delivery retries without persisting the API key or the device proof.
    public static string DeliveryKey(GatewayPairing request, string proof) =>
        Convert.ToBase64String(HMACSHA256.HashData(Convert.FromHexString(proof), request.DeliverySalt!))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
