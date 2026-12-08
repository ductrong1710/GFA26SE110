using System.Globalization;
using System.Security.Cryptography;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Application.Features.Alerts;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Auth;

public sealed record ForgotPasswordRequest(string Email);
public sealed record ResetPasswordRequest(string Token, string NewPassword, string? Email = null);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed class PasswordRecoveryService(IAuthRepository users, IPasswordRecoveryRepository recovery,
    IPasswordService passwords, IEmailSender sender, EmailDeliverySettings email, IPasswordResetQueue queue,
    IEmailDeliveryRepository deliveries, TimeProvider clock, IRecoveryCodeHasher recoveryCodes)
{
    private const string InvalidReset = "Mã khôi phục không hợp lệ, đã hết hạn hoặc đã được sử dụng.";

    private static void NewPassword(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length is < PasswordPolicy.MinimumLength or > PasswordPolicy.MaximumLength)
            throw new ValidationException(PasswordPolicy.LengthMessage);
    }

    public Task ForgotAsync(ForgotPasswordRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || request.Email.Length > 255 ||
            !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(request.Email.Trim()))
            throw new ValidationException("Vui lòng nhập email hợp lệ.");
        ct.ThrowIfCancellationRequested();
        queue.Enqueue(request.Email.Trim().ToLowerInvariant());
        return Task.CompletedTask;
    }

    // Called in a background scope: HTTP timing never depends on account eligibility or SMTP.
    public async Task DeliverResetAsync(string normalizedEmail, CancellationToken ct)
    {
        var user = await users.GetUserByEmailAsync(normalizedEmail, ct);
        if (user is null || !user.IsActive || !email.Enabled) return;
        string code;
        string hash;
        do
        {
            code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
            hash = recoveryCodes.Hash(user, code);
        } while (hash == user.PasswordResetHash);
        var duration = TimeSpan.FromSeconds(email.TimeoutSeconds);
        if (await recovery.IssueAsync(user, hash, duration, ct) is not int deliveryId) return;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(duration);
        try
        {
            await sender.SendAsync(AccountEmailTemplates.Recovery(deliveryId, user.Email, user.FullName, code, clock.GetUtcNow().Year), timeout.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            await deliveries.FinishAccountEmailAsync(deliveryId, NotificationStatus.FAILED, clock.GetUtcNow(),
                "Chưa thể xác nhận việc gửi email khôi phục mật khẩu.", 1, null, ct);
            throw;
        }
        await deliveries.FinishAccountEmailAsync(deliveryId, NotificationStatus.SENT, clock.GetUtcNow(), null, 1, null, ct);
    }

    public async Task ResetAsync(ResetPasswordRequest request, CancellationToken ct)
    {
        NewPassword(request.NewPassword);
        if (request.Token is { Length: 6 } code && code.All(char.IsAsciiDigit))
        {
            var emailAddress = request.Email?.Trim();
            if (emailAddress is null || emailAddress.Length > 255 ||
                !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(emailAddress))
                throw new ValidationException(InvalidReset);

            var account = await users.GetUserByEmailAsync(emailAddress.ToLowerInvariant(), ct);
            if (account is null || !await recovery.RedeemCodeAsync(account, recoveryCodes.Hash(account, code),
                user => passwords.Hash(user, request.NewPassword), ct))
                throw new ValidationException(InvalidReset);
            return;
        }

        if (request.Token is null || request.Token.Length != 64 || !request.Token.All(Uri.IsHexDigit))
            throw new ValidationException(InvalidReset);
        var hash = AccountProvisioning.Hash(request.Token.ToUpperInvariant());
        var user = await recovery.FindResetAsync(hash, ct);
        if (user is null || !await recovery.ReplaceAsync(user, passwords.Hash(user, request.NewPassword), hash, ct))
            throw new ValidationException(InvalidReset);
    }

    public async Task ChangeAsync(int userId, ChangePasswordRequest request, CancellationToken ct)
    {
        NewPassword(request.NewPassword);
        if (string.IsNullOrEmpty(request.CurrentPassword) || request.CurrentPassword.Length > PasswordPolicy.MaximumLength)
            throw new ValidationException("Vui lòng nhập mật khẩu hiện tại.");
        var user = await users.GetUserByIdAsync(userId, ct);
        if (user is null || !user.IsActive || !passwords.Verify(user, request.CurrentPassword).Succeeded ||
            !await recovery.ReplaceAsync(user, passwords.Hash(user, request.NewPassword), null, ct))
            throw new ValidationException("Mật khẩu hiện tại không đúng hoặc tài khoản đã thay đổi.");
    }
}
