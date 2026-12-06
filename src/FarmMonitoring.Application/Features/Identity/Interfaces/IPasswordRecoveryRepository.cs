using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Interfaces;

public interface IPasswordRecoveryRepository
{
    Task<int?> IssueAsync(User user, string hash, TimeSpan deliveryTimeout, CancellationToken ct);
    Task<User?> FindResetAsync(string hash, CancellationToken ct);
    Task<bool> RedeemCodeAsync(User user, string hash, Func<User, string> hashNewPassword, CancellationToken ct);
    Task<bool> ReplaceAsync(User user, string passwordHash, string? resetHash, CancellationToken ct);
}

public interface IRecoveryCodeHasher
{
    string Hash(User user, string code);
}
