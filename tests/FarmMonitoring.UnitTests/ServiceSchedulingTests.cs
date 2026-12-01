using FarmMonitoring.Application.Features.TechnicalSupport;
using FluentValidation;

namespace FarmMonitoring.UnitTests;
public sealed class ServiceSchedulingTests
{
    [Fact]
    public void Travel_occupancy_accepts_multiple_days_and_normalizes_offsets()
    {
        var arrival = new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.FromHours(7));
        var interval = ServiceSchedulingInterval.Create(arrival, arrival.AddDays(2), arrival.AddDays(-1), arrival.AddDays(3));
        Assert.Equal(arrival.AddDays(-1), interval.From);
        Assert.Equal(arrival.AddDays(3), interval.To);
        Assert.Equal(TimeSpan.Zero, interval.From.Offset);
        Assert.Equal(arrival, ServiceSchedulingInterval.Create(arrival, arrival.AddHours(2)).From);
    }
    [Fact]
    public void Invalid_order_and_buffer_overflow_are_validation_errors()
    {
        var arrival = DateTimeOffset.UtcNow;
        Assert.Throws<ValidationException>(() => ServiceSchedulingInterval.Create(arrival, arrival));
        Assert.Throws<ValidationException>(() => ServiceSchedulingInterval.Create(arrival, arrival.AddHours(2), arrival.AddMinutes(1)));
        Assert.Throws<ValidationException>(() => ServiceSchedulingInterval.Create(arrival, arrival.AddHours(2), returning: arrival));
        Assert.Throws<ValidationException>(() => ServiceSchedulingInterval.Create(arrival, arrival.AddDays(367)));
        Assert.Throws<ValidationException>(() => ServiceSchedulingInterval.Create(DateTimeOffset.MaxValue.AddHours(-1), DateTimeOffset.MaxValue));
    }
}
