using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository(AppDbContext db, IInstallationJobRepository jobs,
    IRentalEntitlementService entitlements, IPayOsClient payOs, ElectronicRentalRepository rentals, FarmRentalTestingOptions? farmRentalTesting = null) : IInstallationFieldRepository
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private DbSet<InstallationTrip> Trips => db.Set<InstallationTrip>();
    private DbSet<InstallationDeviceSetup> Setups => db.Set<InstallationDeviceSetup>();
    private DbSet<InstallationDeviceFault> Faults => db.Set<InstallationDeviceFault>();

    private sealed record Scope(InstallationJob Job, InstallationRequest Request, bool Technician, bool Admin, RentalZoneExpansion? Expansion = null);
    private sealed record Line(int Id, int? ZoneId, int TypeId, int Quantity, string[] Measurements, string Name, string? Sku, string? DeploymentRole = null, int? PublicContentId = null);
    private sealed record Layout(Line[] Lines, FieldZone[] Zones, BoundaryPolygon? Farm, InstallationSurveyGeometry? Survey = null, SurveyCheck[]? Checks = null);
    private const string Pending = "PENDING";
    private const string Approved = "APPROVED";
    private const string Returned = "RETURNED";

    private async Task<Scope> ScopeAsync(int jobId, int actor, bool write, CancellationToken ct)
    {
        if (write)
            await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actor} FOR UPDATE").LoadAsync(ct);
        var roles = await db.UserRoles.Where(x => x.UserId == actor && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
        var job = await (write
                ? db.InstallationJobs.FromSqlInterpolated($"SELECT * FROM installation_jobs WHERE id = {jobId} FOR UPDATE")
                : db.InstallationJobs.AsNoTracking()).SingleOrDefaultAsync(x => x.Id == jobId, ct)
            ?? throw new NotFoundException("Không tìm thấy nhiệm vụ lắp đặt.");
        var technician = roles.Contains(RoleNames.Technician) && job.TechnicianId == actor;
        var admin = roles.Contains(RoleNames.FarmAdministrator);
        if (!technician && !admin) throw AccessDeniedException.OutsideScope();
        var request = await db.InstallationRequests.AsNoTracking().Include(x => x.Farm)
            .Include(x => x.Proposal).ThenInclude(x => x.Lines)
            .SingleAsync(x => x.Id == job.InstallationRequestId, ct);
        if ((request.SurveyZoneLinksJson is null && request.RentalSupplementId is null) || job.TripPlanJson is null)
            throw new ConflictException("Nhiệm vụ này thuộc luồng lắp đặt lịch sử.");
        var expansion = await ZoneExpansionRepository.ForProposalAsync(db, request.ProposalId, ct);
        return new(job, request, technician, admin, expansion);
    }

    private static void Require(Scope scope, bool admin, int revision)
    {
        if (admin ? !scope.Admin : !scope.Technician) throw AccessDeniedException.OutsideScope();
        if (scope.Job.Revision != revision) throw new ConflictException("Nhiệm vụ đã thay đổi. Hãy tải lại.");
    }

    private async Task<Layout> LayoutAsync(Scope scope, CancellationToken ct)
    {
        var request = scope.Request;
        if (request.RentalSupplementId is int supplement)
        {
            var sourceRow = await db.Set<RentalSupplement>().AsNoTracking().Include(x => x.RentalZone)
                .Include(x => x.Quotes).Include(x => x.Lines).SingleAsync(x => x.Id == supplement, ct);
            var price = RentalSupplementRepository.ReadQuote(sourceRow.Quotes.MaxBy(x => x.Version)!);
            var zone = await db.Zones.AsNoTracking().SingleAsync(x => x.Id == sourceRow.RentalZone.ZoneId && x.FarmId == request.FarmId, ct);
            var crop = await db.Set<SurveyZone>().Where(x => x.Id == sourceRow.RentalZone.SurveyZoneId).Select(x => x.Crop).SingleAsync(ct);
            return new(price.Lines.Select(x => new Line(-sourceRow.Lines.Single(l => l.ProductId == x.ProductId).Id,
                zone.Id, x.TypeId, x.Quantity, Read<string[]>(x.MeasurementsJson ?? "[]").Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                x.Title, x.Sku)).ToArray(), [new FieldZone(zone.Id, zone.Name, crop, BoundaryGeometry.Deserialize(zone.BoundaryGeoJson))],
                BoundaryGeometry.Deserialize(request.Farm.BoundaryGeoJson));
        }
        var links = Read<Dictionary<int, int>>(request.SurveyZoneLinksJson!);
        var approved = Read<ApprovedRentalZone[]>(request.Proposal.ApprovedRentalZonesJson!);
        var farmEquipment = request.Proposal.ApprovedRentalFarmJson is { } sharedJson ? Read<ApprovedRentalFarm>(sharedJson) : null;
        var ids = links.Values.ToArray();
        var zones = await db.Zones.AsNoTracking().Where(x => x.FarmId == request.FarmId && ids.Contains(x.Id)).ToArrayAsync(ct);
        var source = await db.Set<OnlineConsultationReport>().AsNoTracking().SingleAsync(x => x.Id == request.Proposal.SourceReportId, ct);
        var survey = ConsultationRepository.ReadContent(source);
        var lines = request.Proposal.Lines.OrderBy(x => x.Id).Select(row =>
        {
            var shared = row.EquipmentScope == "FARM";
            var zone = shared ? null : approved.Single(x => x.SurveyZoneId == row.SurveyZoneId);
            var item = (shared ? farmEquipment?.Devices : zone?.Devices)?
                .SingleOrDefault(x => x.Snapshot.PublicContentId == row.PublicContentId)?.Snapshot
                ?? throw new ConflictException("Dòng thiết bị không khớp snapshot phương án đã duyệt.");
            return new Line(row.Id, zone is null ? null : links[zone.SurveyZoneId], item.InventoryDeviceTypeId!.Value, row.Quantity,
                Read<string[]>(item.MeasurementsJson ?? "[]").Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                item.ProductName ?? row.DeviceType, item.Sku, item.DeploymentRole, item.PublicContentId);
        }).ToArray();
        var surveyZones = zones.Select(zone =>
        {
            var sourceKey = approved.Single(x => links[x.SurveyZoneId] == zone.Id).SourceZoneKey;
            var surveyed = survey.Zones.Single(x => x.Key == sourceKey);
            return new FieldZone(zone.Id, zone.Name, surveyed.Crop, surveyed.Boundary, surveyed.DeclaredAreaHa,
                surveyed.DeclaredAreaHa is decimal ha ? (double)ha * 10000 : surveyed.PolygonAreaM2);
        }).ToArray();
        var reference = new InstallationSurveyGeometry(request.FarmId, request.Farm.Name, survey.Address, survey.Boundary,
            survey.DeclaredArea is decimal area ? (double)area * (survey.AreaUnit == "ha" ? 10000 : 1) : survey.PolygonAreaM2,
            request.Farm.Latitude, request.Farm.Longitude, surveyZones, FarmReadOnly: scope.Expansion is not null);
        var zoneIds = approved.ToDictionary(z => z.SourceZoneKey, z => links[z.SurveyZoneId]);
        var points = (survey.DevicePoints ?? []).Where(point => zoneIds.ContainsKey(point.ZoneKey))
            .Join(lines.Where(line => line.ZoneId.HasValue), point => (Zone: zoneIds[point.ZoneKey], Product: (int?)point.PublicContentId),
                line => (Zone: line.ZoneId!.Value, Product: line.PublicContentId),
                (point, line) => new SurveyDevicePointReference(point.Key, line.ZoneId!.Value, line.Id, line.Sku,
                    point.Latitude, point.Longitude, point.SensorGatewayKey, Name: line.Name));
        if (survey.FarmDevices is { } sharedDevices)
        {
            var farmLines = lines.Where(line => !line.ZoneId.HasValue).ToDictionary(line => line.PublicContentId!.Value);
            var landingPoints = sharedDevices.LandingPoints.Where(point => farmLines.ContainsKey(point.PublicContentId))
                .Select(point =>
                {
                    var line = farmLines[point.PublicContentId];
                    return new SurveyDevicePointReference(point.Key, null, line.Id, line.Sku,
                        point.Latitude, point.Longitude, null, "FARM", line.Name);
                });
            // Approved mounts have no key of their own. The source revision and slot distinguish even identical mounts.
            var mounts = sharedDevices.GatewayMounts.Select((mount, index) => (mount, index))
                .Where(item => farmLines.ContainsKey(item.mount.PublicContentId)).Select(item =>
                {
                    var line = farmLines[item.mount.PublicContentId];
                    var slotKey = new Guid(source.Id, (short)(item.index + 1), 0, [0, 0, 0, 0, 0, 0, 0, 0]);
                    return new SurveyDevicePointReference(slotKey, null, line.Id, line.Sku,
                        null, null, null, "FARM", line.Name, item.mount.UavLandingPointKey);
                });
            points = points.Concat(landingPoints).Concat(mounts);
        }
        return new(lines, surveyZones, survey.Boundary, reference with { ProposedDevicePoints = points.ToArray() },
            survey.RentalPlanVersion > 0 ? SurveyVerification.Build(survey, zoneIds) : null);
    }

    private IQueryable<InstallationStockSerial> ApprovedSerials(int jobId) => db.Set<InstallationStockSerial>()
        .Where(x => x.Report.JobId == jobId && x.Report.Status == InstallationStockReportStatus.Approved);

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Json)!;
    private static string Write<T>(T value) => JsonSerializer.Serialize(value, Json);
    private static EvidenceImageData[] Images(EvidenceImageData[]? raw) =>
        EvidenceImages.Encode(EvidenceImages.Decode(raw)).ToArray();

    private static FieldTripView TripView(InstallationTrip trip) => new(trip.Id, trip.Number, Read<InstallationTripPlan>(trip.PlanJson),
        trip.DepartedAt, trip.ArrivedAt, trip.InstallationStartedAt, trip.InstallationCompletedAt, trip.ReturnStartedAt, trip.ReturnedAt);

    private async Task<InstallationTrip> LatestTripAsync(int jobId, CancellationToken ct) =>
        await Trips.Where(x => x.JobId == jobId).OrderByDescending(x => x.Number).FirstOrDefaultAsync(ct)
        ?? throw new ConflictException("Chưa bắt đầu chuyến công tác.");

    private async Task RequireInstallationAsync(int jobId, CancellationToken ct)
    {
        var trip = await LatestTripAsync(jobId, ct);
        if (trip.InstallationStartedAt is null || trip.InstallationCompletedAt is not null)
            throw new ConflictException("Chỉ thao tác được trong lúc đang lắp đặt.");
    }

    public async Task TransitionAsync(int jobId, int actor, string action, FieldVersion request, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        Require(scope, false, request.ExpectedRevision);
        var job = scope.Job;
        if (action == "depart")
        {
            if (job.Status.CurrentStatus() != InstallationJobStatus.READY_TO_TRAVEL ||
                !await ApprovedSerials(job.Id).AnyAsync(x => x.ReleasedAt == null && x.Device.Status == InventoryDeviceStatus.Issued, ct))
                throw new ConflictException("Nhiệm vụ chưa được duyệt xuất kho.");
            if (await Trips.AnyAsync(x => x.TechnicianId == actor && x.DepartedAt != null && x.ReturnedAt == null, ct))
                throw new ConflictException("Kỹ thuật viên còn chuyến công tác chưa về trụ sở.");
            var trip = await Trips.SingleOrDefaultAsync(x => x.JobId == jobId && x.ReturnedAt == null, ct);
            if (trip is null)
            {
                var previous = await Trips.Where(x => x.JobId == jobId).MaxAsync(x => (int?)x.Number, ct) ?? 0;
                trip = new InstallationTrip { JobId = jobId, Number = previous + 1, TechnicianId = actor, PlanJson = job.TripPlanJson! };
                Trips.Add(trip);
            }
            trip.DepartedAt = now;
            job.Status = InstallationJobStatus.TRAVELING;
        }
        else
        {
            var trip = await LatestTripAsync(jobId, ct);
            switch (action)
            {
                case "arrive" when trip.DepartedAt != null && trip.ArrivedAt == null:
                    var images = Images(request.Images);
                    if (images.Length == 0) throw new ValidationException("Cần ảnh minh chứng đã đến trang trại.");
                    trip.ArrivedAt = now;
                    trip.ArrivalImagesJson = Write(images);
                    job.Status = InstallationJobStatus.AT_FARM;
                    break;
                case "start-installation" when trip.ArrivedAt != null && trip.InstallationStartedAt == null:
                    trip.InstallationStartedAt = now;
                    job.Status = InstallationJobStatus.IN_PROGRESS;
                    break;
                case "start-return" when trip.InstallationCompletedAt != null && trip.ReturnStartedAt == null:
                    trip.ReturnStartedAt = now;
                    break;
                case "finish-return" when trip.ReturnStartedAt != null && trip.ReturnedAt == null:
                    if (trip.TechnicianId != actor)
                        throw new ConflictException("Chỉ kỹ thuật viên của chuyến công tác được xác nhận trở về.");
                    await FinishStockReturnAsync(jobId, trip, request.StockReturns, actor, now, ct);
                    trip.ReturnedAt = now;
                    break;
                default:
                    throw new ConflictException("Thao tác không phù hợp với tiến độ chuyến công tác.");
            }
        }
        job.Revision++;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<FieldWorkView> GetAsync(int jobId, int actor, DateTimeOffset now, CancellationToken ct)
    {
        var scope = await ScopeAsync(jobId, actor, false, ct);
        var layout = await LayoutAsync(scope, ct);
        var trips = await Trips.AsNoTracking().Where(x => x.JobId == jobId).OrderBy(x => x.Number).ToArrayAsync(ct);
        var reports = await db.InstallationReports.AsNoTracking().Where(x => x.JobId == jobId && x.FieldTripId != null)
            .OrderByDescending(x => x.Revision).ToArrayAsync(ct);
        var draft = scope.Technician ? Draft(trips.LastOrDefault()?.ReportDraftJson) : null;
        var latestReport = reports.FirstOrDefault();
        var stored = Snapshot(latestReport?.FieldSnapshotJson);
        var required = layout.Survey is not null && (scope.Job.Status == InstallationJobStatus.REWORK ||
            latestReport?.Approved != true || latestReport.FieldComplete != true || stored?.ActualGeometry is not null);
        var actual = draft?.Geometry ?? stored?.ActualGeometry;
        if (required) layout = WithActualGeometry(layout, actual);
        var devices = await DevicesAsync(scope, layout, ct);
        var faults = await FaultViewsAsync(jobId, ct);
        var remote = scope.Technician ? await RemoteResolutionAsync(scope.Job, ct) : null;
        var tripViews = trips.Length > 0 ? trips.Select(TripView).ToArray() :
            [new FieldTripView(0, 1, Read<InstallationTripPlan>(scope.Job.TripPlanJson!), null, null, null, null, null, null)];
        var verifying = scope.Technician && scope.Job.Status is InstallationJobStatus.IN_PROGRESS or InstallationJobStatus.REWORK;
        var verification = layout.Checks is { Length: > 0 } checks && (verifying || stored?.Verification is not null)
            ? SurveyVerification.View(checks, draft?.Verification ?? stored?.Verification?.Results ?? [], actual, layout.Survey) : null;
        var attempt = await LatestTestAsync(jobId, ct);
        var block = await ReportBlockAsync(required ? layout : layout with { Survey = null }, devices, actual, verification,
            attempt, now, ct, review: scope.Job.Status == InstallationJobStatus.REWORK);
        var attempts = attempt is null ? [] : await TestAttempts.AsNoTracking().Where(row => row.InstallationJobId == jobId).ToArrayAsync(ct);
        var result = attempt is null ? null : Evidence(attempt).Results;
        var entries = attempts.SelectMany(row => Evidence(row).Remediations ?? []).ToArray();
        var reporting = attempt?.State is not (InstallationTestState.Prepared or InstallationTestState.Flying or InstallationTestState.Syncing);
        var readiness = new FieldReportReadiness(reporting ? block.Reason : "Chờ lần kiểm thử đang thực hiện kết thúc.",
            reporting ? block.WorkArea : "tests", devices.Count(device => device.PositionConfirmed),
            result?.Count(row => row.Status == InstallationTestSensorStatus.Passed), result?.Length,
            entries.Count(entry => entry.Action == "repair"), entries.Count(entry => entry.Action == "replace"),
            result?.Count(row => row.Status != InstallationTestSensorStatus.Passed) ?? 0, reporting,
            entries.Count(entry => entry.Action == "unresolved"));
        var stockReturns = trips.LastOrDefault() is { ReturnStartedAt: not null, ReturnedAt: null } returning
            ? await StockReturnQuery(jobId, returning).Select(row => new FieldStockReturnCandidate(
                row.Id, row.Device.DeviceCode, db.Set<InventoryDeviceType>().Where(type => type.Id == row.Device.ProductId)
                    .Select(type => type.Title).Single(), db.Set<InventoryDeviceType>().Where(type => type.Id == row.Device.ProductId)
                    .Select(type => type.Sku).Single(), row.Device.Status == InventoryDeviceStatus.Damaged ? "damaged" :
                    row.ProposalLineId == null && row.RentalSupplementLineId == null ? "good" : "missing")).ToArrayAsync(ct) : null;
        var retained = stockReturns is null ? 0 : await ApprovedSerials(jobId).CountAsync(row =>
            row.ReleasedAt == null && Setups.Any(setup => setup.StockSerialId == row.Id && setup.ReleasedAt == null), ct);
        return new(scope.Job.Revision, scope.Job.Status.CurrentStatus().ToString(), scope.Technician, scope.Admin, now,
            tripViews, layout.Zones, layout.Farm, Requirements(layout), devices, faults.Select(x => x with { Images = null }).ToArray(),
            reports.Select(ReportView).ToArray(), draft?.Report, block.Reason is null,
            remote is null ? null : remote.OtherIssue ? devices.Where(IsMain).Select(x => x.SerialId).ToArray() : remote.AffectedSerialIds,
            required, actual, layout.Survey, verification, CanConfigureFarm(scope), readiness, stockReturns, retained);
    }

    private bool CanConfigureFarm(Scope scope) =>
        scope.Technician && scope.Expansion is null && farmRentalTesting?.Enabled == true;

    private static Layout WithActualGeometry(Layout layout, InstallationGeometry? actual) => layout with
    {
        Farm = layout.Survey?.FarmReadOnly == true ? layout.Survey.Boundary : actual?.Farm is { ConfirmedOnSite: true } farm ? farm.Boundary : null,
        Zones = layout.Zones.Select(zone =>
        {
            var shape = actual?.Zones.SingleOrDefault(x => x.ZoneId == zone.Id)?.Shape;
            return zone with { Boundary = shape?.ConfirmedOnSite == true ? shape.Boundary : null, ActualAreaM2 = shape?.AreaM2 };
        }).ToArray()
    };

    private static StoredFieldReportDraft? Draft(string? json)
    {
        if (json is null) return null;
        using var document = JsonDocument.Parse(json);
        return document.RootElement.TryGetProperty("report", out _) ? Read<StoredFieldReportDraft>(json) :
            new(Read<FieldReportInput>(json), null);
    }

    private static ReportSnapshot? Snapshot(string? json) => json is null ? null : Read<ReportSnapshot>(json);

    private async Task<ReportSnapshot?> LatestSnapshotAsync(int jobId, CancellationToken ct) => Snapshot(await db.InstallationReports
        .Where(x => x.JobId == jobId && x.FieldTripId != null).OrderByDescending(x => x.Revision)
        .Select(x => x.FieldSnapshotJson).FirstOrDefaultAsync(ct));

    private static FieldRequirement[] Requirements(Layout layout) => layout.Lines
        .Select(x => new FieldRequirement(x.Id, x.ZoneId, x.Quantity, x.Name, x.Sku, x.ZoneId.HasValue ? "ZONE" : "FARM")).ToArray();
}
