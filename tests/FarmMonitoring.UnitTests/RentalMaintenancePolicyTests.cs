using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Application.Features.Consultations;
using FluentValidation;

namespace FarmMonitoring.UnitTests;

public sealed class RentalMaintenancePolicyTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(12, true)]
    [InlineData(13, false)]
    [InlineData(120, false)]
    public void New_rental_proposals_allow_only_one_to_twelve_months(int months, bool valid)
    {
        var request = new ProposalRequest(0, 1, months, DateTimeOffset.UtcNow.AddDays(1), "", []);
        Assert.Equal(valid, new ProposalValidator(TimeProvider.System).Validate(request, options => options.IncludeProperties(x => x.RentalMonths)).IsValid);
    }

    [Theory]
    [InlineData("2026-01-31T00:00:00+07:00", "2026-01-31T00:00:00+07:00", "2026-04-30T00:00:00+07:00")]
    [InlineData("2026-01-31T00:00:00+07:00", "2026-04-30T00:00:00+07:00", "2026-07-31T00:00:00+07:00")]
    [InlineData("2023-11-30T00:00:00+07:00", "2023-11-30T00:00:00+07:00", "2024-02-29T00:00:00+07:00")]
    [InlineData("2026-01-31T00:00:00+07:00", "2026-09-01T00:00:00+07:00", "2026-10-31T00:00:00+07:00")]
    public void Uses_calendar_months_without_drifting_after_short_months(string start, string after, string expected) =>
        Assert.Equal(DateTimeOffset.Parse(expected), RentalMaintenancePolicy.NextAfter(DateTimeOffset.Parse(start), DateTimeOffset.Parse(after)));
}
