using FarmMonitoring.Application.Common;

namespace FarmMonitoring.Application.Features.Rentals;

public static class SupplementRent
{
    public sealed record Price(int Months, int Days, int DaysInPartialMonth, long AmountVnd);

    public static Price Calculate(DateOnly start, DateOnly end, decimal monthly)
    {
        if (end < start || monthly < 0)
            throw new BusinessRuleException("Cần kỳ thuê còn hiệu lực và đơn giá hợp lệ.");
        var months = (end.Year - start.Year) * 12 + end.Month - start.Month;
        if (start.AddMonths(months) > end) months--;
        var boundary = start.AddMonths(months);
        var days = end.DayNumber - boundary.DayNumber;
        var denominator = days == 0 ? 0 : start.AddMonths(months + 1).DayNumber - boundary.DayNumber;
        var amount = decimal.Round(monthly * (months + (days == 0 ? 0m : (decimal)days / denominator)), 0,
            MidpointRounding.AwayFromZero);
        if (amount > 9_007_199_254_740_991)
            throw new BusinessRuleException("Tổng tiền thuê vượt giới hạn hệ thống.");
        return new(months, days, denominator, (long)amount);
    }

    public static DateOnly VietnamDate(DateTimeOffset value) => DateOnly.FromDateTime(value.ToOffset(TimeSpan.FromHours(7)).DateTime);
}
