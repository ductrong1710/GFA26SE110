using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Farms;

namespace FarmMonitoring.Application.Features.Installations;

public sealed record AcceptanceDecision(int RoundId, int ReportRevision, bool Agree, string? Note,
    int[]? SerialIds = null, bool OtherIssue = false, EvidenceImageData[]? Images = null, bool AcknowledgeSamplePayment = false);
public sealed record AcceptanceResolution(int RoundId, int ExpectedRevision, string Mode, string Note);
public sealed record AcceptanceSummary(int JobId, int RequestId, int FarmId, string FarmName);
public sealed record AcceptanceRound(int Id, int ReportId, int ReportRevision, string Outcome, DateTimeOffset OpenedAt,
    int? DecidedById, DateTimeOffset? DecidedAt, string? ConfirmationText, string? Note, int[] SerialIds, bool OtherIssue,
    string? Resolution, int? ResolvedById, DateTimeOffset? ResolvedAt, string? ResolutionNote);
public sealed record AcceptanceChannel(int Id, string Code, string Name, string? Unit, DateTimeOffset Since, decimal? Value, DateTimeOffset? MeasuredAt);
public sealed record AcceptanceDevice(int SerialId, int LineId, int? ZoneId, string Name, string Serial, string[] Measurements,
    decimal? Latitude, decimal? Longitude, bool Passed, IReadOnlyList<FieldReading> CheckedReadings, IReadOnlyList<AcceptanceChannel> Latest,
    string? Sku = null);
public sealed record AcceptanceView(int JobId, int RequestId, int JobRevision, string JobStatus, string FarmName, string Address,
    string CustomerName, BoundaryPolygon? FarmBoundary, DateTimeOffset? CompletedAt, DateTimeOffset? ReviewedAt, bool CanDecide,
    bool CanResolve, AcceptanceRound Round, IReadOnlyList<AcceptanceRound> History, IReadOnlyList<FieldZone> Zones,
    IReadOnlyList<FieldRequirement> Requirements, IReadOnlyList<AcceptanceDevice> Devices,
    EvidenceImageData[] InstallationImages, EvidenceImageData[] ComplaintImages, int? RentalSupplementId = null,
    double? FarmAreaM2 = null, bool HasActualGeometry = false, int? ZoneExpansionId = null,
    int? TestPassed = null, int? TestTotal = null, int? CropConversionId = null, CropFieldAction[]? CropActions = null, bool SampleBasis = false,
    bool CanAcceptSample = false);
