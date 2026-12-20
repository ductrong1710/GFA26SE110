using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FarmMonitoring.Application.Common;

namespace FarmMonitoring.Application.Features.Equipment;

public sealed partial class GatewayPairingService
{
    private static ECDsa ReadKey(string encoded, out string fingerprint)
    {
        var key = ECDsa.Create();
        try
        {
            var bytes = Convert.FromBase64String(encoded);
            if (bytes.Length != 91) throw new FormatException();
            key.ImportSubjectPublicKeyInfo(bytes, out var length);
            if (length != bytes.Length || key.ExportParameters(false).Curve.Oid.Value != ECCurve.NamedCurves.nistP256.Oid.Value ||
                !key.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(bytes))
                throw new FormatException();
            fingerprint = Convert.ToHexString(SHA256.HashData(bytes));
            return key;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            key.Dispose();
            throw AccessDeniedException.OutsideScope();
        }
    }

    public Task<PiChallenge> ChallengeAsync(PiHello input, CancellationToken ct)
    {
        using var key = ReadKey(input.PublicKey, out var fingerprint);
        return repository.ChallengeAsync(fingerprint, ct);
    }

    public Task<PiInstruction> AnnounceAsync(PiAnnouncement input, CancellationToken ct)
    {
        if (!Regex.IsMatch(input.BoardSerial, @"\A[0-9a-f]{16}\z") || input.BoardSerial == "0000000000000000" ||
            !Regex.IsMatch(input.Model, @"\ARaspberry Pi [A-Za-z0-9 .()+_-]{1,83}\z") ||
            !Regex.IsMatch(input.Challenge, @"\A[0-9A-F]{64}\z") ||
            !Regex.IsMatch(input.ProofHash, @"\A[0-9A-F]{64}\z"))
            throw AccessDeniedException.OutsideScope();
        using var key = ReadKey(input.PublicKey, out var fingerprint);
        var message = string.Join('\n', "SmartFarm-Pi-v1", input.Challenge, input.BoardSerial, input.Model,
            input.ProofHash, input.CanBlink ? "1" : "0", input.Shown?.ToString("D") ?? "");
        try
        {
            if (!key.VerifyData(Encoding.ASCII.GetBytes(message), Convert.FromBase64String(input.Signature),
                    HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
                throw AccessDeniedException.OutsideScope();
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            throw AccessDeniedException.OutsideScope();
        }
        return repository.AnnounceAsync(fingerprint, input, ct);
    }

    public Task<PiCandidate[]> DiscoveriesAsync(CancellationToken ct) => repository.DiscoveriesAsync(Admin, ct);

    public Task IdentifyAsync(int gatewayId, string fingerprint, PiIdentification device, CancellationToken ct) =>
        repository.IdentifyAsync(gatewayId, fingerprint, device, Admin, ct);

    public Task ConfirmAsync(int gatewayId, string fingerprint, PiConfirmation input, CancellationToken ct) =>
        repository.ConfirmAsync(gatewayId, fingerprint, input, Admin, ct);
}
