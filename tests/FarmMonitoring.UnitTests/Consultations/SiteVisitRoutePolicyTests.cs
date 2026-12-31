using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FluentValidation;

namespace FarmMonitoring.UnitTests;

public sealed class SiteVisitRoutePolicyTests
{
    [Theory]
    [InlineData(true, -1, true)]
    [InlineData(true, 0, true)]
    [InlineData(true, 1, false)]
    [InlineData(false, -1, false)]
    public void Only_affected_surveys_at_or_after_departure_transfer_for_rescheduling(bool affected, int minutes, bool expected)
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(expected, SiteVisitLeadTimePolicy.NeedsNewAppointment(affected, now.AddMinutes(minutes), now));
        Assert.False(SiteVisitLeadTimePolicy.NeedsNewAppointment(affected, null, now));
    }

    [Theory]
    [InlineData(null, 8, 0, false)]
    [InlineData(0, 10, 0, true)]
    [InlineData(30, 9, 30, true)]
    [InlineData(60, 9, 0, false)]
    public void Mf012_remaining_preparation_requires_explicit_same_day_confirmation(int? minutes, int hour, int minute, bool feasible)
    {
        var old = new DateTimeOffset(2027, 1, 8, 9, 0, 0, TimeSpan.FromHours(7));
        var now = old.AddMinutes(15);
        var change = new Mf01ScheduleChange(1, 0, "AGREED", old.AddHours(2), RemainingPreparationMinutes: minutes);
        var start = change.WorkStart(old, old.AddHours(-1), old.AddHours(1), now);
        Assert.Equal(old.Date.AddHours(hour).AddMinutes(minute), start.DateTime);
        Assert.Equal(feasible, start > now);
        if (minutes.HasValue)
        {
            Assert.Throws<ConflictException>(() => change.WorkStart(old.AddDays(-1), old.AddHours(-1), old.AddHours(1), now));
            Assert.Throws<ConflictException>(() => (change with { AppointmentAt = old.AddDays(1) })
                .WorkStart(old, old.AddHours(-1), old.AddHours(1), now));
        }
    }

    [Fact]
    public void Mf01_equal_price_is_not_evidence_of_the_original_visit()
    {
        var original = new Domain.Entities.SiteVisitProposal { Id = 41, ConsultationId = 5, Revision = 1,
            OfficeCode = "A", AmountVnd = 100000, RouteSnapshotJson = "{}", Payment = new() { ProposalId = 41, PaidAmountVnd = 100000 } };
        var current = SiteVisitService.TimeRevision(5, original, 7, DateTimeOffset.UtcNow.AddDays(1), DateTimeOffset.UtcNow);
        Assert.Null(SiteVisitService.ReceiptFor(current, [original, current]));
        current.InheritedPaymentProposalId = original.Id;
        Assert.Same(original.Payment, SiteVisitService.ReceiptFor(current, [original, current]));
        current.OfficeCode = "B";
        Assert.Null(SiteVisitService.ReceiptFor(current, [original, current]));
        current.OfficeCode = "A";
        current.ConsultationId++;
        Assert.Null(SiteVisitService.ReceiptFor(current, [original, current]));
    }

    [Theory]
    [InlineData(-90, false, false)]
    [InlineData(-60, false, false)]
    [InlineData(-45, true, false)]
    [InlineData(-30, true, false)]
    [InlineData(-1, true, false)]
    [InlineData(0, false, true)]
    [InlineData(1, false, true)]
    [InlineData(1440, false, true)]
    public void Departure_uses_server_instant_not_estimated_arrival(int offsetMinutes, bool risk, bool expired)
    {
        var appointment = new DateTimeOffset(2027, 1, 1, 9, 0, 0, TimeSpan.FromHours(7));
        var now = appointment.ToUniversalTime().AddMinutes(offsetMinutes);
        Assert.Equal(risk, Mf01Departure.IsAtRisk(now, appointment.AddHours(-1), appointment));
        Assert.Equal(expired, Mf01Departure.IsExpired(now, appointment));
        if (expired) Assert.Throws<ConflictException>(() => Mf01Departure.RequireValid(now, appointment));
        else Mf01Departure.RequireValid(now, appointment);
    }

    [Fact]
    public void ReturnPlanCanCrossMidnightWithoutChangingPaymentCutoff()
    {
        var appointment = new DateTimeOffset(2026, 11, 27, 22, 0, 0, TimeSpan.FromHours(7)).ToUniversalTime();
        var proposal = new FarmMonitoring.Domain.Entities.SiteVisitProposal
        {
            ProposedAt = appointment, WorkStartAt = appointment.AddHours(-3), PaymentDeadlineAt = appointment.AddHours(-3)
        };

        SiteVisitLeadTimePolicy.ApplyReturnPlan(proposal, 120, 6000m);

        Assert.Equal(appointment.AddHours(3).AddMinutes(40), proposal.ExpectedReturnAt);
        Assert.Equal(appointment.AddHours(-3), proposal.WorkStartAt);
        Assert.Equal(proposal.WorkStartAt, proposal.PaymentDeadlineAt);
        Assert.Throws<ValidationException>(() => SiteVisitLeadTimePolicy.ApplyReturnPlan(proposal, 120, null));
        Assert.Throws<ValidationException>(() => SiteVisitLeadTimePolicy.ApplyReturnPlan(proposal, 0, 6000m));
    }

    [Theory]
    [InlineData("https://www.google.com/maps/place/Test/@11,107,15z/data=!3m4!3d10.25!4d106.75")]
    [InlineData("https://maps.google.com/?q=10.25,106.75")]
    [InlineData("https://www.google.com/maps/search/10.25,+106.75?entry=tts")]
    public void ReadsPinInsteadOfViewport(string url) =>
        Assert.Equal(new SiteVisitCoordinates(10.25m, 106.75m), SiteVisitMapLink.Parse(url).Destination);

    [Theory]
    [InlineData("https://www.google.com/maps/place/Test/@11,107,15z/data=!3d10.25!4d106.75", true)]
    [InlineData("https://127.0.0.1/maps?q=10.25,106.75", false)]
    public async Task ResolvesOnlyAllowedShortLinkRedirects(string target, bool valid)
    {
        var handler = new RedirectHandler(target);
        var resolver = new FarmMonitoring.Infrastructure.GoogleMapsLinkResolver(() => new HttpClient(handler));
        const string original = "https://maps.app.goo.gl/TestPin";
        if (valid)
        {
            var result = await resolver.ResolveAsync(original, default);
            Assert.Equal(original, result.Url);
            Assert.Equal(new SiteVisitCoordinates(10.25m, 106.75m), result.Destination);
        }
        else
        {
            await Assert.ThrowsAsync<FarmMonitoring.Application.Common.SiteVisitMapLinkException>(
                () => resolver.ResolveAsync(original, default));
        }
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task DistinguishesTimeoutFromMissingPin()
    {
        var resolver = new FarmMonitoring.Infrastructure.GoogleMapsLinkResolver(() => new HttpClient(new TimeoutHandler()));
        var timeout = await Assert.ThrowsAsync<FarmMonitoring.Application.Common.SiteVisitMapLinkException>(
            () => resolver.ResolveAsync("https://maps.app.goo.gl/TestPin", default));
        Assert.Equal(FarmMonitoring.Application.Common.MapLinkFailure.Timeout, timeout.Failure);
        var missing = await Assert.ThrowsAsync<FarmMonitoring.Application.Common.SiteVisitMapLinkException>(
            () => resolver.ResolveAsync("https://www.google.com/maps/@11,107,15z", default));
        Assert.Equal(FarmMonitoring.Application.Common.MapLinkFailure.MissingPin, missing.Failure);
    }

    private sealed class TimeoutHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(new TaskCanceledException());
    }

    private sealed class RedirectHandler(string target) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Redirect)
            {
                Headers = { Location = new Uri(target) }
            });
        }
    }

    [Theory]
    [InlineData(39960, 0)]
    [InlineData(40000, 100000)]
    [InlineData(65000, 100000)]
    [InlineData(65100, 200000)]
    [InlineData(100000, 200000)]
    [InlineData(100100, 200300)]
    [InlineData(120500, 261500)]
    public void UsesRawMetersForFeeBoundaries(int meters, long fee) =>
        Assert.Equal(fee, SiteVisitPricing.CalculateRoadFee(meters));

    [Fact]
    public void ReadsExplicitSearchDestinationFromSharedText()
    {
        var map = SiteVisitMapLink.Parse("Vị trí trang trại\nhttps://www.google.com/maps/search/?api=1&query=10.25%2C106.75");
        Assert.Equal(new SiteVisitCoordinates(10.25m, 106.75m), map.Destination);
    }

    [Theory]
    [InlineData("https://www.google.com/maps/@10.25,106.75,15z")]
    [InlineData("https://maps.app.goo.gl/Example1")]
    [InlineData("https://www.google.com/maps/search/?api=1&query=10.25%2C106.75&query_place_id=example")]
    public void LeavesUnconfirmedDestinationsUnresolved(string url) =>
        Assert.Null(SiteVisitMapLink.Parse(url).Destination);

    [Theory]
    [InlineData("https://localhost/maps/search/?api=1&query=10,106")]
    [InlineData("https://www.google.com/maps/search/?api=1&query=91,106")]
    [InlineData("https://www.google.com/maps/search/?api=1&query=0,0")]
    public void RejectsUnsafeLinksAndInvalidCoordinates(string url) =>
        Assert.Throws<FarmMonitoring.Application.Common.SiteVisitMapLinkException>(() => SiteVisitMapLink.Parse(url));

    [Fact]
    public void SubtractsOriginalDrivingAndDecimalPreparationFromVietnamAppointment()
    {
        var now = DateTimeOffset.Parse("2026-11-30T04:00:00+07:00");
        var appointment = DateTimeOffset.Parse("2026-11-30T14:00:00+07:00");
        var proposal = new FarmMonitoring.Domain.Entities.SiteVisitProposal
        {
            ProposedAt = appointment, DrivingDurationSeconds = 10800.25m, AmountVnd = 100000
        };
        var policy = new SiteVisitLeadTimePolicy(new());
        policy.ApplySchedule(proposal, 5.5m, now);
        Assert.Equal(19800m, proposal.PreparationDurationSeconds);
        Assert.Equal(appointment.AddHours(-8.5).AddMilliseconds(-250), proposal.PaymentDeadlineAt);
        Assert.Equal(proposal.PaymentDeadlineAt, proposal.WorkStartAt);
        Assert.Null(proposal.PaymentDeadlineDate);
        Assert.Equal(proposal.PaymentDeadlineAt!.Value.ToUnixTimeSeconds(),
            SiteVisitLeadTimePolicy.CheckoutExpiry(proposal, now).ToUnixTimeSeconds());
    }

    [Fact]
    public void ValidatesPreparationHoursAndCutoff()
    {
        var now = DateTimeOffset.Parse("2026-11-26T01:00:00Z");
        var proposal = new FarmMonitoring.Domain.Entities.SiteVisitProposal
        {
            ProposedAt = now.AddHours(8), DrivingDurationSeconds = 10800, AmountVnd = 100000
        };
        var policy = new SiteVisitLeadTimePolicy(new());
        Assert.Throws<ValidationException>(() => policy.ApplySchedule(proposal, 0, now));
        Assert.Throws<ValidationException>(() => policy.ApplySchedule(proposal, decimal.MaxValue, now));
        Assert.Throws<ValidationException>(() => policy.ApplySchedule(proposal, 5, now));
        policy.ApplySchedule(proposal, 2.5m, now);
        Assert.Equal(now.AddHours(2.5), proposal.PaymentDeadlineAt);
        proposal.DrivingDurationSeconds = null;
        Assert.Throws<ValidationException>(() => policy.ApplySchedule(proposal, 2.5m, now));
    }

    [Fact]
    public void RecalculatesMissingWorkStartOnlyFromSavedPreparationAndRouteInputs()
    {
        var appointment = DateTimeOffset.Parse("2026-11-28T17:00:00Z");
        var proposal = new FarmMonitoring.Domain.Entities.SiteVisitProposal
        {
            ProposedAt = appointment, PreparationDurationSeconds = 3 * 3600m, DrivingDurationSeconds = 3600m
        };

        Assert.True(SiteVisitLeadTimePolicy.TryResolveWorkStartAt(proposal, out var workStart));
        Assert.Equal(appointment.AddHours(-4), workStart);
        Assert.True(SiteVisitLeadTimePolicy.TryCalculateExpectedDepartureAt(proposal, out var expectedDeparture));
        Assert.Equal(appointment.AddHours(-1), expectedDeparture);

        proposal.PreparationDurationSeconds = null;
        Assert.False(SiteVisitLeadTimePolicy.TryResolveWorkStartAt(proposal, out _));
        proposal.WorkStartAt = workStart;
        Assert.True(SiteVisitLeadTimePolicy.TryResolveWorkStartAt(proposal, out var storedStart));
        Assert.Equal(workStart, storedStart);
    }
}
