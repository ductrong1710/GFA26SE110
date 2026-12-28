using FarmMonitoring.Application.Common;

namespace FarmMonitoring.Application.Interfaces;

public static class InventoryWorkbookLayout
{
    public const string Categories = "Danh_Muc";
    public const string Products = "San_Pham";
    public const string Serials = "Nhap_Kho";
    public const string LegacySerials = "Nhap_Kho_Serial";
    public const int MaxRows = 500;
}

public sealed record WorkbookCatalog(string[] Categories, WorkbookSku[] Products);
public sealed record WorkbookSku(string Code, string Title);
public sealed record WorkbookCategory(int Row, string Code, string Name);
public sealed record WorkbookProduct(int Row, string Sku, string CategoryCode, string Title, EvidenceImageData? Image,
    string? Description, string? DriverCode, string[]? Measurements, string? TechnicalSpecifications,
    string? DeploymentRole, string? BoardProfile, int? FirmwareDriverId = null);
public sealed record WorkbookSerial(int Row, string ReceiptCode, DateOnly? ImportDate, string Sku, string Serial,
    decimal? PurchasePrice, string? BatchCode, string? Supplier, string? Note, int Quantity = 1);
public sealed record WorkbookIssue(string Sheet, int Row, string Column, string Message);
public sealed record InventoryWorkbookInput(WorkbookCategory[] Categories, WorkbookProduct[] Products,
    WorkbookSerial[] Serials, WorkbookIssue[] Issues);
public sealed record WorkbookCategoryPreview(int Row, string Code, string Name, bool Exists);
public sealed record WorkbookProductPreview(int Row, string Sku, string CategoryCode, string Title, bool Exists,
    string? DeploymentRole, string? DriverCode, string? BoardProfile, string[] Measurements, EvidenceImageData? Image,
    string? Description, string? TechnicalSpecifications, int? FirmwareDriverId = null);
public sealed record WorkbookSerialPreview(int Row, string ReceiptCode, DateOnly? ImportDate, string Sku, string Serial,
    decimal? PurchasePrice, bool Exists, string? BatchCode, string? Supplier, string? Note, int Quantity = 1)
{
    public string? UnitVnd => PurchasePrice?.ToString("0");
    public string? TotalVnd => PurchasePrice is >= 0 and <= 999999999999999999m && Quantity is >= 1 and <= 500
        ? (PurchasePrice * Quantity)?.ToString("0") : null;
}
public sealed record InventoryWorkbookPreview(WorkbookCategoryPreview[] Categories, WorkbookProductPreview[] Products,
    WorkbookSerialPreview[] Serials, WorkbookIssue[] Issues, int TotalDevices, int ValidDevices, decimal TotalPurchaseValue)
{
    public string TotalPurchaseVnd => TotalPurchaseValue.ToString("0");
    public string[] Warnings { get; init; } = [];
    public string? ConfirmationKey { get; init; }
}
public sealed record WorkbookReceiptResult(int Id, string Code, int Quantity);
public sealed record InventoryWorkbookResult(WorkbookReceiptResult[] Receipts, bool AlreadyImported);
