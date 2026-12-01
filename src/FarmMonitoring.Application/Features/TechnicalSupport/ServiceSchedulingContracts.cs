using FluentValidation;

namespace FarmMonitoring.Application.Features.TechnicalSupport;

// Availability uses the entire occupied travel interval, as assignment writers do.
public sealed record ServiceSchedulingInterval(DateTimeOffset From, DateTimeOffset To)
{
    public static ServiceSchedulingInterval Create(DateTimeOffset arrival, DateTimeOffset end,
        DateTimeOffset? departure = null, DateTimeOffset? returning = null)
    {
        var from = (departure ?? arrival).ToUniversalTime();
        var to = (returning ?? end).ToUniversalTime();
        if (arrival == default || end <= arrival || departure > arrival || returning < end ||
            from < DateTimeOffset.MinValue.AddMinutes(30) || to > DateTimeOffset.MaxValue.AddMinutes(-30) ||
            to - from > TimeSpan.FromDays(366))
            throw new ValidationException("Choose an ordered departure/arrival/completion/return interval up to 366 days.");
        return new(from, to);
    }
}
