using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Domain.Constants;

namespace FarmMonitoring.UnitTests;

public sealed class GatewayValidatorTests
{
    private static readonly GatewayRequest Request = new("GW-1", "Gateway", GatewayTypes.Uav, "OFFLINE",
        UavId: null, BatteryPercent: null, LastSeenAt: null, FirmwareVersion: null);

    [Theory]
    [InlineData(null)]
    [InlineData(GatewayHardwareTypes.RaspberryPi)]
    [InlineData(GatewayHardwareTypes.Esp32)]
    [InlineData(GatewayHardwareTypes.Esp8266)]
    [InlineData(GatewayHardwareTypes.MobileComputer)]
    [InlineData(GatewayHardwareTypes.Other)]
    public void Hardware_can_be_used_with_either_role(string? hardwareType)
    {
        var validator = new GatewayValidator();
        Assert.True(validator.Validate(Request with { HardwareType = hardwareType }).IsValid);
        Assert.True(validator.Validate(Request with { GatewayType = GatewayTypes.Sensor, HardwareType = hardwareType }).IsValid);
    }

    [Fact]
    public void Role_and_hardware_are_validated_separately()
    {
        var invalid = Request with
        {
            GatewayType = GatewayHardwareTypes.Esp32,
            HardwareType = GatewayTypes.Uav,
            HardwareModel = new string('x', 151)
        };
        var errors = new GatewayValidator().Validate(invalid).Errors.Select(x => x.PropertyName);
        Assert.Equal(new[] { "gatewayType", "hardwareType", "hardwareModel" }, errors);
    }
}
