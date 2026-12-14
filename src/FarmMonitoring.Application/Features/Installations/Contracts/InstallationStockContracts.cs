using FarmMonitoring.Application.Common;

namespace FarmMonitoring.Application.Features.Installations;

public sealed record StockPreparationEntry(int? ProposalLineId, int TypeId, string[] Serials, string? Reason = null);
public sealed record SaveStockPreparation(int ExpectedRevision, StockPreparationEntry[] Entries, string? Note);
public sealed record StockSpareQuantity(int TypeId, int Quantity, string? Reason = null);
public sealed record RequestStockQuantities(int ExpectedRevision, StockSpareQuantity[] Spares, bool UseConfirmedHold = false);
public sealed record ConfirmStockPickup(int ExpectedRevision, int ReportId, bool ReceivedInFull);
public sealed record StockDiscrepancyItem(string Serial, string Reason);
public sealed record StockDiscrepancy(int ExpectedRevision, int ReportId, string? Serial = null, string? Reason = null,
    StockDiscrepancyItem[]? Items = null);
public sealed record CheckStockSerial(int TypeId, string Serial, int? ProposalLineId = null);
public sealed record StockSerialCheck(bool Valid, string Message);
public sealed record ReviewStockPreparation(int ExpectedVersion, bool Approve, string? Reason, int? ExpectedJobRevision = null,
    bool ResolveDiscrepancy = false, bool CancelAllocation = false);
public sealed record StockPreparationRequirement(int LineId, int? ZoneId, string ZoneName, int TypeId, string Name, string? Sku, int Quantity,
    string EquipmentScope = "ZONE");
public sealed record StockPreparationType(int Id, string Name, string? Sku, bool HasImage, int Available, int HeldForJob = 0, int? Allocatable = null);
public sealed record StockPreparationHistory(int Id, int Version, string Status, DateTimeOffset? SubmittedAt, DateTimeOffset? ReviewedAt,
    string? ReviewedBy, string? ReviewReason);
public sealed record StockPreparationReport(int Id, int Version, string Status, string Note, IReadOnlyList<StockPreparationEntry> Entries,
    DateTimeOffset? SubmittedAt, DateTimeOffset? ReviewedAt, string? ReviewedBy, string? ReviewReason,
    IReadOnlyList<StockSpareQuantity>? SpareQuantities = null);
public sealed record StockPreparationView(int JobId, int JobRevision, string JobStatus, string FarmName, string TechnicianName,
    IReadOnlyList<StockPreparationRequirement> Requirements, IReadOnlyList<StockPreparationType> Types,
    StockPreparationReport? Report, IReadOnlyList<StockPreparationHistory> History, bool Supplement = false,
    DateTimeOffset? SerialEntryOpensAt = null, bool RequiresQuantityApproval = false, DateTimeOffset? ServerTime = null,
    bool CanRequestQuantities = false, string? QuantityRequestBlockedReason = null,
    bool? CanReceiveEquipment = null, string? EquipmentPickupBlockedReason = null,
    bool CanUseConfirmedHold = false, int? AuthorizedHoldId = null, bool AutomaticAllocation = false,
    DateTimeOffset? ReceivedAt = null, string? PickupIssue = null);
public sealed record StockPreparationSummary(int Id, int JobId, string TechnicianName, string FarmName, int MainCount, int SpareCount,
    DateTimeOffset? SubmittedAt, string Status);
public sealed record StockPreparationPhoto(byte[] Bytes, string ContentType);

public interface IInstallationStockRepository
{
    Task<StockPreparationView> TechnicianViewAsync(int jobId, int actor, CancellationToken ct);
    Task<StockPreparationView> RequestQuantitiesAsync(int jobId, int actor, RequestStockQuantities request, DateTimeOffset now, CancellationToken ct);
    Task<StockPreparationView> ReceiveAsync(int jobId, int actor, ConfirmStockPickup request, DateTimeOffset now, CancellationToken ct);
    Task<StockPreparationView> FlagAsync(int jobId, int actor, StockDiscrepancy request, DateTimeOffset now, CancellationToken ct);
    Task<StockSerialCheck> CheckAsync(int jobId, int actor, CheckStockSerial request, CancellationToken ct);
    Task<IReadOnlyList<string>> ListSerialsAsync(int jobId, int actor, int typeId, int? proposalLineId, string? search, CancellationToken ct);
    Task<StockPreparationView> SaveAsync(int jobId, int actor, SaveStockPreparation request, bool submit, DateTimeOffset now, CancellationToken ct);
    Task<StockPreparationPhoto> PhotoAsync(int jobId, int typeId, int actor, CancellationToken ct);
    Task<PagedResult<StockPreparationSummary>> ListAsync(int actor, PageQuery query, CancellationToken ct);
    Task<StockPreparationView> AdminViewAsync(int reportId, int actor, CancellationToken ct);
    Task ReviewAsync(int reportId, int actor, ReviewStockPreparation request, DateTimeOffset now, CancellationToken ct);
}
