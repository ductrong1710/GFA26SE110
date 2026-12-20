using FarmMonitoring.Application.Features.Equipment;

namespace FarmMonitoring.UnitTests;

public class EquipmentValidationTests
{
    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void Equipment_battery_is_bounded(int battery, bool valid)
    {
        Assert.Equal(valid, new UavValidator().Validate(new UavRequest("U1", "UAV", null, "ONLINE", battery, null)).IsValid);
        Assert.Equal(valid, new GatewayValidator().Validate(new GatewayRequest("G1", "Gateway", "UAV_GATEWAY", "ONLINE", null, battery, null, null)).IsValid);
    }
    [Theory]
    [InlineData("UAV_GATEWAY", null, true)]
    [InlineData("UAV_GATEWAY", 1, true)]
    [InlineData("SENSOR_GATEWAY", null, true)]
    [InlineData("SENSOR_GATEWAY", 1, false)]
    [InlineData("ESP32", null, false)]
    [InlineData("", null, false)]
    public void Gateway_role_controls_optional_uav_assignment(string type, int? uavId, bool valid)
    {
        var request = new GatewayRequest("G1", "Gateway", type, "OFFLINE", uavId, null, null, null);
        Assert.Equal(valid, new GatewayValidator().Validate(request).IsValid);
    }
    [Fact]
    public void Inventory_registration_reports_the_same_errors_in_order_for_both_device_types()
    {
        var tooLong = new string('x', 151);
        var notes = new string('x', 2001);
        var start = DateTimeOffset.UnixEpoch;
        var end = start.AddDays(-1);
        var uav = new UavRequest("", "", null, "ONLINE", null, null, tooLong, tooLong, start, end, notes);
        var gateway = new GatewayRequest("", "", "SENSOR_GATEWAY", "ONLINE", null, null, null, null,
            tooLong, tooLong, start, end, notes);
        string[] expected = ["serialNumber", "manufacturer", "warrantyNotes", "warrantyUntil", "code", "name"];
        Assert.Equal(expected, new UavValidator().Validate(uav).Errors.Select(x => x.PropertyName));
        Assert.Equal(expected, new GatewayValidator().Validate(gateway).Errors.Select(x => x.PropertyName));
    }

    [Fact]
    public void Equipment_identity_status_and_assignment_are_validated()
    {
        Assert.False(new UavValidator().Validate(new UavRequest("", "", null, "", null, null)).IsValid);
        Assert.False(new GatewayValidator().Validate(new GatewayRequest("G1", "G", "", "ONLINE", -1, null, null, null)).IsValid);
        Assert.False(new EquipmentStatusValidator().Validate(new EquipmentStatusRequest("OFFLINE", null)).IsValid);
        Assert.False(new AssignUavValidator().Validate(new AssignUavRequest(0)).IsValid);
        Assert.True(new AssignUavValidator().Validate(new AssignUavRequest(null)).IsValid);
    }
}
