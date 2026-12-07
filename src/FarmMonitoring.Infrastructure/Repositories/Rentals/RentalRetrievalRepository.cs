using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class RentalRetrievalRepository(AppDbContext db, TimeProvider clock,
    ISiteVisitRepository sites, ISiteVisitRoutingClient routing)
{
    private static readonly JsonSerializerOptions Json = ElectronicRentalFlow.Json;

    public sealed record TermView(int ZoneId, string Name, DateTimeOffset? EndsAt, string? RenewalStatus, bool Eligible);
    public sealed record Asset(int SetupId, int? ZoneId, string Scope, string Serial, string? Sku, string Name, int ProductId,
        bool HasImage, decimal? Latitude, decimal? Longitude, string LocationNote);
    public sealed record ScopeView(int RentalId, int FarmId, string Farm, int OwnerId, string Owner, bool Cancelled,
        TermView[] Zones, Asset[] Eligible, Asset[] Protected, Asset[] InProgress, Asset[] Recovered);
    public sealed record Candidate(int RentalId, string Farm, string Owner, DateTimeOffset? EndsAt, bool Cancelled);
    public sealed record TripSummary(int Id, int RentalId, string Farm, string Technician, string Status,
        DateTimeOffset AppointmentAt, DateTimeOffset? ReturnedAt);
    public sealed record Dashboard(Candidate[] Candidates, TripSummary[] Trips);
    public sealed record ScheduleInput(int TechnicianId, int[]? ZoneIds, bool IncludeShared, InstallationTripRequest Trip, int Revision = 0);
    public sealed record TechnicianOption(int Id, string Name, string? BusyReason);
    public sealed record SchedulePreview(InstallationTripPlan Plan, TechnicianOption[] Technicians);
    public sealed record RevisitInput(int TechnicianId, InstallationTripRequest Trip, int Revision);
    public sealed record ItemView(int Id, Asset Device, string Outcome, string? Note, EvidenceImageData[] Images,
        DateTimeOffset? RemovedAt, DateTimeOffset? ReceivedAt, string? Inspection, DateTimeOffset? InspectedAt);
    public sealed record EventView(int Revision, int ActorId, DateTimeOffset At, string Action, JsonElement? Data);
    public sealed record FlightView(int Id, string Status, int? ZoneId, DateTimeOffset? CompletedAt, int TargetCount,
        int CollectedTargets, int ValidReadings, string? FailureReason);
    public sealed record Visit(int Number, string Technician, InstallationTripPlan Plan, DateTimeOffset? DepartedAt,
        DateTimeOffset? ArrivedAt, DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt, DateTimeOffset? ReturnedAt);
    public sealed record Detail(int Id, int RentalId, int FarmId, string Farm, string Owner, int TechnicianId, string Technician,
        string Status, int Revision, string? FollowUp, InstallationTripPlan Plan, DateTimeOffset? DepartedAt, DateTimeOffset? ArrivedAt,
        DateTimeOffset? StartedAt, DateTimeOffset? FieldFinishedAt, DateTimeOffset? ReturnStartedAt, DateTimeOffset? ReturnedAt,
        ItemView[] Items, Asset[] Retained, TermView[] Zones, TermView[] RequiredFlights, FlightView[] Flights, EventView[] History,
        string[] Actions, string? BlockedReason, Visit[] PreviousVisits);

    private async Task<bool> AuthorizeAsync(int actor, bool adminOnly, CancellationToken ct)
    {
        var roles = await db.UserRoles.Where(x => x.UserId == actor && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
        var admin = roles.Contains(RoleNames.FarmAdministrator);
        if (!admin && (adminOnly || !roles.Contains(RoleNames.Technician))) throw AccessDeniedException.OutsideScope();
        return admin;
    }

    public async Task<Dashboard> ListAsync(int actor, CancellationToken ct)
    {
        var admin = await AuthorizeAsync(actor, false, ct);
        var now = clock.GetUtcNow();
        var candidates = admin ? await db.Set<ElectronicRental>().AsNoTracking().Where(x => x.CancellationJson != null ||
            x.ActivatedAt != null && x.Zones.Any(z => z.EndsAt <= now))
            .Where(x => x.CancellationJson != null || x.FarmSerials.Any(s => s.Setup.ReleasedAt == null) ||
                x.Zones.Any(z => z.EndsAt <= now && z.Serials.Any(s => s.Setup.ReleasedAt == null)))
            .OrderByDescending(x => x.Id).Take(100)
            .Select(x => new Candidate(x.Id, db.Farms.Where(f => f.Id == (x.RentalContract != null ? x.RentalContract.FarmId : x.Request!.FarmId))
                    .Select(f => f.Name).First(),
                db.Users.Where(u => u.Id == (x.RentalContract != null ? x.RentalContract.OwnerId : x.Request!.OwnerId))
                    .Select(u => u.FullName).First(),
                x.Zones.Where(z => z.EndsAt <= now).Min(z => (DateTimeOffset?)z.EndsAt), x.CancellationJson != null))
            .ToArrayAsync(ct) : [];
        if (admin)
        {
            var hasWork = new List<Candidate>();
            foreach (var candidate in candidates)
            {
                var scope = await ResolveScopeAsync(candidate.RentalId, now, null, ct);
                if (scope.Eligible.Length != 0 || scope.InProgress.Length != 0 ||
                    scope.Zones.Any(z => !z.Eligible && z.EndsAt <= now &&
                        z.RenewalStatus is nameof(RentalRenewalStatus.PendingPayment) or nameof(RentalRenewalStatus.PaymentReconciliation) or
                            nameof(RentalRenewalStatus.PaymentException))) hasWork.Add(candidate);
            }
            candidates = hasWork.ToArray();
        }
        var trips = await db.Set<RentalZoneRetrieval>().AsNoTracking().Where(x => admin || x.Trip.TechnicianId == actor)
            .OrderByDescending(x => x.Id).Take(100)
            .Join(db.Farms, x => x.FarmId, f => f.Id, (x, f) => new { Work = x, Farm = f.Name })
            .Join(db.Users, x => x.Work.Trip.TechnicianId, u => u.Id, (x, u) =>
                new TripSummary(x.Work.Id, x.Work.RentalId, x.Farm, u.FullName, x.Work.Status.ToString(), x.Work.AppointmentAt, x.Work.Trip.ReturnedAt))
            .ToArrayAsync(ct);
        return new(candidates, trips);
    }

    public async Task<ScopeView> PreviewAsync(int rental, int actor, CancellationToken ct)
    {
        await AuthorizeAsync(actor, true, ct);
        return await ResolveScopeAsync(rental, clock.GetUtcNow(), null, ct);
    }

    private IQueryable<ElectronicRentalZone> CurrentTerms(int farm, DateTimeOffset now) =>
        db.Set<ElectronicRentalZone>().AsNoTracking().Where(z => z.Rental.RentalContract!.FarmId == farm &&
            z.Rental.ActivatedAt != null && z.Rental.CancellationJson == null && z.EndsAt > now &&
            (z.Rental.RentalContract.Status == RentalStatus.ACTIVE || z.Rental.RentalContract.Status == RentalStatus.EXPIRED));

    private async Task<ScopeView> ResolveScopeAsync(int id, DateTimeOffset now, int? ignoreWork, CancellationToken ct)
    {
        var rental = await db.Set<ElectronicRental>().AsNoTracking().Include(x => x.RentalContract).Include(x => x.Request)
            .SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy hợp đồng điện tử.");
        var cancellation = rental.CancellationJson is { } json
            ? JsonSerializer.Deserialize<ElectronicRentalRepository.RentalCancellation>(json, Json) : null;
        if (cancellation is null && (rental.ActivatedAt is null || rental.RentalContract is not { Status: RentalStatus.ACTIVE or RentalStatus.EXPIRED or RentalStatus.ENDED }))
            throw new ConflictException("Hợp đồng chưa được kích hoạt hoặc chưa có chứng từ hủy hợp lệ.");
        var farm = cancellation?.FarmId ?? rental.RentalContract!.FarmId;
        var owner = rental.RentalContract?.OwnerId ?? rental.Request!.OwnerId;
        var farmName = await db.Farms.Where(x => x.Id == farm).Select(x => x.Name).SingleAsync(ct);
        var ownerName = await db.Users.Where(x => x.Id == owner).Select(x => x.FullName).SingleAsync(ct);
        var terms = await db.Set<ElectronicRentalZone>().AsNoTracking().Where(x => x.ElectronicRentalId == id)
            .Select(x => new { x.Id, x.ZoneId, x.EndsAt }).ToArrayAsync(ct);
        var active = await CurrentTerms(farm, now).Select(z => z.ZoneId).Distinct().ToArrayAsync(ct);
        var blocks = await RentalRenewalRepository.RetrievalBlocks(db, now).AsNoTracking()
            .Where(x => x.RentalZone.Rental.RentalContract!.FarmId == farm)
            .Select(x => new { x.RentalZone.ZoneId, x.Status }).ToArrayAsync(ct);
        var renewalHistory = await db.Set<RentalRenewal>().AsNoTracking().Where(x => x.ElectronicRentalId == id)
            .OrderByDescending(x => x.Id).Select(x => new { x.RentalZone.ZoneId, x.Status }).ToArrayAsync(ct);
        var latestRenewals = renewalHistory.DistinctBy(x => x.ZoneId).ToDictionary(x => x.ZoneId, x => x.Status);
        var zoneIds = terms.Select(x => x.ZoneId).Concat(cancellation?.Serials.Where(x => x.ZoneId.HasValue)
            .Select(x => x.ZoneId!.Value) ?? []).Distinct().ToArray();
        var zones = await db.Zones.Where(x => zoneIds.Contains(x.Id) && x.FarmId == farm)
            .OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToArrayAsync(ct);
        var termViews = zones.Select(z =>
        {
            var end = terms.SingleOrDefault(t => t.ZoneId == z.Id)?.EndsAt;
            var block = blocks.FirstOrDefault(r => r.ZoneId == z.Id);
            var renewal = block?.Status ?? (latestRenewals.TryGetValue(z.Id, out var status) ? status : (RentalRenewalStatus?)null);
            return new TermView(z.Id, z.Name, end, renewal?.ToString(),
                !active.Contains(z.Id) && block is null && (cancellation != null || end <= now));
        }).ToArray();

        var customs = cancellation?.Serials.Select(s => s.SetupId).ToArray() ?? [];
        var installed = db.Set<RentalInstalledSerial>().Where(x => db.Set<ElectronicRentalZone>()
            .Any(t => t.Id == x.RentalZoneId && t.ElectronicRentalId == id && t.ZoneId == x.Setup.ZoneId)).Select(x => x.SetupId)
            .Union(db.Set<ElectronicRentalFarmSerial>().Where(x => x.ElectronicRentalId == id && x.Setup.FarmId == farm).Select(x => x.SetupId));
        var setups = db.Set<InstallationDeviceSetup>().AsNoTracking().Where(x =>
            (cancellation != null ? customs.Contains(x.Id) : installed.Contains(x.Id)) &&
            x.ReleasedAt == null && x.StockSerial.ReleasedAt == null && x.StockSerial.Device.Status == InventoryDeviceStatus.Issued &&
            (x.FarmId == farm || x.ZoneId != null && zoneIds.Contains(x.ZoneId.Value)));
        var assets = await Assets(setups).ToArrayAsync(ct);
        var protectedByRegistration = await setups.Where(s => db.GatewaySensorRegistrations.Any(r => r.RevokedAt == null &&
            active.Contains(r.SensorNode.ZoneId) && (s.GatewayId != null && (s.GatewayId == r.SensorGatewayId || s.GatewayId == r.UavGatewayId) ||
                s.UavId != null && s.UavId == r.UavGateway.UavId || s.SensorNodeId != null && s.SensorNodeId == r.SensorNodeId)))
            .Select(s => s.Id).ToArrayAsync(ct);
        var assigned = await db.Set<RentalRetrievalItem>().AsNoTracking()
            .Where(x => x.Open && x.RetrievalId != ignoreWork && setups.Any(s => s.Id == x.SetupId)).Select(x => x.SetupId).ToArrayAsync(ct);
        var recovered = await Assets(db.Set<InstallationDeviceSetup>().AsNoTracking()
            .Where(s => db.Set<RentalRetrievalItem>().Any(i => i.SetupId == s.Id && i.RemovedAt != null &&
                db.Set<RentalZoneRetrieval>().Any(w => w.Id == i.RetrievalId && w.RentalId == id)))).ToArrayAsync(ct);
        // Shared assets remain in place while another term or unresolved renewal could still use them.
        bool Eligible(Asset a) => !protectedByRegistration.Contains(a.SetupId) &&
            (a.ZoneId is int zone ? termViews.Any(x => x.ZoneId == zone && x.Eligible) : active.Length == 0 && blocks.Length == 0);
        return new(id, farm, farmName, owner, ownerName, cancellation != null, termViews,
            assets.Where(a => Eligible(a) && !assigned.Contains(a.SetupId)).ToArray(),
            assets.Where(a => !Eligible(a)).ToArray(), assets.Where(a => assigned.Contains(a.SetupId)).ToArray(), recovered);
    }

    private IQueryable<Asset> Assets(IQueryable<InstallationDeviceSetup> setups) =>
        from s in setups
        join product in db.Set<InventoryDeviceType>() on s.StockSerial.Device.ProductId equals product.Id
        orderby s.ZoneId, s.StockSerial.Device.DeviceCode
        select new Asset(s.Id, s.ZoneId, s.EquipmentScope, s.StockSerial.Device.DeviceCode, product.Sku, product.Title,
            product.Id, product.ImageType != null, s.Latitude, s.Longitude, s.Notes);

    private static async Task LockRentalAsync(AppDbContext store, int id, CancellationToken ct)
    {
        await FlightReservation.LockAsync(store, ct);
        await store.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM electronic_rentals WHERE id = {id} FOR UPDATE", ct);
    }

    private async Task<RentalZoneRetrieval> LoadAsync(int id, CancellationToken ct) =>
        await db.Set<RentalZoneRetrieval>().Include(x => x.Trip).Include(x => x.Items)
            .ThenInclude(x => x.Setup).ThenInclude(x => x.StockSerial).ThenInclude(x => x.Device)
            .AsSplitQuery().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy chuyến thu hồi.");

    public async Task<InstallationTripPlan> PreviewPlanAsync(int rental, int actor, InstallationTripRequest input, CancellationToken ct)
    {
        await AuthorizeAsync(actor, true, ct);
        var before = await ResolveScopeAsync(rental, clock.GetUtcNow(), null, ct);
        var location = await db.Farms.Where(x => x.Id == before.FarmId)
            .Select(x => new { x.Latitude, x.Longitude, x.BoundaryGeoJson }).SingleAsync(ct);
        var destination = location.Latitude is decimal lat && location.Longitude is decimal lon ? new SiteVisitCoordinates(lat, lon) : null;
        if (destination is not { IsValid: true } && BoundaryGeometry.Deserialize(location.BoundaryGeoJson) is { } polygon)
        {
            var center = BoundaryGeometry.Center(polygon);
            destination = new(center.Latitude, center.Longitude);
        }
        if (destination is not { IsValid: true }) throw new ConflictException("Farm thiếu tọa độ hợp lệ để định tuyến.");
        return await InstallationJobRepository.PlanFieldTripAsync(sites, routing, input, destination, clock.GetUtcNow(), ct);
    }

    public async Task<SchedulePreview> PreviewScheduleAsync(int rental, int? work, int actor, InstallationTripRequest input, CancellationToken ct)
    {
        var plan = await PreviewPlanAsync(rental, actor, input, ct);
        if (work is int id && !await db.Set<RentalZoneRetrieval>().AnyAsync(x => x.RentalId == rental && x.Id == id, ct))
            throw new NotFoundException("Chuyến thu hồi không thuộc hợp đồng.");
        var technicians = await db.UserRoles.Where(x => x.User.IsActive && x.Role.Name == RoleNames.Technician)
            .OrderBy(x => x.User.FullName).Select(x => new { Id = x.UserId, Name = x.User.FullName }).ToArrayAsync(ct);
        var options = new List<TechnicianOption>();
        foreach (var person in technicians)
        {
            string? busy = null;
            try { await RequireTechnicianAsync(person.Id, plan, clock.GetUtcNow(), work, ct); }
            catch (ConflictException error) { busy = error.Message; }
            options.Add(new(person.Id, person.Name, busy));
        }
        return new(plan, options.ToArray());
    }

    public async Task<int> ScheduleAsync(int rental, int? work, int actor, ScheduleInput input, CancellationToken ct)
    {
        await AuthorizeAsync(actor, true, ct);
        if (input.Trip is null || input.ZoneIds is null || input.ZoneIds.Distinct().Count() != input.ZoneIds.Length)
            throw new ValidationException("Chọn phạm vi Zone và điền lịch công tác.");
        var plan = await PreviewPlanAsync(rental, actor, input.Trip, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockRentalAsync(db, rental, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM users WHERE id = {input.TechnicianId} FOR UPDATE", ct);
        var now = clock.GetUtcNow();
        if (plan.EarliestDepartureAt <= now) throw new ConflictException("Đã quá giờ khởi hành dự kiến.");
        var scope = await ResolveScopeAsync(rental, now, work, ct);
        var selected = scope.Eligible.Where(a => a.ZoneId is int zone ? input.ZoneIds.Contains(zone) : input.IncludeShared).ToArray();
        if (selected.Length == 0 || input.ZoneIds.Any(z => !selected.Any(a => a.ZoneId == z)) ||
            input.IncludeShared && !selected.Any(a => a.ZoneId == null))
            throw new ConflictException("Phạm vi đã đổi, còn quyền thuê hoặc còn gia hạn cần đối soát.");
        await RequireTechnicianAsync(input.TechnicianId, plan, now, work, ct);
        var row = work is int id ? await LoadAsync(id, ct) : new RentalZoneRetrieval
        {
            RentalId = rental, FarmId = scope.FarmId, OwnerId = scope.OwnerId, CreatedById = actor, CreatedAt = now,
            Revision = 0
        };
        if (row.RentalId != rental || row.Status != RentalRetrievalStatus.Scheduled || row.Trip?.DepartedAt is not null)
            throw new ConflictException("Chỉ đổi lịch chuyến chưa xuất phát.");
        RequireRevision(row, input.Revision);
        row.AppointmentAt = plan.AppointmentAt;
        row.TripStartAt = plan.EarliestDepartureAt;
        row.TripEndAt = plan.ExpectedReturnAt;
        if (work is null)
        {
            row.Items = selected.Select(a => new RentalRetrievalItem { SetupId = a.SetupId, ZoneId = a.ZoneId }).ToList();
            db.Add(row);
            await db.SaveChangesAsync(ct);
            await AttachTripAsync(row, input.TechnicianId, plan, 1, ct);
        }
        else if (!row.Items.Select(x => x.SetupId).ToHashSet().SetEquals(selected.Select(x => x.SetupId)))
            throw new ConflictException("Phạm vi thay đổi. Hủy lịch cũ và lập chuyến theo phạm vi hiện tại.");
        else
        {
            var trip = row.Trip ?? throw new ConflictException("Chuyến thu hồi thiếu lịch hiện hành.");
            trip.TechnicianId = input.TechnicianId;
            trip.PlanJson = Write(plan);
        }
        Record(row, actor, now, work is null ? "scheduled" : "rescheduled", new { input.TechnicianId, Plan = plan, Serials = selected.Select(x => x.Serial) });
        await WorkflowNotifications.AddWebForUserAsync(db, input.TechnicianId, "Lịch thu hồi thiết bị",
            $"{scope.Farm} · {plan.AppointmentAt.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm}.", now, ct, $"/app/rental-retrievals/{row.Id}");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return row.Id;
    }

    public async Task ScheduleFlightRevisitAsync(int id, int actor, RevisitInput input, CancellationToken ct)
    {
        await AuthorizeAsync(actor, true, ct);
        var rental = await db.Set<RentalZoneRetrieval>().Where(x => x.Id == id).Select(x => (int?)x.RentalId).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy chuyến thu hồi.");
        var plan = await PreviewPlanAsync(rental, actor, input.Trip, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockWorkAsync(id, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM users WHERE id = {input.TechnicianId} FOR UPDATE", ct);
        RequireRevision(row, input.Revision);
        var now = clock.GetUtcNow();
        if (row.Status != RentalRetrievalStatus.RevisionRequested || row.Trip.ReturnedAt == null || plan.EarliestDepartureAt <= now ||
            (await RequiredFlightsAsync(row, now, ct)).Length == 0)
            throw new ConflictException("Chỉ lập chuyến bay lại sau khi báo cáo được trả, KTV đã về HQ và còn Zone cần kiểm tra.");
        await RequireTechnicianAsync(input.TechnicianId, plan, now, id, ct);
        var previousNumber = await db.Set<InstallationTrip>().Where(x => x.RentalRetrievalId == id).MaxAsync(x => x.Number, ct);
        await AttachTripAsync(row, input.TechnicianId, plan, previousNumber + 1, ct);
        row.Status = RentalRetrievalStatus.Scheduled;
        row.AppointmentAt = plan.AppointmentAt;
        row.TripStartAt = plan.EarliestDepartureAt;
        row.TripEndAt = plan.ExpectedReturnAt;
        Record(row, actor, now, "technical-revisit", new { input.TechnicianId, Plan = plan });
        await WorkflowNotifications.AddWebForUserAsync(db, input.TechnicianId, "Lịch bay kiểm tra lại sau thu hồi",
            $"Chuyến thu hồi #{id}.", now, ct, $"/app/rental-retrievals/{id}");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task AttachTripAsync(RentalZoneRetrieval row, int technician, InstallationTripPlan plan, int number, CancellationToken ct)
    {
        var trip = new InstallationTrip { RentalRetrievalId = row.Id, TechnicianId = technician, PlanJson = Write(plan), Number = number };
        db.Add(trip);
        await db.SaveChangesAsync(ct);
        row.Trip = trip;
    }

    private async Task RequireTechnicianAsync(int technician, InstallationTripPlan plan, DateTimeOffset now, int? work, CancellationToken ct)
    {
        if (!await db.UserRoles.AnyAsync(x => x.UserId == technician && x.User.IsActive && x.Role.Name == RoleNames.Technician, ct))
            throw new ValidationException("Kỹ thuật viên được chọn không hoạt động hoặc sai vai trò.");
        if (await db.Set<InstallationTrip>().AnyAsync(x => x.TechnicianId == technician &&
            (x.RentalRetrievalId == null || x.RentalRetrievalId != work) && x.DepartedAt != null && x.ReturnedAt == null, ct))
            throw new ConflictException("Kỹ thuật viên còn chuyến chưa xác nhận về HQ.");
        await TechnicianCalendar.EnsureCropWorkDayAsync(db, technician, plan.AppointmentAt, null, now, ct, work, retrievalWork: true);
        if (await TechnicianCalendar.BusyAsync(db, technician, plan.EarliestDepartureAt,
            plan.ExpectedReturnAt, null, null, ct, now, true, work, plan.AppointmentAt))
            throw new ConflictException("Kỹ thuật viên có lịch trùng trong khoảng công tác.");
    }

    internal static async Task RequireRenewableAsync(AppDbContext store, int rental, int farm, int zone, bool creatingAssisted, CancellationToken ct)
    {
        if (await store.Set<RentalRetrievalItem>().AsNoTracking().AnyAsync(x => (x.ZoneId == zone || x.ZoneId == null) &&
            store.Set<RentalZoneRetrieval>().Any(r => r.Id == x.RetrievalId && r.FarmId == farm &&
                (store.Set<InstallationTrip>().Any(t => t.RentalRetrievalId == r.Id && t.InstallationStartedAt != null) &&
                    (x.Open || r.RentalId == rental && x.RemovedAt != null) ||
                 creatingAssisted && x.Open && r.Status == RentalRetrievalStatus.Scheduled)), ct))
            throw new ConflictException("Zone hoặc thiết bị dùng chung đang có công tác thu hồi xung đột.");
    }

    internal static async Task CancelForRenewalAsync(AppDbContext store, int farm, int zone, int actor, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await store.Set<RentalZoneRetrieval>().Include(r => r.Items).Include(r => r.Trip)
            .Where(r => r.FarmId == farm && r.Status == RentalRetrievalStatus.Scheduled && r.Trip.Number == 1 && r.Trip.DepartedAt == null &&
                r.Items.Any(x => x.ZoneId == zone || x.ZoneId == null)).ToArrayAsync(ct);
        foreach (var row in rows)
        {
            row.Status = RentalRetrievalStatus.Cancelled;
            foreach (var item in row.Items) item.Open = false;
            Record(row, actor, now, "cancelled-by-renewal", new { ZoneId = zone });
        }
    }

    private static void RequireRevision(RentalZoneRetrieval row, int revision)
    {
        if (row.Revision != revision) throw new ConflictException("Chuyến thu hồi đã thay đổi. Hãy tải lại.");
    }

    private static string Write<T>(T value) => JsonSerializer.Serialize(value, Json);
    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Json)!;
    private static void Record(RentalZoneRetrieval row, int actor, DateTimeOffset now, string action, object? data = null) =>
        row.History.Add(new() { Revision = ++row.Revision, ActorId = actor, At = now, Action = action, PayloadJson = data is null ? null : Write(data) });
}
