using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using Microsoft.Extensions.Options;

namespace FarmMonitoring.Infrastructure.Authentication;

public sealed class RecoveryCodeHasher(IOptions<JwtOptions> options) : IRecoveryCodeHasher
{
    private readonly byte[] key = HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.Value.SecretKey),
        "SmartFarm/password-recovery-code/v1"u8);

    public string Hash(User user, string code) => Convert.ToHexString(HMACSHA256.HashData(key,
        Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{user.Id}\n{user.Email}\n{code}"))));
}
