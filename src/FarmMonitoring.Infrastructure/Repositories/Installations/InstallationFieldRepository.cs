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
using Microsoft.Extensions.Logging;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository(AppDbContext db, IInstallationJobRepository jobs,
    IRentalEntitlementService entitlements, IPayOsClient payOs, ElectronicRentalRepository rentals, TimeProvider clock,
    FarmRentalTestingOptions? farmRentalTesting = null,
    Microsoft.Extensions.Hosting.IHostEnvironment? environment = null,
    Microsoft.Extensions.Configuration.IConfiguration? groundSettings = null,
    ILogger<InstallationFieldRepository>? logger = null) : IInstallationFieldRepository, IInstallationGroundTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private DbSet<InstallationTrip> Trips => db.Set<InstallationTrip>();
    private DbSet<InstallationDeviceSetup> Setups => db.Set<InstallationDeviceSetup>();
    private DbSet<InstallationDeviceFault> Faults => db.Set<InstallationDeviceFault>();

    private sealed record Scope(InstallationJob Job, InstallationRequest Request, bool Technician, bool Admin,
        RentalZoneExpansion? Expansion = null, CropConversionInstallation.Work? Crop = null, FarmPair? Pair = null);
    private sealed record FarmPair(string PiSerial, string PiCode, string UavSerial, string UavCode);
    private sealed record Line(int Id, int? ZoneId, int TypeId, int Quantity, string[] Measurements, string Name, string? Sku, string? DeploymentRole = null, int? PublicContentId = null);
    private sealed record Layout(Line[] Lines, FieldZone[] Zones, BoundaryPolygon? Farm, InstallationSurveyGeometry? Survey = null,
        SurveyCheck[]? Checks = null, CropConversionInstallation.Work? Crop = null);
    private const string Pending = "PENDING";
    private const string Approved = "APPROVED";
    private const string Returned = "RETURNED";

    private async Task<Scope> ScopeAsync(int jobId, int actor, bool write, CancellationToken ct, bool returning = false,
        bool includeLayout = true)
    {
        if (write)
        {
            await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actor} FOR NO KEY UPDATE").LoadAsync(ct);
            await CropConversionInstallation.LockForJobAsync(db, jobId, ct);
        }
        var rolesQuery = db.UserRoles.Where(x => x.UserId == actor && x.User.IsActive).Select(x => x.Role.Name);
        InstallationJob job;
        string[] roles;
        if (write)
        {
            roles = await rolesQuery.ToArrayAsync(ct);
            job = await db.InstallationJobs.FromSqlInterpolated($"SELECT * FROM installation_jobs WHERE id = {jobId} FOR UPDATE")
                .SingleOrDefaultAsync(x => x.Id == jobId, ct)
                ?? throw new NotFoundException("Không tìm thấy nhiệm vụ lắp đặt.");
        }
        else
        {
            var access = await db.InstallationJobs.AsNoTracking().Where(x => x.Id == jobId)
                .Select(x => new { Job = x, Roles = rolesQuery.ToArray() }).SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("Không tìm thấy nhiệm vụ lắp đặt.");
            (job, roles) = (access.Job, access.Roles);
        }
        var technician = roles.Contains(RoleNames.Technician) && job.TechnicianId == actor;
        var admin = roles.Contains(RoleNames.FarmAdministrator);
        if (!technician && !admin) throw AccessDeniedException.OutsideScope();
        if (write && technician && job.Status is (InstallationJobStatus.PENDING_ACCEPTANCE or InstallationJobStatus.DECLINED or InstallationJobStatus.ACCEPTANCE_EXPIRED))
            throw new ConflictException("Chưa tiếp nhận nhiệm vụ lắp đặt.");
        // Ground sessions and Pi provisioning use the approved proposal header only.
        // Joining its lines would repeat the Farm and proposal snapshots for each item.
        IQueryable<InstallationRequest> requests = db.InstallationRequests.AsNoTracking().Include(x => x.Farm);
        requests = includeLayout
            ? requests.Include(x => x.Proposal).ThenInclude(x => x.Lines)
            : requests.Include(x => x.Proposal);
        var request = await requests.SingleAsync(x => x.Id == job.InstallationRequestId, ct);
        if ((request.SurveyZoneLinksJson is null && request.RentalSupplementId is null && request.CropConversionEstimateId is null) || job.TripPlanJson is null)
            throw new ConflictException("Nhiệm vụ này thuộc luồng lắp đặt lịch sử.");
        var expansion = await ZoneExpansionRepository.ForProposalAsync(db, request.ProposalId, ct);
        var crop = request.CropConversionEstimateId.HasValue ? await CropConversionInstallation.LoadAsync(db, request, ct) : null;
        if (write && crop is not null && !returning)
            CropConversionInstallation.RequireReady(crop, clock.GetUtcNow());
        FarmPair? pair = null;
        if (includeLayout && expansion is null && crop is null && request.RentalSupplementId is null &&
            request.Proposal?.ApprovedRentalFarmJson is not null)
        {
            var lines = request.Proposal.Lines.Where(l => l.EquipmentScope == "FARM").Select(l => l.Id).ToArray();
            var issued = ApprovedSerials(jobId).Where(s => s.ProposalLineId.HasValue && lines.Contains(s.ProposalLineId.Value)
                && s.ReleasedAt == null && s.FieldUnavailableAt == null && s.Device.Status == InventoryDeviceStatus.Issued)
                .Select(s => s.Device.DeviceCode);
            var pairs = await db.Gateways.AsNoTracking().Where(g => g.IsActive && g.GatewayType == "UAV_GATEWAY" &&
                g.Uav != null && g.Uav.IsActive && g.SerialNumber != null && g.Uav.SerialNumber != null &&
                issued.Contains(g.SerialNumber) && issued.Contains(g.Uav.SerialNumber) && g.SerialNumber != g.Uav.SerialNumber &&
                Setups.Any(s => s.StockSerial.Report.JobId == jobId && s.ReleasedAt == null && s.GatewayId == g.Id))
                .OrderBy(g => g.Id).Select(g => new FarmPair(g.SerialNumber!, g.Code, g.Uav!.SerialNumber!, g.Uav.Code)).Take(2).ToArrayAsync(ct);
            if (pairs.Length == 1) pair = pairs[0];
        }
        return new(job, request, technician, admin, expansion, crop, pair);
    }

    private static void Require(Scope scope, bool admin, int revision)
    {
        if (admin ? !scope.Admin : !scope.Technician) throw AccessDeniedException.OutsideScope();
        if (scope.Job.Revision != revision) throw new ConflictException("Nhiệm vụ đã thay đổi. Hãy tải lại.");
    }

    private async Task<Layout> LayoutAsync(Scope scope, CancellationToken ct)
    {
        var request = scope.Request;
        if (request.CropConversionEstimateId.HasValue)
        {
            var crop = scope.Crop ?? await CropConversionInstallation.LoadAsync(db, request, ct);
            var zone = await db.Zones.AsNoTracking().SingleAsync(x => x.Id == crop.Conversion.ZoneId && x.FarmId == request.FarmId, ct);
            var typeIds = crop.NewEquipment.Select(x => x.Item.NewDevice!.TypeId).Distinct().ToArray();
            var types = await db.Set<InventoryDeviceType>().Where(x => typeIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
            var cropLines = crop.NewEquipment.Select(x =>
            {
                var item = x.Item.NewDevice!;
                var type = types[item.TypeId];
                return new Line(x.Key, zone.Id, item.TypeId, x.Item.Quantity,
                    Read<string[]>(type.MeasurementsJson ?? "[]").Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                    item.Name, item.Sku, type.DeploymentRole, item.ProductId);
            }).ToArray();
            return new(cropLines, [new FieldZone(zone.Id, zone.Name, crop.Conversion.RequestedCrop,
                BoundaryGeometry.Deserialize(zone.BoundaryGeoJson))], BoundaryGeometry.Deserialize(request.Farm.BoundaryGeoJson),
                Crop: crop);
        }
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
        if (request.Proposal?.ApprovedRentalZonesJson is not { } approvedZones || request.Proposal.SourceReportId is null)
            throw new ConflictException("Thiếu phương án hoặc báo cáo khảo sát đã duyệt. Cần Admin đối soát hồ sơ lắp đặt.");
        var approved = Read<ApprovedRentalZone[]>(approvedZones);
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
        return new(lines, surveyZones, survey.Boundary, reference,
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
        var scope = await ScopeAsync(jobId, actor, true, ct, returning: action is "start-return" or "finish-return");
        Require(scope, false, request.ExpectedRevision);
        var job = scope.Job;
        if (action == "depart")
        {
            var emptyCropStock = scope.Crop is { NewEquipment.Length: 0 } &&
                await db.Set<InstallationStockReport>().AnyAsync(x => x.JobId == jobId && x.Status == InstallationStockReportStatus.Approved &&
                    x.Serials.All(s => s.ReleasedAt != null || s.Device.Status != InventoryDeviceStatus.Issued), ct);
            if (job.Status.CurrentStatus() != InstallationJobStatus.READY_TO_TRAVEL ||
                !emptyCropStock && !await ApprovedSerials(job.Id).AnyAsync(x => x.ReleasedAt == null && x.Device.Status == InventoryDeviceStatus.Issued, ct))
                throw new ConflictException("Nhiệm vụ chưa được duyệt xuất kho.");
            if (await Trips.AnyAsync(x => x.TechnicianId == actor && x.DepartedAt != null && x.ReturnedAt == null, ct))
                throw new ConflictException("Kỹ thuật viên còn chuyến công tác chưa về trụ sở.");
            var trip = await Trips.SingleOrDefaultAsync(x => x.JobId == jobId && x.ReturnedAt == null, ct);
            var plan = Read<InstallationTripPlan>(trip?.PlanJson ?? job.TripPlanJson!);
            if (trip?.SupplementSourceReportId != null)
            {
                await RequireSupplementStockAsync(trip, ct);
                if (now < plan.EarliestDepartureAt || now >= plan.ExpectedReturnAt)
                    throw new ConflictException("Chưa đến giờ xuất phát hoặc chuyến đã quá giờ.");
            }
            await Mf01Calendar.EnsureFreeAsync(db, actor, now, plan.ExpectedReturnAt > now ? plan.ExpectedReturnAt : now,
                job.Id, null, ct, now, true, plan.AppointmentAt);
            if (TechnicianCalendar.FieldDayStart(now) != TechnicianCalendar.FieldDayStart(plan.AppointmentAt))
                await Mf01Calendar.EnsureFreeAsync(db, actor, now, now, job.Id, null, ct, now, true, now);
            now = clock.GetUtcNow();
            if (scope.Crop == null)
            {
                if (scope.Request.RentalSupplementId != null || await ZoneExpansionRepository.ForProposalAsync(db, scope.Request.ProposalId, ct) != null)
                    await InstallationJobRepository.ValidateTimeScopeAsync(db, scope.Request, plan, now, ct);
                now = clock.GetUtcNow();
                Mf01Departure.RequireValid(now, plan.AppointmentAt);
            }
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
                    if (trip.SupplementSourceReportId != null && now < Read<InstallationTripPlan>(trip.PlanJson).AppointmentAt)
                        throw new ConflictException("Chưa đến giờ hẹn quay lại đã xác nhận.");
                    trip.InstallationStartedAt = now;
                    job.Status = InstallationJobStatus.IN_PROGRESS;
                    break;
                case "start-return" when trip.ReturnStartedAt == null && (trip.InstallationCompletedAt != null ||
                        scope.Crop is { } work && !CropConversionInstallation.IsReady(work, now) && trip.DepartedAt != null):
                    trip.ReturnStartedAt = now;
                    if (trip.InstallationCompletedAt is null)
                        job.Status = InstallationJobStatus.WAITING_SUPPLEMENT;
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
        if (action == "finish-return" && job.Status == InstallationJobStatus.WAITING_SUPPLEMENT)
            await TryProcessCommittedSupplementAsync(jobId, now, ct);
    }

    // The overview needs the plan for every trip, but only the technician edits the latest draft.
    internal static IQueryable<InstallationTrip> OverviewTrips(AppDbContext context, int jobId, bool technician)
    {
        var trips = context.Set<InstallationTrip>().AsNoTracking().Where(x => x.JobId == jobId);
        return trips.OrderBy(x => x.Number).Select(t => new InstallationTrip
        {
            Id = t.Id, Number = t.Number, PlanJson = t.PlanJson,
            DepartedAt = t.DepartedAt, ArrivedAt = t.ArrivedAt, InstallationStartedAt = t.InstallationStartedAt,
            InstallationCompletedAt = t.InstallationCompletedAt, ReturnStartedAt = t.ReturnStartedAt, ReturnedAt = t.ReturnedAt,
            ReportDraftJson = technician && t.Number == trips.Max(x => x.Number) ? t.ReportDraftJson : null
        });
    }

    public async Task<FieldWorkView> GetAsync(int jobId, int actor, DateTimeOffset now, CancellationToken ct)
    {
        var scope = await ScopeAsync(jobId, actor, false, ct);
        var layout = await LayoutAsync(scope, ct);
        var trips = await OverviewTrips(db, jobId, scope.Technician).ToArrayAsync(ct);
        var reports = await db.InstallationReports.AsNoTracking().Where(x => x.JobId == jobId && x.FieldTripId != null)
            .OrderByDescending(x => x.Revision).Select(r => new InstallationReport
            {
                Id = r.Id, FieldTripId = r.FieldTripId, Revision = r.Revision, FieldComplete = r.FieldComplete,
                Notes = r.Notes, Issues = r.Issues, ProposedReturnVisitAt = r.ProposedReturnVisitAt, Approved = r.Approved,
                ReviewNote = r.ReviewNote, CreatedAt = r.CreatedAt, TechnicianId = r.TechnicianId, ReviewedAt = r.ReviewedAt,
                FieldSnapshotJson = r.FieldSnapshotJson
            }).ToArrayAsync(ct);
        var draft = scope.Technician ? Draft(trips.LastOrDefault()?.ReportDraftJson) : null;
        var latestReport = reports.FirstOrDefault();
        var stored = Snapshot(latestReport?.FieldSnapshotJson);
        var required = layout.Survey is not null && (scope.Job.Status == InstallationJobStatus.REWORK ||
            latestReport?.Approved != true || latestReport.FieldComplete != true || stored?.ActualGeometry is not null);
        var actual = draft?.Geometry ?? stored?.ActualGeometry;
        // Admin sees progress only. Keep draft geometry out of report review and readiness checks.
        FieldBoundaryProgress? boundaryProgress = null;
        if (required && scope.Admin && !scope.Technician && trips.LastOrDefault() is { } currentTrip &&
            scope.Job.Status is InstallationJobStatus.IN_PROGRESS or InstallationJobStatus.REWORK)
        {
            var json = await Trips.AsNoTracking().Where(t => t.JobId == jobId && t.Id == currentTrip.Id)
                .Select(t => t.ReportDraftJson).SingleOrDefaultAsync(ct);
            if (Draft(json)?.Geometry is { } geometry && geometry.FarmId == layout.Survey!.FarmId)
                boundaryProgress = FieldBoundaryProgress.From(geometry, layout.Zones.Select(z => z.Id).ToArray());
        }
        if (required) layout = WithActualGeometry(layout, actual);
        var devices = await DevicesAsync(scope, layout, ct);
        var faults = await FaultViewsAsync(jobId, ct, layout);
        var remote = scope.Technician ? await RemoteResolutionAsync(scope.Job, ct) : null;
        var tripViews = trips.Length > 0 ? trips.Select(TripView).ToArray() :
            [new FieldTripView(0, 1, Read<InstallationTripPlan>(scope.Job.TripPlanJson!), null, null, null, null, null, null)];
        var verifying = scope.Technician && scope.Job.Status is InstallationJobStatus.IN_PROGRESS or InstallationJobStatus.REWORK;
        var verification = layout.Checks is { Length: > 0 } checks && (verifying || stored?.Verification is not null)
            ? SurveyVerification.View(checks, draft?.Verification ?? stored?.Verification?.Results ?? [], actual, layout.Survey) : null;
        var attempt = await LatestTestAsync(jobId, ct);
        var block = await ReportBlockAsync(required ? layout : layout with { Survey = null }, devices, actual, verification,
            attempt, now, ct, review: scope.Job.Status == InstallationJobStatus.REWORK,
            cropActions: draft?.Report.CropActions ?? stored?.CropActions);
        int? samplePreviewId = null;
        if (attempt?.State == InstallationTestState.Simulated && AllowsSample(jobId))
        {
            var trip = scope.Technician ? trips.LastOrDefault() : await LatestTripAsync(jobId, ct);
            if (trip != null && await SampleMatchesAsync(attempt, trip, ct))
            {
                var preview = TestView(attempt);
                var versions = preview.Snapshot.Configurations.SelectMany(c => c.Configuration.Sensors
                    .Select(s => (s.SetupId, c.SavedAt))).ToDictionary(s => s.SetupId);
                samplePreviewId = attempt.Id;
                devices = ReportDevices(devices, preview).Select(d =>
                    d.SetupId is int id && d.PositionConfirmed && versions.TryGetValue(id, out var version)
                        ? d with { LatestReadings = PreviewReadings(d, version.SavedAt) } : d).ToArray();
            }
        }
        else if (scope.Crop is null && scope.Expansion is null && scope.Request.RentalSupplementId is null)
            devices = await EvaluateFieldResultsAsync(devices, attempt, ct);
        var attempts = attempt is null ? [] : await TestAttempts.AsNoTracking().Where(row => row.InstallationJobId == jobId)
            .Select(row => new InstallationTestAttempt { ResultsJson = row.ResultsJson }).ToArrayAsync(ct);
        var result = attempt is null ? null : Evidence(attempt).Results;
        var entries = attempts.SelectMany(row => Evidence(row).Remediations ?? []).ToArray();
        var reporting = attempt?.State is not (InstallationTestState.Prepared or InstallationTestState.Flying or InstallationTestState.Syncing);
        var readiness = new FieldReportReadiness(reporting ? block.Reason : "Chờ lần kiểm thử đang thực hiện kết thúc.",
            reporting ? block.WorkArea : "tests", devices.Count(device => device.PositionConfirmed),
            result?.Count(row => row.Status == InstallationTestSensorStatus.Passed), result?.Length,
            entries.Count(entry => entry.Action == "repair"), entries.Count(entry => entry.Action == "replace"),
            result?.Count(row => row.Status != InstallationTestSensorStatus.Passed) ?? 0, reporting,
            entries.Count(entry => entry.Action == "unresolved"));
        var returning = trips.LastOrDefault();
        var canReturnUnusedMain = returning is not null && reports.FirstOrDefault(row => row.FieldTripId == returning.Id &&
            row.FieldComplete == false && row.Approved != false) is { } incomplete && Snapshot(incomplete.FieldSnapshotJson)?.Shortages is not null;
        var stockReturns = returning is { ReturnStartedAt: not null, ReturnedAt: null }
            ? await StockReturnQuery(jobId, returning).Select(row => new FieldStockReturnCandidate(
                row.Id, row.Device.DeviceCode, db.Set<InventoryDeviceType>().Where(type => type.Id == row.Device.ProductId)
                    .Select(type => type.Title).Single(), db.Set<InventoryDeviceType>().Where(type => type.Id == row.Device.ProductId)
                    .Select(type => type.Sku).Single(), row.Device.Status == InventoryDeviceStatus.Damaged ? "damaged" :
                    row.ProposalLineId == null && row.RentalSupplementLineId == null && row.CropConversionLineNo == null ? "good" : "missing",
                row.Device.Status == InventoryDeviceStatus.Issued && (canReturnUnusedMain ||
                    row.ProposalLineId == null && row.RentalSupplementLineId == null && row.CropConversionLineNo == null))).ToArrayAsync(ct) : null;
        var issuedReports = await db.Set<InstallationStockReport>().AsNoTrackingWithIdentityResolution()
            .Where(r => r.JobId == jobId && r.Status == InstallationStockReportStatus.Approved)
            .Include(r => r.Serials).ThenInclude(s => s.Device).ToArrayAsync(ct);
        var managed = issuedReports.Where(r => InstallationStockRepository.DeclaredReturns(r) != null)
            .SelectMany(r => r.Serials).Select(s => s.Id).ToHashSet();
        if (stockReturns != null)
            stockReturns = stockReturns.Select(r => r with { RequiresMissingReason = managed.Contains(r.SerialId) }).ToArray();
        var summary = managed.Count == 0 ? null : InstallationStockRepository.SummarizeStock(issuedReports,
            devices.Where(d => d.SetupId != null).Select(d => d.SerialId).ToHashSet(), faults.Select(f => f.SerialId).ToHashSet());
        var retained = stockReturns is null ? 0 : await ApprovedSerials(jobId).CountAsync(row =>
            row.ReleasedAt == null && Setups.Any(setup => setup.StockSerialId == row.Id && setup.ReleasedAt == null), ct);
        var cropReturns = scope.Admin && layout.Crop?.Conversion.Status == CropConversionStatus.Completed
            ? await CropReturns(scope).Select(row => new FieldStockReturnCandidate(
                row.Id, row.Device.DeviceCode, db.Set<InventoryDeviceType>().Where(type => type.Id == row.Device.ProductId)
                    .Select(type => type.Title).Single(),
                db.Set<InventoryDeviceType>().Where(type => type.Id == row.Device.ProductId).Select(type => type.Sku).Single(),
                "missing")).ToArrayAsync(ct) : null;
        var canReturnAfterExpiry = scope.Technician && layout.Crop is { } currentCrop &&
            !CropConversionInstallation.IsReady(currentCrop, now) && trips.LastOrDefault() is { DepartedAt: not null, ReturnedAt: null };
        return new(scope.Job.Revision, scope.Job.Status.CurrentStatus().ToString(), scope.Technician, scope.Admin, now,
            tripViews, layout.Zones, layout.Farm, Requirements(layout), devices, faults.Select(x => x with { Images = null }).ToArray(),
            reports.Select(ReportView).ToArray(), draft?.Report, block.Reason is null,
            remote is null ? null : remote.OtherIssue ? devices.Where(IsMain).Select(x => x.SerialId).ToArray() : remote.AffectedSerialIds,
            required, actual, layout.Survey, verification, CanConfigureFarm(scope), readiness, stockReturns, retained,
            layout.Crop is null ? null : CropRequirements(layout.Crop), cropReturns, canReturnAfterExpiry, stored?.Shortages,
            draft?.Report.Wiring ?? stored?.Wiring, await WarehousePendingAsync(jobId, ct), summary, draft?.SetupIssues,
            CanLinkFarm(scope, layout), scope.Pair is not null, CanCreateSample(scope),
            attempt?.State == InstallationTestState.Simulated, boundaryProgress, samplePreviewId,
            samplePreviewId.HasValue && IsInventorySample(attempt),
            scope.Crop is null && scope.Expansion is null && scope.Request.RentalSupplementId is null,
            stored?.ReturnPlan is { } returnPlan ? new FieldReturnVisitSuggestion(
                stored.ReturnCondition ?? "pendingReview", returnPlan.AppointmentAt, stored.ReturnReason) : null);
    }

    internal static FieldReading[] PreviewReadings(FieldDevice device, DateTimeOffset savedAt) =>
        device.Readings.Select(sample => device.LatestReadings?.FirstOrDefault(real =>
            real.ChannelCode == sample.ChannelCode && real.MeasurementCode == sample.MeasurementCode &&
            real.Value != null && real.MeasuredAt >= savedAt) ?? sample with { Simulated = true }).ToArray();

    private bool CanConfigureFarm(Scope scope) =>
        scope.Technician && scope.Expansion is null && (farmRentalTesting?.Enabled == true || scope.Pair is not null);

    private Task<bool> HasFarmFaultReplacementAsync(Scope scope, int? serialId, CancellationToken ct)
    {
        var farmLineIds = scope.Request.Proposal.Lines.Where(line => line.EquipmentScope == "FARM")
            .Select(line => line.Id).ToArray();
        return scope.Technician && farmLineIds.Length > 0
            ? Faults.AnyAsync(fault => fault.ReplacementStockSerialId != null && fault.ProposalLineId.HasValue &&
                farmLineIds.Contains(fault.ProposalLineId.Value) && (!serialId.HasValue || fault.ReplacementStockSerialId == serialId) &&
                Trips.Any(trip => trip.Id == fault.TripId && trip.JobId == scope.Job.Id), ct)
            : Task.FromResult(false);
    }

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
        .Select(x => new FieldRequirement(x.Id, x.ZoneId, x.Quantity, x.Name, x.Sku, x.ZoneId.HasValue ? "ZONE" : "FARM",
            x.TypeId)).ToArray();
}
