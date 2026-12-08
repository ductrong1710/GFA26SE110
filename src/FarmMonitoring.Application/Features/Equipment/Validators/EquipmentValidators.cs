using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Constants;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Equipment;

public sealed class UavValidator : AbstractValidator<UavRequest>
{
    public UavValidator()
    {
        RuleFor(x => x.SerialNumber).MaximumLength(150).OverridePropertyName("serialNumber");
        RuleFor(x => x.Manufacturer).MaximumLength(150).OverridePropertyName("manufacturer");
        RuleFor(x => x.WarrantyNotes).MaximumLength(2000).OverridePropertyName("warrantyNotes");
        RuleFor(x => x.WarrantyUntil).Must((x, end) => end == null || x.CommissionedAt == null || end >= x.CommissionedAt)
            .WithMessage("Ngày hết bảo hành không được trước ngày đưa vào sử dụng.").OverridePropertyName("warrantyUntil");
        RuleFor(x => x.Code).NotEmpty().MaximumLength(100).OverridePropertyName("code");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150).OverridePropertyName("name");
        RuleFor(x => x.Model).MaximumLength(150).OverridePropertyName("model");
        RuleFor(x => x.Status).NotEmpty().MaximumLength(50).OverridePropertyName("status");
        RuleFor(x => x.BatteryPercent).InclusiveBetween(0m, 100m).OverridePropertyName("batteryPercent");
    }
}
public sealed class GatewayValidator : AbstractValidator<GatewayRequest>
{
    public GatewayValidator()
    {
        RuleFor(x => x.SerialNumber).MaximumLength(150).OverridePropertyName("serialNumber");
        RuleFor(x => x.Manufacturer).MaximumLength(150).OverridePropertyName("manufacturer");
        RuleFor(x => x.WarrantyNotes).MaximumLength(2000).OverridePropertyName("warrantyNotes");
        RuleFor(x => x.WarrantyUntil).Must((x, end) => end == null || x.CommissionedAt == null || end >= x.CommissionedAt)
            .WithMessage("Ngày hết bảo hành không được trước ngày đưa vào sử dụng.").OverridePropertyName("warrantyUntil");
        RuleFor(x => x.Code).NotEmpty().MaximumLength(100).OverridePropertyName("code");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150).OverridePropertyName("name");
        RuleFor(x => x.GatewayType).Must(GatewayTypes.IsSupported)
            .WithMessage("Chọn UAV_GATEWAY hoặc SENSOR_GATEWAY.").OverridePropertyName("gatewayType");
        RuleFor(x => x.HardwareType).Must(x => x is null || GatewayHardwareTypes.IsSupported(x))
            .WithMessage("Chọn RASPBERRY_PI, ESP32, ESP8266, MOBILE_COMPUTER hoặc OTHER.").OverridePropertyName("hardwareType");
        RuleFor(x => x.HardwareModel).MaximumLength(150).OverridePropertyName("hardwareModel");
        RuleFor(x => x.Status).NotEmpty().MaximumLength(50).OverridePropertyName("status");
        RuleFor(x => x.UavId).GreaterThan(0).OverridePropertyName("uavId");
        RuleFor(x => x.UavId).Null().When(x => x.GatewayType == GatewayTypes.Sensor)
            .WithMessage("Không thể gán bộ thu cảm biến cho UAV.").OverridePropertyName("uavId");
        RuleFor(x => x.BatteryPercent).InclusiveBetween(0m, 100m).OverridePropertyName("batteryPercent");
        RuleFor(x => x.FirmwareVersion).MaximumLength(100).OverridePropertyName("firmwareVersion");
    }
}
public sealed class GatewayQueryValidator : AbstractValidator<GatewayQuery>
{
    public GatewayQueryValidator()
    {
        Include(new PageQueryValidator());
        RuleFor(x => x.GatewayType).Must(x => x is null || GatewayTypes.IsSupported(x))
            .WithMessage("Chọn UAV_GATEWAY hoặc SENSOR_GATEWAY.").OverridePropertyName("gatewayType");
    }
}
public sealed class EquipmentStatusValidator : AbstractValidator<EquipmentStatusRequest>
{
    public EquipmentStatusValidator()
    {
        RuleFor(x => x.Status).NotEmpty().MaximumLength(50).OverridePropertyName("status");
        RuleFor(x => x.IsActive).NotNull().OverridePropertyName("isActive");
    }
}
public sealed class AssignUavValidator : AbstractValidator<AssignUavRequest>
{
    public AssignUavValidator() => RuleFor(x => x.UavId).GreaterThan(0).OverridePropertyName("uavId");
}
