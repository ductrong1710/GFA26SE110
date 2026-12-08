namespace FarmMonitoring.Domain.Entities;

public sealed class InstallationTrip
{
    public int Id { get; set; }
    public int? JobId { get; set; }
    public InstallationJob? Job { get; set; }
    public int? RentalRetrievalId { get; set; }
    public int? SupplementSourceReportId { get; set; }
    public int Number { get; set; }
    public int TechnicianId { get; set; }
    public string PlanJson { get; set; } = "{}";
    public DateTimeOffset? DepartedAt { get; set; }
    public DateTimeOffset? ArrivedAt { get; set; }
    public DateTimeOffset? InstallationStartedAt { get; set; }
    public DateTimeOffset? InstallationCompletedAt { get; set; }
    public DateTimeOffset? ReturnStartedAt { get; set; }
    public DateTimeOffset? ReturnedAt { get; set; }
    public string? ArrivalImagesJson { get; set; }
    public string? ReportDraftJson { get; set; }
    public bool OverrunNotified { get; set; }
    public bool SupplementDelayNotified { get; set; }
}

// A stock serial may represent a sensor attached to a shared physical node.
// The channel bindings identify the exact channels produced by this serial.
public sealed class InstallationDeviceSetup
{
    public int Id { get; set; }
    public int StockSerialId { get; set; }
    public InstallationStockSerial StockSerial { get; set; } = null!;
    public int? ServicePlanId { get; set; }
    public ServicePlan? ServicePlan { get; set; }
    public int? TripId { get; set; }
    public int? ZoneId { get; set; }
    public int? FarmId { get; set; }
    public string EquipmentScope { get; set; } = "ZONE";
    public int? SensorNodeId { get; set; }
    public int? GatewayId { get; set; }
    public int? UavId { get; set; }
    public decimal? Latitude { get; set; }
    public decimal? Longitude { get; set; }
    public decimal? RawGpsLatitude { get; set; }
    public decimal? RawGpsLongitude { get; set; }
    public string? PositionAdjustmentReason { get; set; }
    public Guid? ProposedPointKey { get; set; }
    public string Notes { get; set; } = "";
    public bool FunctionalCheck { get; set; }
    public int? ConfirmedByUserId { get; set; }
    public DateTimeOffset ConfiguredAt { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
    public List<InstallationChannelBinding> Channels { get; set; } = [];
}

public sealed class InstallationChannelBinding
{
    public int Id { get; set; }
    public int SetupId { get; set; }
    public int SensorChannelId { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
}

public sealed class InstallationDeviceFault
{
    public int Id { get; set; }
    public int TripId { get; set; }
    public int StockSerialId { get; set; }
    public int? ReplacementStockSerialId { get; set; }
    public Guid? ProposedPointKey { get; set; }
    public int? ProposalLineId { get; set; }
    public int? RentalSupplementLineId { get; set; }
    public int? CropConversionLineNo { get; set; }
    public int LineKey => ProposalLineId ?? -(RentalSupplementLineId ?? CropConversionLineNo!.Value);
    public string Reason { get; set; } = "";
    public string? ImagesJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public int? ReportedByUserId { get; set; }
    public DateTimeOffset? SupplementRequestedAt { get; set; }
    public DateTimeOffset? SupplementReservedAt { get; set; }
}
