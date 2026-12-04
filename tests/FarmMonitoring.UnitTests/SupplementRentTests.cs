using FarmMonitoring.Application.Features.Rentals;

namespace FarmMonitoring.UnitTests;

public sealed class SupplementRentTests
{
    [Theory]
    [InlineData(2027, 2, 16, 2027, 6, 1, 3, 16, 31, 210968)]
    [InlineData(2028, 2, 1, 2028, 2, 15, 0, 14, 29, 28966)]
    [InlineData(2027, 2, 1, 2027, 2, 15, 0, 14, 28, 30000)]
    [InlineData(2027, 4, 1, 2027, 4, 16, 0, 15, 30, 30000)]
    public void B12_Calculates_calendar_months_and_partial_days(int sy, int sm, int sd, int ey, int em, int ed,
        int months, int days, int denominator, long expected)
    {
        var result = SupplementRent.Calculate(new DateOnly(sy, sm, sd), new DateOnly(ey, em, ed), 60000);
        Assert.Equal((months, days, denominator, expected), (result.Months, result.Days, result.DaysInPartialMonth, result.AmountVnd));
    }
}
