using System.Security.Cryptography;
using System.Text;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Features.Auth;

public interface IAccountSetupToken
{
    string Create(User user);
}

public sealed class AccountProvisioning(IPasswordService passwords, IAccountSetupToken tokens)
{
    public void Prepare(User user)
    {
        user.PasswordHash = passwords.Hash(user, Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)));
        user.PasswordResetHash = Hash(tokens.Create(user));
        user.PasswordResetExpiresAt = user.CreatedAt.AddHours(24);
        user.Notifications.Add(new Notification
        {
            Channel = NotificationChannel.EMAIL, EmailKind = NotificationEmailKind.ACCOUNT_SETUP,
            Subject = AccountEmailTemplates.SetupSubject, Message = "Gửi liên kết thiết lập mật khẩu cho tài khoản mới.",
            CreatedAt = user.CreatedAt, Status = NotificationStatus.PENDING, EmailAttempts = 0
        });
    }

    internal static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
