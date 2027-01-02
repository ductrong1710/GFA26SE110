using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Farms;

namespace FarmMonitoring.Application.Features.Installations;

public sealed record FieldVersion(int ExpectedRevision, EvidenceImageData[]? Images = null, FieldStockReturn[]? StockReturns = null);
public sealed record FieldStockReturn(int SerialId, string Condition, string? Reason = null);
public sealed record FieldStockReturnCandidate(int SerialId, string Serial, string Name, string? Sku, string Condition, bool CanReturnGood = false, string? Reason = null, bool RequiresMissingReason = false);
public sealed record FieldStockSummary(int Received, int Installed, int SpareUsed, int SpareUnused, int Damaged, int Missing, int Pending);
public sealed record FieldChannel(string MeasurementCode, string ChannelCode);
public sealed record FieldSetup(int ExpectedRevision, string Kind, string? HardwareCode, decimal? Latitude, decimal? Longitude,
    FieldChannel[]? Channels, bool FunctionalCheck, string? Notes, int? UavGatewayId = null, int? SensorGatewayId = null,
    decimal? RawGpsLatitude = null, decimal? RawGpsLongitude = null, string? PositionAdjustmentReason = null, Guid? ProposedPointKey = null,
    int? PhysicalSerialId = null);
public sealed record FieldFault(int ExpectedRevision, int? ReplacementSerialId, string Reason, EvidenceImageData[]? Images);
public sealed record CropFieldAction(int SetupId, string Note, decimal? Latitude = null, decimal? Longitude = null);
public sealed record CropFieldRequirement(int SetupId, string Action, string Serial, string Name, decimal Latitude, decimal Longitude);
public sealed record FieldWiring(int GatewaySerialId, int SensorSerialId, string Pin);
public sealed record FieldReportInput(int ExpectedRevision, bool Complete, string? Notes, string? Reason,
    DateTimeOffset? ProposedReturnVisitAt, EvidenceImageData[]? Images, InstallationGeometryInput? Geometry = null,
    VerificationInput[]? Verification = null, CropFieldAction[]? CropActions = null, FieldWiring[]? Wiring = null,
    bool RetryAutomaticSetup = false, int? ReturnPreparationMinutes = null, int? ReturnInstallationMinutes = null);
public sealed record StoredFieldReportDraft(FieldReportInput Report, InstallationGeometry? Geometry, VerificationResult[]? Verification = null,
    Dictionary<int, string>? SetupIssues = null);
public sealed record FieldDecision(int ExpectedRevision, int ReportId, bool Accept, string? Reason);
public sealed record FieldTripView(int Id, int Number, InstallationTripPlan Plan, DateTimeOffset? DepartedAt, DateTimeOffset? ArrivedAt,
    DateTimeOffset? InstallationStartedAt, DateTimeOffset? InstallationCompletedAt, DateTimeOffset? ReturnStartedAt, DateTimeOffset? ReturnedAt);
public sealed record FieldReading(string MeasurementCode, string Name, string? Unit, string ChannelCode, decimal? Value, DateTimeOffset? MeasuredAt,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool Simulated = false);
public sealed record FieldDevice(int SerialId, int? LineId, int? ZoneId, int TypeId, string? Sku, string Name, string Serial,
    string[] Measurements, string? HardwareCode, decimal? Latitude, decimal? Longitude, bool Passed,
    IReadOnlyList<FieldReading> Readings, string? Notes, int? SensorNodeId = null,
    decimal? RawGpsLatitude = null, decimal? RawGpsLongitude = null, string? PositionAdjustmentReason = null, string? DeploymentRole = null,
    int? GatewayId = null, string? GatewayType = null, int? UavGatewayId = null, int? SensorGatewayId = null, Guid? ProposedPointKey = null,
    string EquipmentScope = "ZONE", int? ConfirmedByUserId = null, DateTimeOffset? ConfirmedAt = null, bool PositionConfirmed = false,
    bool HasImage = false, bool IsSupplementReplacement = false, int? SetupId = null, IReadOnlyList<FieldReading>? LatestReadings = null,
    string? DriverCode = null, string? SensorBoardCode = null);
public sealed record FieldZone(int Id, string Name, string? Crop, BoundaryPolygon? Boundary, decimal? DeclaredAreaHa = null, double? SurveyAreaM2 = null, double? ActualAreaM2 = null);
public sealed record FieldRequirement(int LineId, int? ZoneId, int Quantity, string Name, string? Sku,
    string EquipmentScope = "ZONE", int TypeId = 0);
public sealed record FieldShortage(int LineId, int? ZoneId, int TypeId, string Name, string? Sku, int Required, int Passed, int Missing,
    int? Retained = null, int? ReplacementRequired = null);
public sealed record FieldFaultView(int SerialId, int LineId, string Serial, string? ReplacementSerial, string Reason, DateTimeOffset CreatedAt,
    EvidenceImageData[]? Images, int TypeId, string? Sku, bool NeedsReceipt, bool Requested, bool Reserved,
    int? ZoneId = null, int? ReportedByUserId = null, string? Name = null, bool HasImage = false);
public sealed record FieldReportView(int Id, int TripId, int Revision, bool Complete, string Notes, string? Reason,
    DateTimeOffset? ProposedReturnVisitAt, string Status, string? ReviewNote, DateTimeOffset CreatedAt,
    int? TechnicianId = null, DateTimeOffset? ReviewedAt = null);
public sealed record FieldReportReadiness(string? Reason, string? WorkArea, int Installed, int? Passed, int? Total,
    int Repairs, int Replacements, int Unresolved, bool CanSubmit = true, int HistoricalUnresolved = 0);
public sealed record FieldReturnPlanInput(DateTimeOffset AppointmentAt, int PreparationMinutes, int InstallationMinutes);
public sealed record FieldReturnVisitSuggestion(string Status, DateTimeOffset? ProposedReturnVisitAt, string? Reason);
public sealed record FieldWorkView(int Revision, string Status, bool CanWork, bool CanReview, DateTimeOffset ServerTime,
    IReadOnlyList<FieldTripView> Trips, IReadOnlyList<FieldZone> Zones, BoundaryPolygon? FarmBoundary,
    IReadOnlyList<FieldRequirement> Requirements, IReadOnlyList<FieldDevice> Devices, IReadOnlyList<FieldFaultView> Faults, IReadOnlyList<FieldReportView> Reports,
    FieldReportInput? Draft, bool CanComplete, int[]? RemoteSetupSerialIds = null,
    bool RequiresActualBoundary = false, InstallationGeometry? ActualGeometry = null, InstallationSurveyGeometry? SurveyGeometry = null,
    SurveyVerificationView? Verification = null, bool CanConfigureFarm = false, FieldReportReadiness? ReportReadiness = null,
    FieldStockReturnCandidate[]? StockReturns = null, int StockRetainedAtFarm = 0, CropFieldRequirement[]? CropRequirements = null,
    FieldStockReturnCandidate[]? CropWarehouseReturns = null, bool CanReturnFromException = false,
    FieldShortage[]? SupplementScope = null, FieldWiring[]? Wiring = null, FieldStockReturnCandidate[]? WarehousePending = null,
    FieldStockSummary? StockSummary = null, Dictionary<int, string>? SetupIssues = null, bool CanLinkFarm = false,
    bool FarmLinked = false, bool CanCreateSample = false, bool SampleBasis = false,
    FieldBoundaryProgress? BoundaryProgress = null, int? SamplePreviewId = null, bool InventorySample = false,
    bool SupportsAutomaticSupplement = false, FieldReturnVisitSuggestion? SupplementSchedule = null);

public sealed record FieldBoundaryProgress(bool Complete, int[] ConfirmedZoneIds)
{
    public static FieldBoundaryProgress From(InstallationGeometry geometry, int[] zoneIds) =>
        new(geometry.CompleteFor(zoneIds), geometry.Zones
            .Where(z => zoneIds.Contains(z.ZoneId) && z.Shape is { ConfirmedOnSite: true, Boundary: not null })
            .Select(z => z.ZoneId).ToArray());
}
public sealed record FieldReportDetail(FieldReportView Report, FieldTripView Trip, IReadOnlyList<FieldZone> Zones,
    IReadOnlyList<FieldRequirement> Requirements, IReadOnlyList<FieldDevice> Devices, IReadOnlyList<FieldFaultView> Faults,
    EvidenceImageData[] Images, EvidenceImageData[] ArrivalImages, BoundaryPolygon? FarmBoundary = null,
    InstallationGeometry? ActualGeometry = null, InstallationSurveyGeometry? SurveyGeometry = null, SurveyVerificationView? Verification = null,
    InstallationTestView[]? Tests = null, int? BasisTestId = null, string? FarmName = null, CropFieldAction[]? CropActions = null,
    FieldShortage[]? Shortages = null, FieldWiring[]? Wiring = null);

public sealed record SensorGatewayOption(string Code, string Name);

public interface IInstallationFieldRepository
{
    Task<(DeviceSetupView View, InstallationBootstrapTarget? Target)> DeviceSetupAsync(int jobId, int serialId, int actor, DateTimeOffset now, CancellationToken ct);
    Task<InstallationBootstrapTarget[]> ManagedSetupTargetsAsync(int gatewayId, DateTimeOffset now, CancellationToken ct);
    Task<DynamicSensorRevision> ReconcileSetupAsync(int gatewayId, int jobId, int serialId, DateTimeOffset now, CancellationToken ct);
    Task<InstallationBootstrapTarget> InstallationBootstrapTargetAsync(int jobId, int serialId, int actor, DateTimeOffset now, CancellationToken ct);
    Task<InstallationBootstrapTarget[]> InstallationBootstrapTargetsAsync(int jobId, int gatewayId, DateTimeOffset now, CancellationToken ct);
    Task<SensorGatewayOption[]> SensorGatewayOptionsAsync(int jobId, int serialId, int actor, CancellationToken ct);
    Task<SensorProvisioningOffer[]> SensorProvisioningAsync(int gatewayId, int afterId, DateTimeOffset now, CancellationToken ct);
    Task<SensorProvisioningOffer> AcknowledgeSensorProvisioningAsync(int gatewayId, int configurationId, SensorProvisioningAck input, DateTimeOffset now, CancellationToken ct);
    Task<InstallationTestView[]> TestsAsync(int jobId, int actor, DateTimeOffset now, CancellationToken ct);
    Task<InstallationTestRemediation> RemediationDetailAsync(int jobId, int attemptId, Guid requestId, int actor, CancellationToken ct);
    Task<InstallationTestRemediation> RemediateTestAsync(int jobId, int attemptId, int serialId, int actor,
        InstallationTestRemediationInput input, DateTimeOffset now, CancellationToken ct);
    Task<InstallationTestView> CreateSampleAsync(int jobId, int actor, PrepareInstallationTest input, DateTimeOffset now, CancellationToken ct);
    Task<InstallationTestView> PrepareTestAsync(int jobId, int actor, PrepareInstallationTest input, DateTimeOffset now, CancellationToken ct);
    Task<InstallationTestView> RetryTestAsync(int jobId, int attemptId, int actor, Guid requestId, DateTimeOffset now, CancellationToken ct);
    Task<InstallationTestView[]> PollTestsAsync(int gatewayId, DateTimeOffset now, CancellationToken ct);
    Task<InstallationTestDeviceResponse> TestDeviceEventAsync(int gatewayId, int attemptId, InstallationTestDeviceEvent input,
        TimeSpan timeout, DateTimeOffset now, CancellationToken ct);
    Task<FieldConnectionView> ConnectionsAsync(int jobId, int actor, DateTimeOffset now, CancellationToken ct);
    Task<DynamicSensorView> DynamicSensorsAsync(int jobId, int serialId, int actor, DateTimeOffset now, CancellationToken ct);
    Task<DynamicSensorRevision> SaveDynamicSensorsAsync(int jobId, int serialId, int actor, SaveDynamicSensors input, DateTimeOffset now, CancellationToken ct);
    Task AssignFieldUavAsync(int jobId, int actor, FieldUavAssignment input, DateTimeOffset now, CancellationToken ct);
    Task<FieldConfigurationVersion> SaveClusterAsync(int jobId, int serialId, int actor, FieldClusterInput input, DateTimeOffset now, CancellationToken ct);
    Task<FieldConfigurationVersion[]> DeviceConfigurationsAsync(int gatewayId, DateTimeOffset now, CancellationToken ct);
    Task<FieldConfigurationVersion> AcknowledgeConfigurationAsync(int gatewayId, int configurationId,
        FieldConfigurationAcknowledgement input, DateTimeOffset now, CancellationToken ct);
    Task<IReadOnlyList<AcceptanceSummary>> ListAcceptancesAsync(int actor, int? farmId, CancellationToken ct);
    Task<AcceptanceView> GetAcceptanceAsync(int jobId, int actor, int? roundId, CancellationToken ct);
    Task DecideAcceptanceAsync(int jobId, int actor, AcceptanceDecision request, DateTimeOffset now, CancellationToken ct);
    Task ResolveAcceptanceAsync(int jobId, int actor, AcceptanceResolution request, DateTimeOffset now, CancellationToken ct);
    Task<FieldWorkView> GetAsync(int jobId, int actor, DateTimeOffset now, CancellationToken ct);
    Task<FieldReturnVisitSuggestion> ReturnVisitSuggestionAsync(int jobId, int actor, DateTimeOffset now, CancellationToken ct);
    Task<EvidenceImageData[]> ArrivalImagesAsync(int jobId, int tripId, int actor, CancellationToken ct);
    Task<FieldReportDetail> ReportAsync(int jobId, int reportId, int actor, CancellationToken ct);
    Task<StockPreparationPhoto> DevicePhotoAsync(int jobId, int serialId, int actor, CancellationToken ct);
    Task TransitionAsync(int jobId, int actor, string action, FieldVersion request, DateTimeOffset now, CancellationToken ct);
    Task ConfigureAsync(int jobId, int serialId, int actor, FieldSetup request, DateTimeOffset now, CancellationToken ct);
    Task FaultAsync(int jobId, int serialId, int actor, FieldFault request, DateTimeOffset now, CancellationToken ct);
    Task SaveReportAsync(int jobId, int actor, FieldReportInput request, bool submit, DateTimeOffset now, CancellationToken ct);
    Task ReviewAsync(int jobId, int actor, FieldDecision request, DateTimeOffset now, CancellationToken ct);
    Task ReturnSupplementScheduleAsync(int jobId, int actor, FieldDecision request, DateTimeOffset now, CancellationToken ct);
    Task ReceiveBatchAsync(int jobId, int actor, FieldVersion request, DateTimeOffset now, CancellationToken ct);
    Task ReceiveStockAsync(int jobId, int serialId, int actor, FieldVersion request, DateTimeOffset now, CancellationToken ct);
    Task ScheduleAsync(int jobId, int actor, FieldSchedule request, DateTimeOffset now, CancellationToken ct);
    Task WarnOverrunsAsync(DateTimeOffset now, CancellationToken ct);
    Task ProcessAutomaticSupplementsAsync(DateTimeOffset now, CancellationToken ct);
    Task<InstallationTripPlan> PreviewReturnPlanAsync(int jobId, int actor, FieldReturnPlanInput input, DateTimeOffset now, CancellationToken ct);
}

public sealed record FieldSchedule(int ExpectedRevision, InstallationTripRequest Trip);
