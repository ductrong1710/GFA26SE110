using FarmMonitoring.Application.Common;

namespace FarmMonitoring.Application.Features.Equipment;

public sealed class GatewayQuery : PageQuery
{
    public string? GatewayType { get; init; }
}

internal interface IEquipmentRegistration
{
    string? SerialNumber { get; }
    string? Manufacturer { get; }
    string? WarrantyNotes { get; }
    DateTimeOffset? WarrantyUntil { get; }
    DateTimeOffset? CommissionedAt { get; }
    string Code { get; }
    string Name { get; }
}

public sealed record UavRequest(string Code, string Name, string? Model, string Status, decimal? BatteryPercent, DateTimeOffset? LastSeenAt, string? SerialNumber = null, string? Manufacturer = null, DateTimeOffset? CommissionedAt = null, DateTimeOffset? WarrantyUntil = null, string? WarrantyNotes = null, int? InventoryDeviceId = null) : IEquipmentRegistration;
public sealed record GatewayRequest(string Code, string Name, string GatewayType, string Status, int? UavId,
    decimal? BatteryPercent, DateTimeOffset? LastSeenAt, string? FirmwareVersion, string? SerialNumber = null, string? Manufacturer = null, DateTimeOffset? CommissionedAt = null, DateTimeOffset? WarrantyUntil = null, string? WarrantyNotes = null,
    string? HardwareType = null, string? HardwareModel = null, int? InventoryDeviceId = null) : IEquipmentRegistration;

public sealed record RegistrationCandidate(int InventoryDeviceId, string DeviceCode, string Sku, string Title,
    string DeploymentRole, string? BatchCode, DateOnly ImportDate, string? TechnicalSpecifications,
    string? BoardProfile, bool Issued);
public sealed record EquipmentStatusRequest(string Status, bool? IsActive);
public sealed record AssignUavRequest(int? UavId);
public sealed record EquipmentRental(int FarmId, DateTimeOffset StartAt, DateTimeOffset EndAt, string Status);
public sealed record UavResponse(int Id, string Code, string Name, string? Model, string Status, decimal? BatteryPercent,
    DateTimeOffset? LastSeenAt, bool IsActive, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt, EquipmentRental? Rental = null, string? SerialNumber = null, string? Manufacturer = null, DateTimeOffset? CommissionedAt = null, DateTimeOffset? WarrantyUntil = null, string? WarrantyNotes = null);
public sealed record GatewayResponse(int Id, string Code, string Name, string GatewayType, string Status, int? UavId,
    decimal? BatteryPercent, DateTimeOffset? LastSeenAt, string? FirmwareVersion, bool IsActive, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt, EquipmentRental? Rental = null, string? SerialNumber = null, string? Manufacturer = null, DateTimeOffset? CommissionedAt = null, DateTimeOffset? WarrantyUntil = null, string? WarrantyNotes = null,
    string? HardwareType = null, string? HardwareModel = null, string? LegacyGatewayType = null);

public sealed record AssetHistoryResponse(string Source, int Id, string Action, int? ActorId, DateTimeOffset CreatedAt, string Note, int? FarmId = null);
