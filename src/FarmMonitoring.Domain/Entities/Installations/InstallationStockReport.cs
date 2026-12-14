namespace FarmMonitoring.Domain.Entities;

public enum InstallationStockReportStatus { Draft, Pending, Returned, Approved, Discarded, QuantityPending, QuantityApproved, QuantityReturned, AllocationPending, Allocated, AllocationRejected, PickupBlocked }

public sealed class InstallationStockReport
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public InstallationJob Job { get; set; } = null!;
    public int HoldId { get; set; }
    public RentalStockHold Hold { get; set; } = null!;
    public int TechnicianId { get; set; }
    public int Version { get; set; }
    public int? TripId { get; set; }
    public InstallationStockReportStatus Status { get; set; }
    public string EntriesJson { get; set; } = "[]";
    public string Note { get; set; } = "";
    public DateTimeOffset? SubmittedAt { get; set; }
    public int? ReviewedById { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? ReviewReason { get; set; }
    public List<InstallationStockSerial> Serials { get; set; } = [];
}

public sealed class InstallationStockSpareQuantity
{
    public int ReportId { get; set; }
    public InstallationStockReport Report { get; set; } = null!;
    public int TypeId { get; set; }
    public int Quantity { get; set; }
    public string Reason { get; set; } = "";
}

public sealed class InstallationStockSerial
{
    public int Id { get; set; }
    public int? ServiceMaterialSerialId { get; set; }
    public int? ReportId { get; set; }
    public InstallationStockReport Report { get; set; } = null!;
    public int InventoryDeviceId { get; set; }
    public InventoryDevice Device { get; set; } = null!;
    public int? ProposalLineId { get; set; }
    public int? RentalSupplementLineId { get; set; }
    public int? CropConversionLineNo { get; set; }
    public int? LineKey => ProposalLineId ?? -RentalSupplementLineId ?? -CropConversionLineNo;
    public DateTimeOffset? ReleasedAt { get; set; }
    public DateTimeOffset? FieldUnavailableAt { get; set; }
}
