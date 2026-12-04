using System.Text;

namespace FarmMonitoring.Infrastructure.Authentication;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public string Issuer { get; set; } = "";
    public string Audience { get; set; } = "";
    public string SecretKey { get; set; } = "";
    public int AccessTokenExpirationMinutes { get; set; } = 15;
    public int RefreshTokenExpirationDays { get; set; } = 7;

    public bool IsValid() => !string.IsNullOrWhiteSpace(Issuer) && !string.IsNullOrWhiteSpace(Audience)
        && !string.IsNullOrWhiteSpace(SecretKey) && Encoding.UTF8.GetByteCount(SecretKey) >= 32
        // Reject the previously published sample signing key in every environment.
        && Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(SecretKey))) != "8E04784DC80FE5B5BA71F97348768DE43D5E40D0CBCF3D74F54BE5F1AA957DEA"
        && AccessTokenExpirationMinutes is >= 1 and <= 60
        && RefreshTokenExpirationDays is >= 1 and <= 90;
}
