namespace FarmMonitoring.Application.Common;

public sealed class AccessDeniedException(string message) : Exception(message)
{
    public static AccessDeniedException OutsideScope() => new("Bạn không có quyền truy cập tài nguyên này.");
}
