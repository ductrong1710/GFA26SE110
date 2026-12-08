using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.CropFlex;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Installations;

namespace FarmMonitoring.Application.Features.Consultations;

public sealed record OnlineReportContent(string FarmName, string Address, decimal? DeclaredArea, string AreaUnit,
    string? Crop, string? Description, string? MonitoringNeeds, string? Notes, string Verification,
    BoundaryPolygon? Boundary, double? Latitude, double? Longitude, OnlineReportZone[] Zones,
    EvidenceImageData[]? Images = null, double? PolygonAreaM2 = null, string? SurveyChannel = null,
    int? RentalMonths = null, DateTimeOffset? RequestedInstallationAt = null, int RentalPlanVersion = 0,
    int? DraftStep = null, DateTimeOffset? DraftSavedAt = null, OnlineReportDraftEditor? DraftEditor = null,
    FieldBoundaryPoint[]? FieldPoints = null, FieldBoundaryClosure? FieldClosure = null, string? BoundaryMethod = null,
    bool RentalPricesConfirmed = false, bool IsZoneExpansion = false, bool IsCropConversion = false, int VerificationVersion = 0, ProposedDevicePoint[]? DevicePoints = null,
    FarmDeviceProposal? FarmDevices = null, string[]? VerifiedFarmChecks = null);

public sealed record FarmDeviceProposal(OnlineReportDeviceRecommendation[] Devices,
    ProposedUavLandingPoint[] LandingPoints, ProposedUavGatewayMount[] GatewayMounts, ApprovedRentalFarm? Pricing = null);

public sealed record OnlineReportDraftEditor(OnlineReportZone? Zone = null, bool CreatingZone = false,
    OnlineReportZone? DrawingZone = null, OnlineReportDraftMap? Map = null, FieldBoundaryDraft? FieldBoundary = null,
    FieldBoundaryDraft? BoundaryEdit = null, bool ZonePaused = false, string? SelectedTarget = null);

public sealed record FieldBoundaryDraft(string Target, FieldBoundaryPoint[] Points,
    FieldBoundaryPoint? PendingPoint = null, string Status = "NOT_STARTED", FieldBoundaryClosure? Closure = null,
    string? ReplacementPointId = null, string? Method = null);
public sealed record FieldBoundaryPoint(double Longitude, double Latitude, string Source, double? Accuracy = null,
    DateTimeOffset? CollectedAt = null, int? CollectorId = null, string? Note = null,
    int? Sequence = null, string Status = "CONFIRMED", DateTimeOffset? ConfirmedAt = null,
    int? ConfirmedBy = null, double? OriginalLongitude = null, double? OriginalLatitude = null,
    double? GpsAccuracy = null, bool Adjusted = false, string? Id = null, string? OriginPointId = null);
public sealed record FieldBoundaryClosure(DateTimeOffset ClosedAt, FieldBoundaryPoint StartPoint,
    FieldBoundaryPoint ClosingPoint, double DistanceMeters);
public sealed record BoundaryRuntimeOptions(bool AllowSimulation);

public sealed record OnlineReportDraftMap(string Target, bool Editing, double[][] Points);

public sealed record OnlineReportZone(Guid Key, string Name, string? Crop, decimal? DeclaredAreaHa, string? Growth,
    string? Terrain, string? Description, string? CropCondition, string Power, string? PowerNotes,
    string[]? Monitoring, string? OtherMonitoring, string? Problem, string? Reason, string? ToVerify,
    string?     Notes, string Verification, BoundaryPolygon? Boundary, double? PolygonAreaM2 = null,
    OnlineReportDeviceRecommendation[]? DeviceRecommendations = null, int? RentalMonths = null,
    decimal? MonthlyRentalTotalVnd = null, decimal? EstimatedRentalTotalVnd = null, FieldBoundaryPoint[]? FieldPoints = null,
    FieldBoundaryClosure? FieldClosure = null, string? BoundaryMethod = null,
    ZoneCropFlexChoice? CropFlex = null, ZoneCropFlexSnapshot? CropFlexSnapshot = null, string[]? VerifiedChecks = null);

public sealed record ReportCropFlexPolicy(int PolicyVersionId, string PolicyVersionCode, DateTimeOffset EffectiveAt,
    CropFlexTerms Basic, CropFlexTerms Standard, CropFlexTerms Premium);

public sealed record ZoneCropFlexChoice(string PackageCode, int? PolicyVersionId = null, string? PolicyVersionCode = null,
    CropFlexTerms? PreviewTerms = null);

public sealed record ZoneCropFlexSnapshot(string PackageCode, int? PolicyVersionId, string? PolicyVersionCode,
    int PackageRateBps, int SupportRateBps, int SupportMultiplier, long RentalBaseVnd,
    long EnrollmentFeeVnd, long SupportLimitVnd, long ZoneTotalVnd);

public sealed class CropFlexVersionConflict() : Exception("Chính sách CropFlex đã thay đổi. Vui lòng đối chiếu và xác nhận lại.");

public sealed record OnlineReportDeviceRecommendation(int? PublicContentId, int Quantity, string? InstallationLocation,
    string? ProductName = null, int? PriceRevision = null, decimal? MonthlyRentVnd = null, string? Sku = null,
    string? MeasurementsJson = null, string? TechnicalSpecifications = null, int? InventoryDeviceTypeId = null, string? DeploymentRole = null,
    string? DriverCode = null, string? SensorBoardCode = null);

public sealed record SaveOnlineReport(int ExpectedVersion, OnlineReportContent Content, int? ExpectedProcessingVersion = null, bool ConfirmCurrentPrices = false);
public sealed record OnlineReportVersion(int ExpectedVersion, int? ExpectedProcessingVersion = null);
public sealed record ReviewOnlineReport(int ExpectedVersion, bool Approve, string? Note, int? ExpectedDepositPolicyVersionId = null,
    int? ExpectedProcessingVersion = null);
public sealed record OnlineReportResponse(int Id, int ConsultationId, int Revision, int Version, string Status,
    int EngineerId, string EngineerName, DateTimeOffset CreatedAt, DateTimeOffset? SubmittedAt,
    int? ReviewerId, DateTimeOffset? ReviewedAt, string? ReviewNote, OnlineReportContent Content, SurveyCheck[]? SurveyChecks = null, SurveyVerificationView? ApprovedVerification = null, OnlineReportHistoryItem[]? History = null);


public sealed record OnlineReportHistoryItem(int Id, int Revision, string Status, DateTimeOffset? SubmittedAt, DateTimeOffset? ReviewedAt, string? ReviewNote);

public sealed record ProposedDevicePoint(Guid Key, Guid ZoneKey, int PublicContentId, decimal Latitude, decimal Longitude, Guid? SensorGatewayKey = null);
