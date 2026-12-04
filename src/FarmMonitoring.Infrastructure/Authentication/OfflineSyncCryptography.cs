using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FarmMonitoring.Application.Features.Sync;
using FarmMonitoring.Infrastructure.Authentication;
using Microsoft.Extensions.Options;

namespace FarmMonitoring.Infrastructure.Authentication;

/// <summary>Domain-separated HMAC signatures for time anchors, grants and per-record proofs.</summary>
public sealed class OfflineSyncCryptography(IOptions<JwtOptions> options) : IOfflineSyncCryptography
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly byte[] master = Encoding.UTF8.GetBytes(options.Value.SecretKey);

    public string SignTimeAnchor(OfflineTimeAnchorClaims claims) => Sign(claims, "mf02/offline-time-anchor/v1");
    public bool TryReadTimeAnchor(string token, out OfflineTimeAnchorClaims claims) => TryRead(token, "mf02/offline-time-anchor/v1", out claims);
    public string SignGrant(OfflineGrantClaims claims) => Sign(claims, "mf02/offline-grant/v1");
    public bool TryReadGrant(string token, out OfflineGrantClaims claims) => TryRead(token, "mf02/offline-grant/v1", out claims);

    public string DeriveProofKey(Guid grantId, string keyNonce)
    {
        var input = Encoding.UTF8.GetBytes($"{grantId:N}\n{keyNonce}");
        return Base64Url(HMACSHA256.HashData(DeriveKey("mf02/offline-proof-key/v1"), input));
    }

    public string SignProof(string proofKey, OfflineProofInput input) =>
        Base64Url(HMACSHA256.HashData(FromBase64Url(proofKey), CanonicalProof(input)));

    public bool VerifyProof(string proofKey, OfflineProofInput input, string proof)
    {
        if (string.IsNullOrWhiteSpace(proof)) return false;
        try
        {
            var supplied = FromBase64Url(proof);
            var expected = HMACSHA256.HashData(FromBase64Url(proofKey), CanonicalProof(input));
            return supplied.Length == expected.Length && CryptographicOperations.FixedTimeEquals(supplied, expected);
        }
        catch (FormatException) { return false; }
    }

    private string Sign<T>(T claims, string purpose)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(claims, JsonOptions);
        var payload = Base64Url(body);
        var signature = HMACSHA256.HashData(DeriveKey(purpose), Encoding.ASCII.GetBytes(payload));
        return payload + "." + Base64Url(signature);
    }

    private bool TryRead<T>(string token, string purpose, out T claims)
    {
        claims = default!;
        if (string.IsNullOrWhiteSpace(token) || token.Length > 16_384) return false;
        var pieces = token.Split('.');
        if (pieces.Length != 2) return false;
        try
        {
            var supplied = FromBase64Url(pieces[1]);
            var expected = HMACSHA256.HashData(DeriveKey(purpose), Encoding.ASCII.GetBytes(pieces[0]));
            if (supplied.Length != expected.Length || !CryptographicOperations.FixedTimeEquals(supplied, expected)) return false;
            claims = JsonSerializer.Deserialize<T>(FromBase64Url(pieces[0]), JsonOptions)!;
            return claims is not null;
        }
        catch (Exception ex) when (ex is FormatException or JsonException) { return false; }
    }

    private byte[] DeriveKey(string purpose) => HMACSHA256.HashData(master, Encoding.UTF8.GetBytes(purpose));

    private static byte[] CanonicalProof(OfflineProofInput input)
    {
        var fields = new[]
        {
            "MF02-OFFLINE-PROOF-V1", input.GrantId.ToString("N"),
            input.GatewayId.ToString(CultureInfo.InvariantCulture), input.MissionId.ToString(CultureInfo.InvariantCulture),
            input.BootSessionId.ToString("N"), input.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture),
            input.ObservedRoundTripMilliseconds.ToString(CultureInfo.InvariantCulture), input.SensorNodeCode,
            input.ChannelCode, input.SourceRecordKey,
            input.Value.ToString("G29", CultureInfo.InvariantCulture),
            input.MeasuredAt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture)
        };
        return Encoding.UTF8.GetBytes(string.Join('|', fields.Select(x => Base64Url(Encoding.UTF8.GetBytes(x)))));
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        padded += new string('=', (4 - padded.Length % 4) % 4);
        return Convert.FromBase64String(padded);
    }
}
