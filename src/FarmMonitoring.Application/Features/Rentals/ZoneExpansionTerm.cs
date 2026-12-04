using FarmMonitoring.Application.Common;

namespace FarmMonitoring.Application.Features.Rentals;

public static class ZoneExpansionTerm
{
    public sealed record Term(DateOnly Start, DateOnly End, bool Capped, SupplementRent.Price Price);

    public static Term Calculate(DateOnly start, DateOnly contractEnd, int months, int days, decimal monthly)
    {
        if (months < 0 || days < 0 || months == 0 && days == 0 || contractEnd <= start)
            throw new BusinessRuleException("Thời hạn thuê Zone mới không hợp lệ hoặc hợp đồng đã hết kỳ thuê có thể sử dụng.");
        var monthLimit = (contractEnd.Year - start.Year) * 12 + contractEnd.Month - start.Month;
        var capped = months > monthLimit;
        var monthEnd = capped ? contractEnd : start.AddMonths(months);
        capped |= (long)monthEnd.DayNumber + days > contractEnd.DayNumber;
        var end = capped ? contractEnd : monthEnd.AddDays(days);
        return new(start, end, capped, SupplementRent.Calculate(start, end, monthly));
    }

    public static IEnumerable<DateTimeOffset> MaintenanceDates(DateTimeOffset start, DateTimeOffset end)
    {
        var local = start.ToOffset(TimeSpan.FromHours(7));
        for (var month = 3; local.AddMonths(month) < end; month += 3)
            yield return local.AddMonths(month).ToUniversalTime();
    }
}
