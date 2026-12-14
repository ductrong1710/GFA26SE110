namespace FarmMonitoring.Domain.Entities;

public enum InventoryDeviceStatus { Available, Damaged, Retired, Issued, WaitingRepair }

public sealed class InventoryCategory
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class InventoryDeviceType
{
    public int Id { get; set; }
    public string? Sku { get; set; }
    public string Title { get; set; } = "";
    public int? CategoryId { get; set; }
    public InventoryCategory? Category { get; set; }
    public string? Description { get; set; }
    public string? DeploymentRole { get; set; }
    public string? DriverCode { get; set; }
    public string? SensorBoardCode { get; set; }
    public int? FirmwareDriverId { get; set; }
    public SensorDriverDefinition? FirmwareDriver { get; set; }
    public string? MeasurementsJson { get; set; }
    public string? TechnicalSpecifications { get; set; }
    public byte[]? Image { get; set; }
    public string? ImageType { get; set; }
    public bool Active { get; set; } = true;
}

public sealed class InventoryDevice
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public int StockImportId { get; set; }
    public string DeviceCode { get; set; } = "";
    public string? PurchasePriceVnd => PurchasePrice?.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
    public decimal? PurchasePrice { get; set; }
    public string? BatchCode { get; set; }
    public string? Supplier { get; set; }
    public DateOnly ImportDate { get; set; }
    public string? Note { get; set; }
    public InventoryDeviceStatus Status { get; set; }
}

public sealed class StockImport
{
    [System.Text.Json.Serialization.JsonIgnore]
    public Guid? RequestId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? RequestHash { get; set; }
    public int Id { get; set; }
    public int ActorId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string? SourceFile { get; set; }
    public string? Code { get; set; }
    public string? WorkbookHash { get; set; }
    public ICollection<InventoryDevice> Devices { get; set; } = [];
}

public sealed class StockMovement
{
    public int Id { get; set; }
    public int? InstallationStockReportId { get; set; }
    public int? ServiceMaterialSerialId { get; set; }
    public InventoryDevice Device { get; set; } = null!;
    public int ActorId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public InventoryDeviceStatus? PreviousStatus { get; set; }
    public InventoryDeviceStatus Status { get; set; }
    public string? Reason { get; set; }
}
