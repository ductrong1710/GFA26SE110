namespace FarmMonitoring.Domain.Entities;

public enum PublicContentKind { SERVICE, DEVICE, INSTALLATION, WARRANTY, MAINTENANCE, RETURN, CONTACT, COMPONENT }

public sealed class PublicContent
{
    public InventoryDeviceType? InventoryDeviceType { get; set; }
    public int? InventoryDeviceTypeId { get; set; }
    public int Id { get; set; }
    public PublicContentKind Kind { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public decimal? EstimatedMonthlyRentVnd { get; set; }
    public decimal? ReplacementPriceVnd { get; set; }
    // DEVICE catalog metadata. PublicContent remains the single product source
    // used by Homepage and survey proposals.
    public string? Sku { get; set; }
    public string? Model { get; set; }
    public string? MeasurementsJson { get; set; }
    public string? TechnicalSpecifications { get; set; }
    public DateTimeOffset? SpecificationsConfirmedAt { get; set; }
    public bool AllowRental { get; set; }
    public bool Available { get; set; } = true;
    public string? ImageType { get; set; }
    public byte[]? Image { get; set; }
    public bool Published { get; set; }
    public int Revision { get; set; } = 1;
}
