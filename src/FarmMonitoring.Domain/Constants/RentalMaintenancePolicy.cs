namespace FarmMonitoring.Domain.Constants;

public static class RentalMaintenancePolicy
{
    public const int IntervalMonths = 3;
    public const int ReminderDays = 7;
    public const int MaximumRentalMonths = 12;
    public const string Description = "Bảo trì theo hợp đồng thuê: mỗi 3 tháng, thông báo trước 7 ngày.";

    // Anchor every occurrence to the original Vietnam rental date, including month ends.
    public static DateTimeOffset NextAfter(DateTimeOffset startAt, DateTimeOffset after)
    {
        var start = startAt.ToOffset(TimeSpan.FromHours(7));
        var local = after.ToOffset(TimeSpan.FromHours(7));
        var months = Math.Max(IntervalMonths, ((local.Year - start.Year) * 12 + local.Month - start.Month) / IntervalMonths * IntervalMonths);
        var due = start.AddMonths(months);
        if (due <= after) due = start.AddMonths(months + IntervalMonths);
        return due.ToUniversalTime();
    }
}
