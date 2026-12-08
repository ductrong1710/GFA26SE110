using FarmMonitoring.Application.Features.TechnicalSupport;

namespace FarmMonitoring.UnitTests;

public sealed class DeviceIncidentTests
{
    [Theory]
    [InlineData(0, "Problem", null)]
    [InlineData(1, " ", null)]
    [InlineData(1, "Problem", 0)]
    public void Invalid_incident_inputs_are_rejected(int assignment, string description, int? mission)
        => Assert.False(new CreateDeviceIncidentValidator(TimeProvider.System).Validate(new CreateDeviceIncidentRequest(assignment, description, mission)).IsValid);

    [Fact]
    public void Description_limit_is_enforced()
    {
        var validator = new CreateDeviceIncidentValidator(TimeProvider.System);
        Assert.True(validator.Validate(new CreateDeviceIncidentRequest(1, new string('x', 4000))).IsValid);
        Assert.False(validator.Validate(new CreateDeviceIncidentRequest(1, new string('x', 4001))).IsValid);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("DATA_LOSS", true)]
    [InlineData("ABNORMAL_DATA", true)]
    [InlineData("OPERATIONAL_ERROR", true)]
    [InlineData("OTHER", true)]
    [InlineData("", false)]
    [InlineData("other", false)]
    public void Symptom_codes_match_the_intake_contract(string? code, bool valid)
    {
        var request = new CreateDeviceIncidentRequest(null, "Missing readings", FarmId: 1, SymptomCode: code);
        Assert.Equal(valid, new CreateDeviceIncidentValidator(TimeProvider.System).Validate(request).IsValid);
    }

    [Fact]
    public void Observations_accept_the_clock_boundary_and_enforce_zone_and_impact_limits()
    {
        var clock = new FixedClock();
        var validator = new CreateDeviceIncidentValidator(clock);
        var request = new CreateDeviceIncidentRequest(1, "Missing readings", ReportedZoneId: 1,
            DetectedAt: clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)), ReportedImpact: new string('x', 1000));
        Assert.True(validator.Validate(request).IsValid);
        Assert.False(validator.Validate(request with { DetectedAt = request.DetectedAt!.Value.AddTicks(1) }).IsValid);
        Assert.False(validator.Validate(request with { ReportedZoneId = 0 }).IsValid);
        Assert.False(validator.Validate(request with { ReportedImpact = new string('x', 1001) }).IsValid);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 8, 0, 0, 0, TimeSpan.Zero);
    }
}

