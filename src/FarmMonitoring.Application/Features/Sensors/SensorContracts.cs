using FarmMonitoring.Application.Common;

namespace FarmMonitoring.Application.Features.Sensors;

public sealed class SensorNodeQuery : PageQuery
{
    public int? FarmId { get; init; }
    public int? ZoneId { get; init; }
    public bool? IsActive { get; init; }
}
public sealed record SensorTypeRequest(string Code, string Name, string? Unit, string? Description);
public sealed record SensorTypeResponse(int Id, string Code, string Name, string? Unit, string? Description);
public sealed record SensorNodeRequest(int ZoneId, string DeviceCode, string Name, string Status,
    decimal? Latitude, decimal? Longitude, decimal? LocalX, decimal? LocalY, DateTimeOffset? LastSeenAt, decimal? BatteryPercent, string? SerialNumber = null, string? Manufacturer = null, DateTimeOffset? CommissionedAt = null, DateTimeOffset? WarrantyUntil = null, string? WarrantyNotes = null);
public sealed record SensorNodeStatusRequest(string Status, bool? IsActive);
public sealed record SensorNodeResponse(int Id, int ZoneId, string DeviceCode, string Name, string Status,
    decimal? Latitude, decimal? Longitude, decimal? LocalX, decimal? LocalY, DateTimeOffset? LastSeenAt,
    decimal? BatteryPercent, bool IsActive, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt, string? SerialNumber = null, string? Manufacturer = null, DateTimeOffset? CommissionedAt = null, DateTimeOffset? WarrantyUntil = null, string? WarrantyNotes = null, int? FarmId = null, FarmMonitoring.Application.Features.Equipment.EquipmentRental? Rental = null, InstalledSensorPosition? InstalledGateway = null);
public sealed record SensorChannelRequest(int SensorTypeId, string ChannelCode, string? Name, bool IsActive = true);
public sealed record InstalledSensorPosition(int SetupId, string Name, string Serial, decimal Latitude, decimal Longitude);
public sealed record SensorChannelResponse(int Id, int SensorNodeId, int SensorTypeId, string ChannelCode,
    string? Name, bool IsActive, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt, InstalledSensorPosition? InstalledSensor = null);
