namespace FarmMonitoring.Domain.Entities;

public enum RentalStockHoldStatus { Temporary, Confirmed, Released }

public sealed class RentalStockHold
{
    public int Id { get; set; }
    public int? DeviceProposalId { get; set; }
    public int? RentalSupplementId { get; set; }
    public int? CropConversionId { get; set; }
    public DeviceProposal Proposal { get; set; } = null!;
    public RentalStockHoldStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
    public string? ReleaseReason { get; set; }
    public List<RentalStockHoldLine> Lines { get; set; } = [];
}

public sealed class RentalStockHoldLine
{
    public int HoldId { get; set; }
    public RentalStockHold Hold { get; set; } = null!;
    public int InventoryDeviceTypeId { get; set; }
    public string? Sku { get; set; }
    public int Quantity { get; set; }
}
