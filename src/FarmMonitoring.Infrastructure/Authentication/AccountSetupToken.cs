using System.Security.Cryptography;
using System.Text;
using FarmMonitoring.Application.Features.Auth;
using FarmMonitoring.Domain.Entities;
using Microsoft.Extensions.Options;

namespace FarmMonitoring.Infrastructure.Authentication;

public sealed class AccountSetupToken(IOptions<JwtOptions> options) : IAccountSetupToken
{
    public string Create(User user)
    {
        var key = HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.Value.SecretKey), "SmartFarm/account-setup/v1"u8);
        return Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{user.Email}\n{user.PasswordHash}")));
    }
}
