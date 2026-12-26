using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.PublicInformation;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Interfaces;

public sealed record StockEntry(string Sku, string? DeviceCode, decimal? PurchasePrice, string? BatchCode,
    string? Supplier, DateOnly? ImportDate, string? Note, int? SourceRow = null, string? Title = null,
    string[]? Measurements = null, EvidenceImageData? Image = null, string? TechnicalSpecifications = null,
    string? DriverCode = null, string? SensorBoardCode = null, int? FirmwareDriverId = null,
    int? CategoryId = null, string? DeploymentRole = null);
public sealed record StockImportRow(int Row, StockEntry? Entry, string? Error);
public sealed record StockImportRequest(StockEntry[] Entries, bool NewType = false, int? Quantity = null,
    string[]? Serials = null, Guid? RequestId = null);
public sealed record StockCategory(int Id, string Code, string Name, int SkuCount);
public sealed record SaveCategoryRequest(string? Code, string? Name);
public static class InventoryCategoryRules
{
    public static string Name(string? value) =>
        string.Join(" ", (value ?? "").Normalize().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static string Code(string? value) => Name(value).ToUpperInvariant();
    public static bool ValidName(string name) => name.Length is > 0 and <= 200 && !name.Any(char.IsControl);
}
public sealed record StockBatch(int ProductId, string? Sku, string? BatchKey, int Quantity, int Receipts,
    DateOnly FirstDate, DateOnly LastDate, int OnShelf, int Issued, int Damaged, int WaitingRepair, int Retired);
public sealed record UpdateInventoryDeviceRequest(string? Supplier, string? Note);
public sealed record StockStatusRequest(InventoryDeviceStatus Status, InventoryDeviceStatus ExpectedStatus, string Reason,
    bool InspectionPassed = false);
public sealed record UpdateInventoryTypeRequest(string Title, string[] Measurements, EvidenceImageData? Image, string? TechnicalSpecifications = null,
    string? DeploymentRole = null, string? DriverCode = null, string? SensorBoardCode = null, int? FirmwareDriverId = null, bool RemoveImage = false,
    int? CategoryId = null, bool RemoveCategory = false);
public sealed record InventoryFirmwareDriver(int Id, string DriverCode, string DriverVersion, string BoardType,
    string FirmwareVersion, string DisplayName, string InterfaceType, string Status);
public sealed record StockProduct(int Id, string? Sku, string Title, string? Model, decimal? EstimatedMonthlyRentVnd,
    string? MeasurementsJson, int Revision, int Total, int AvailableQuantity, int Damaged, int Retired, bool HasImage,
    decimal? PurchaseTotal = null, int? PublicContentId = null, bool? Published = null, string? TechnicalSpecifications = null,
    int? InventoryDeviceTypeId = null, int HeldQuantity = 0, string? DeploymentRole = null,
    string? DriverCode = null, string? SensorBoardCode = null, int? FirmwareDriverId = null,
    InventoryFirmwareDriver? FirmwareDriver = null, int OnShelf = 0, int Issued = 0, int WaitingRepair = 0, int? CategoryId = null,
    string? PublicDescription = null)
{
    public string? PurchaseTotalVnd => PurchaseTotal?.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
}
public sealed record RentalCatalogProduct(int Id, string? Sku, string Title, string? Model, decimal? EstimatedMonthlyRentVnd,
    string? MeasurementsJson, int Revision, int AvailableQuantity, bool HasImage, string? TechnicalSpecifications = null,
    int? InventoryDeviceTypeId = null, int? PublicContentId = null, string? DeploymentRole = null,
    string? DriverCode = null, string? SensorBoardCode = null);
public sealed record StockEvent(int Id, int StockImportId, string DeviceCode, int ActorId, DateTimeOffset CreatedAt,
    InventoryDeviceStatus? PreviousStatus, InventoryDeviceStatus Status, string? Reason, int? InstallationJobId = null,
    string? FarmName = null, string? ZoneName = null, string? FaultReason = null);
public sealed record StockReceipt(int Id, int ActorId, DateTimeOffset CreatedAt, string? SourceFile,
    int Quantity, decimal? PurchaseTotal, InventoryDevice[] Devices, string? Code = null)
{
    public string? PurchaseTotalVnd => PurchaseTotal?.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
}
public sealed record StockReceiptSummary(int Id, int ActorId, DateTimeOffset CreatedAt, string? SourceFile, int Quantity, decimal? PurchaseTotal, string? Code = null)
{
    public string? PurchaseTotalVnd => PurchaseTotal?.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
}

public interface IInventoryRepository
{
    Task<StockProduct[]> ProductsAsync(bool rentableOnly, CancellationToken ct);
    Task<StockProduct[]> PublicationCandidatesAsync(CancellationToken ct);
    Task<PublicImage?> ProductImageAsync(int id, CancellationToken ct, bool publicProduct = false);
    Task UpdateTypeAsync(int id, UpdateInventoryTypeRequest request, CancellationToken ct);
    Task DeleteTypeAsync(int id, int actorId, CancellationToken ct);
    Task UpdateDeviceAsync(int id, UpdateInventoryDeviceRequest request, CancellationToken ct);
    Task<PagedResult<InventoryDevice>> DevicesAsync(int productId, string? search, InventoryDeviceStatus? status,
        string? batch, DateOnly? date, PageQuery page, CancellationToken ct, string? batchKey = null, bool unbatched = false);
    Task<PagedResult<StockEvent>> HistoryAsync(string? search, PageQuery page, CancellationToken ct, int? movementId = null);
    Task<StockReceipt> ReceiptAsync(int id, CancellationToken ct);
    Task<PagedResult<StockReceiptSummary>> ReceiptsAsync(PageQuery page, CancellationToken ct);
    Task<StockImportRow[]> PreviewAsync(StockEntry[] entries, CancellationToken ct);
    Task<int> ImportAsync(StockEntry[] entries, int actorId, CancellationToken ct, string? sourceFile = null, bool newType = false, int? quantity = null,
        string[]? serials = null, Guid? requestId = null);
    Task<StockCategory[]> CategoriesAsync(CancellationToken ct);
    Task<StockCategory> SaveCategoryAsync(int? id, SaveCategoryRequest request, CancellationToken ct);
    Task<PagedResult<StockBatch>> BatchesAsync(int? productId, PageQuery page, CancellationToken ct);
    Task<InventoryWorkbookPreview> PreviewWorkbookAsync(InventoryWorkbookInput workbook, CancellationToken ct);
    Task<InventoryWorkbookResult> ImportWorkbookAsync(InventoryWorkbookInput workbook, int actorId, string sourceFile, string workbookHash, CancellationToken ct);
    Task ChangeStatusAsync(int id, StockStatusRequest request, int actorId, CancellationToken ct);
}
