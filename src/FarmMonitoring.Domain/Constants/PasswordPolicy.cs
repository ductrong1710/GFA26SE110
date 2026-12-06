namespace FarmMonitoring.Domain.Constants;

public static class PasswordPolicy
{
    public const int MinimumLength = 6;
    public const int MaximumLength = 1024;

    public static string MinimumLengthMessage => $"Mật khẩu phải có ít nhất {MinimumLength} ký tự.";
    public static string LengthMessage => $"Mật khẩu phải có từ {MinimumLength} đến {MaximumLength} ký tự.";
}
