namespace FarmMonitoring.Application.Common;

public static class Mf01Departure
{
    public const string Expired = "Đã đến hoặc quá giờ hẹn. Hãy thống nhất lịch mới với khách hàng.";

    public static bool IsExpired(DateTimeOffset now, DateTimeOffset appointment) => now >= appointment;

    public static bool IsAtRisk(DateTimeOffset now, DateTimeOffset expected, DateTimeOffset appointment) =>
        now > expected && !IsExpired(now, appointment);

    public static void RequireValid(DateTimeOffset now, DateTimeOffset appointment)
    {
        if (IsExpired(now, appointment)) throw new ConflictException(Expired);
    }
}
