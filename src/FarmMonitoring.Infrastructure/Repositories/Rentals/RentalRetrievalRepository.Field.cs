using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class RentalRetrievalRepository
{
    public sealed record ActionInput(int Revision, string? Note = null, EvidenceImageData[]? Images = null);
    public sealed record OutcomeInput(int Revision, string Outcome, string? Note = null, EvidenceImageData[]? Images = null);
    public sealed record InspectionInput(int Revision, string Condition, string? Note = null);

    public async Task<Detail> GetAsync(int id, int actor, CancellationToken ct)
    {
        var admin = await AuthorizeAsync(actor, false, ct);
        var row = await LoadAsync(id, ct);
        if (!admin && row.Trip.TechnicianId != actor) throw AccessDeniedException.OutsideScope();
        var trip = row.Trip;
        var now = clock.GetUtcNow();
        var current = await ResolveScopeAsync(row.RentalId, now, row.Id, ct);
        var setupIds = row.Items.Select(x => x.SetupId).ToArray();
        var devices = await Assets(db.Set<InstallationDeviceSetup>().Where(x => setupIds.Contains(x.Id))).ToDictionaryAsync(x => x.SetupId, ct);
        var technician = await db.Users.Where(x => x.Id == trip.TechnicianId).Select(x => x.FullName).SingleAsync(ct);
        var history = await db.Set<RentalRetrievalEvent>().AsNoTracking().Where(x => x.RetrievalId == id).OrderBy(x => x.Revision).ToArrayAsync(ct);
        var flights = await db.Missions.AsNoTracking().Where(x => x.RentalRetrievalId == id).OrderByDescending(x => x.Id)
            .Select(x => new FlightView(x.Id, x.Status.ToString(), x.ZoneId, x.CompletedAt, x.Targets.Count,
                x.Targets.Count(t => t.Status == MissionTargetStatus.COLLECTED),
                db.SensorReadings.Count(s => s.MissionId == x.Id && s.Purpose == SensorReadingPurpose.Operational &&
                    s.IsValid && s.MeasuredAt >= x.StartedAt && s.HistoricalZoneId == x.ZoneId), x.FailureReason)).ToArrayAsync(ct);
        var required = await RequiredFlightsAsync(row, now, ct);
        var visits = await db.Set<InstallationTrip>().AsNoTracking().Where(x => x.RentalRetrievalId == id && x.Id != trip.Id)
            .OrderBy(x => x.Number).Join(db.Users, x => x.TechnicianId, u => u.Id, (x, u) => new { Trip = x, u.FullName }).ToArrayAsync(ct);
        var eligible = current.Eligible.Select(x => x.SetupId).ToHashSet();
        var scopeChanged = (row.Status is RentalRetrievalStatus.Scheduled or RentalRetrievalStatus.OnSite) && (trip.Number == 1
            ? row.Items.Any(i => i.RemovedAt == null && !eligible.Contains(i.SetupId)) : required.Length == 0);
        var actions = Actions(row, admin, now);
        if (scopeChanged) actions = actions.Where(x => x is not ("depart" or "start" or "reschedule")).ToArray();
        if (required.Length == 0) actions = actions.Where(x => x is not ("flight-revisit" or "flight-plan")).ToArray();
        if (flights.Any(x => x.Status is nameof(MissionStatus.SCHEDULED) or nameof(MissionStatus.RUNNING)))
            actions = actions.Where(x => x is not ("submit" or "start-return")).ToArray();
        return new(row.Id, row.RentalId, row.FarmId, current.Farm, current.Owner, trip.TechnicianId, technician, row.Status.ToString(),
            row.Revision, row.FollowUp, Read<InstallationTripPlan>(trip.PlanJson), trip.DepartedAt, trip.ArrivedAt, trip.InstallationStartedAt,
            trip.InstallationCompletedAt, trip.ReturnStartedAt, trip.ReturnedAt,
            row.Items.OrderBy(x => devices[x.SetupId].Serial).Select(x => new ItemView(x.Id, devices[x.SetupId], x.Outcome.ToString(), x.Note,
                x.ImagesJson is null ? [] : Read<EvidenceImageData[]>(x.ImagesJson), x.RemovedAt, x.ReceivedAt, x.Inspection?.ToString(), x.InspectedAt,
                admin && CanApprove(row, x), x.RedeploymentApprovedAt)).ToArray(),
            current.Protected.Where(x => x.ZoneId == null).ToArray(), current.Zones, required, flights,
            history.Select(x => new EventView(x.Revision, x.ActorId, x.At, x.Action, x.PayloadJson is null ? null : Read<JsonElement>(x.PayloadJson))).ToArray(),
            actions, scopeChanged ? "Phạm vi serial hoặc quyền thuê đã đổi, hoặc còn giao dịch gia hạn cần đối soát." : null,
            visits.Select(x => new Visit(x.Trip.Number, x.FullName, Read<InstallationTripPlan>(x.Trip.PlanJson),
                x.Trip.DepartedAt, x.Trip.ArrivedAt, x.Trip.InstallationStartedAt, x.Trip.InstallationCompletedAt, x.Trip.ReturnedAt)).ToArray());
    }

    private static string[] Actions(RentalZoneRetrieval row, bool admin, DateTimeOffset now)
    {
        var trip = row.Trip;
        var actions = new List<string>();
        if (admin)
        {
            if (row.Status == RentalRetrievalStatus.Scheduled && trip.DepartedAt is null)
            {
                actions.Add("cancel");
                if (trip.Number == 1) actions.Add("reschedule");
            }
            if (row.Status == RentalRetrievalStatus.Reported) actions.AddRange(["approve", "revise"]);
            if (row.Status == RentalRetrievalStatus.RevisionRequested && trip.ReturnedAt != null) actions.Add("flight-revisit");
            if (row.Status == RentalRetrievalStatus.Approved && trip.ReturnedAt.HasValue)
            {
                if (row.Items.Any(x => x.RemovedAt != null && x.ReceivedAt == null)) actions.Add("receive");
                if (row.Items.Any(x => x.ReceivedAt != null && x.InspectedAt == null)) actions.Add("inspect");
                if (row.Items.All(x => x.RemovedAt == null || x.InspectedAt != null)) actions.Add("complete");
            }
        }
        else
        {
            if (row.Status == RentalRetrievalStatus.Scheduled)
            {
                if (trip.DepartedAt is null && !Mf01Departure.IsExpired(now, row.AppointmentAt) && row.InFieldWindow(now, departing: true)) actions.Add("depart");
                if (trip.DepartedAt != null && trip.ReturnStartedAt is null)
                {
                    actions.Add("abort");
                    if (trip.ArrivedAt is null) actions.Add("arrive");
                    else if (row.InFieldWindow(now, departing: false)) actions.Add("start");
                }
            }
            if (row.Status is RentalRetrievalStatus.OnSite or RentalRetrievalStatus.RevisionRequested)
            {
                if (trip.ReturnStartedAt is null && trip.Number == 1) actions.Add("record");
                if (row.Items.All(x => x.Outcome != RentalRetrievalOutcome.Pending))
                {
                    actions.Add("submit");
                    if (trip.ReturnStartedAt is null) actions.Add("flight-plan");
                }
            }
            if (trip.ReturnStartedAt is null && trip.InstallationCompletedAt != null) actions.Add("start-return");
            if (trip.ReturnStartedAt != null && trip.ReturnedAt is null) actions.Add("finish-return");
        }
        return actions.ToArray();
    }

    private async Task<RentalZoneRetrieval> LockWorkAsync(int id, CancellationToken ct)
    {
        var rental = await db.Set<RentalZoneRetrieval>().Where(x => x.Id == id).Select(x => (int?)x.RentalId).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy chuyến thu hồi.");
        await LockRentalAsync(db, rental, ct);
        return await LoadAsync(id, ct);
    }

    private async Task RequireScopeAsync(RentalZoneRetrieval row, DateTimeOffset now, CancellationToken ct)
    {
        if (row.Trip.Number > 1)
        {
            if ((await RequiredFlightsAsync(row, now, ct)).Length == 0)
                throw new ConflictException("Không còn Zone phù hợp để bay kiểm tra lại.");
            return;
        }
        var scope = await ResolveScopeAsync(row.RentalId, now, row.Id, ct);
        var eligible = scope.Eligible.Select(x => x.SetupId).ToHashSet();
        if (row.Items.Any(x => x.RemovedAt == null && !eligible.Contains(x.SetupId)))
            throw new ConflictException("Quyền thuê, đối soát hoặc danh sách serial đã thay đổi. Kiểm tra lại phạm vi thu hồi.");
    }

    public async Task TransitionAsync(int id, int actor, string action, ActionInput input, CancellationToken ct)
    {
        var admin = await AuthorizeAsync(actor, action is "cancel" or "approve" or "revise" or "complete", ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockWorkAsync(id, ct);
        var trip = row.Trip;
        if (!admin && trip.TechnicianId != actor) throw AccessDeniedException.OutsideScope();
        var now = clock.GetUtcNow();
        RequireRevision(row, input.Revision);
        if (!Actions(row, admin, now).Contains(action)) throw new ConflictException("Thao tác không phù hợp với trạng thái chuyến.");
        if (action is ("submit" or "start-return") &&
            await db.Missions.AnyAsync(m => m.RentalRetrievalId == id &&
                (m.Status == MissionStatus.SCHEDULED || m.Status == MissionStatus.RUNNING), ct))
            throw new ConflictException("Cần kết thúc chuyến bay đang thực hiện trước khi nộp báo cáo hoặc về HQ.");
        var note = Note(input.Note, action is "cancel" or "abort" or "revise" ||
            action == "complete" && row.Items.Any(x => x.RemovedAt == null));
        var images = ValidateImages(input.Images);
        switch (action)
        {
            case "cancel":
                Cancel(row);
                if (trip.Number > 1)
                    row.Trip = await db.Set<InstallationTrip>().Where(x => x.RentalRetrievalId == id && x.ReturnedAt != null)
                        .OrderByDescending(x => x.Number).FirstAsync(ct);
                break;
            case "depart":
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM users WHERE id = {actor} FOR NO KEY UPDATE", ct);
                await RequireScopeAsync(row, now, ct);
                var plan = Read<InstallationTripPlan>(trip.PlanJson);
                await RequireTechnicianAsync(actor, plan, now, row.Id, ct);
                if (TechnicianCalendar.FieldDayStart(now) != TechnicianCalendar.FieldDayStart(plan.AppointmentAt))
                    await Mf01Calendar.EnsureFreeAsync(db, actor, now, now, null, null, ct, now, true, now, row.Id);
                now = clock.GetUtcNow();
                Mf01Departure.RequireValid(now, plan.AppointmentAt);
                trip.DepartedAt = now;
                break;
            case "arrive":
                if (images.Length == 0) throw new ValidationException("Cần ảnh đã đến Farm.");
                trip.ArrivedAt = now;
                trip.ArrivalImagesJson = Write(images);
                break;
            case "start":
                await RequireScopeAsync(row, now, ct);
                trip.InstallationStartedAt = now;
                row.Status = RentalRetrievalStatus.OnSite;
                break;
            case "abort":
                Cancel(row);
                trip.ReturnStartedAt = now;
                break;
            case "submit":
                trip.InstallationCompletedAt ??= now;
                row.Status = RentalRetrievalStatus.Reported;
                break;
            case "revise":
                row.Status = RentalRetrievalStatus.RevisionRequested;
                break;
            case "approve":
                await RequireFlightsPassedAsync(row, now, ct);
                row.Status = RentalRetrievalStatus.Approved;
                break;
            case "start-return":
                trip.ReturnStartedAt = now;
                break;
            case "finish-return":
                trip.ReturnedAt = now;
                break;
            case "complete":
                row.FollowUp = note;
                row.Status = row.Items.All(x => x.RemovedAt != null) ? RentalRetrievalStatus.Completed : RentalRetrievalStatus.Incomplete;
                CloseItems(row);
                break;
            default:
                throw new ConflictException("Thao tác công tác không hợp lệ.");
        }
        Record(row, actor, now, action, new { Note = note, Images = images });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task RecordOutcomeAsync(int id, int itemId, int actor, OutcomeInput input, CancellationToken ct)
    {
        if (await AuthorizeAsync(actor, false, ct)) throw AccessDeniedException.OutsideScope();
        if (!Enum.TryParse<RentalRetrievalOutcome>(input.Outcome, out var outcome) || outcome is not
            (RentalRetrievalOutcome.Removed or RentalRetrievalOutcome.Damaged or RentalRetrievalOutcome.Missing or RentalRetrievalOutcome.Unable))
            throw new ValidationException("Kết quả serial không hợp lệ.");
        var note = Note(input.Note, outcome != RentalRetrievalOutcome.Removed);
        var images = ValidateImages(input.Images);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockWorkAsync(id, ct);
        if (row.Trip.TechnicianId != actor) throw AccessDeniedException.OutsideScope();
        var item = Item(row, itemId);
        var now = clock.GetUtcNow();
        RequireRevision(row, input.Revision);
        if (!Actions(row, false, now).Contains("record") || item.RemovedAt != null && outcome != item.Outcome)
            throw new ConflictException("Không thể đổi tình trạng vật lý của serial đã tháo hoặc sửa ngoài giai đoạn báo cáo.");
        int[] requiredFlightZones = [];
        if (item.RemovedAt == null && outcome is RentalRetrievalOutcome.Removed or RentalRetrievalOutcome.Damaged)
        {
            await RequireScopeAsync(row, now, ct);
            if (item.ZoneId != null)
                requiredFlightZones = await SharedFlightZones(row.FarmId, now).Select(x => x.ZoneId).Distinct().ToArrayAsync(ct);
            await ReleaseSetupAsync(db, item.Setup, actor, now, ct);
            item.RemovedAt = now;
        }
        item.Outcome = outcome;
        item.Note = note;
        item.ImagesJson = Write(images);
        Record(row, actor, now, "serial-outcome", new { ItemId = item.Id, Outcome = outcome.ToString(), Note = note, Images = images, RequiredFlightZones = requiredFlightZones });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task ReceiveAsync(int id, int itemId, int actor, ActionInput input, CancellationToken ct)
    {
        await AuthorizeAsync(actor, true, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockWorkAsync(id, ct);
        var item = Item(row, itemId);
        if (item.ReceivedAt != null) return;
        RequireRevision(row, input.Revision);
        if (row.Status != RentalRetrievalStatus.Approved || row.Trip.ReturnedAt is null || item.RemovedAt is null)
            throw new ConflictException("Chỉ tiếp nhận serial đã tháo sau khi KTV về HQ và báo cáo đã duyệt.");
        var now = clock.GetUtcNow();
        item.ReceivedAt = now;
        var setup = item.Setup;
        var contract = await db.Set<ElectronicRental>().Where(x => x.Id == row.RentalId).Select(x => x.RentalContractId).SingleAsync(ct);
        if (contract.HasValue)
            await db.RentalDeviceAssignments.Where(x => x.ContractId == contract && x.ReturnedAt == null &&
                (setup.GatewayId.HasValue && x.GatewayId == setup.GatewayId || setup.UavId.HasValue && x.UavId == setup.UavId ||
                 setup.SensorNodeId.HasValue && x.SensorNodeId == setup.SensorNodeId) &&
                !db.Set<InstallationDeviceSetup>().Any(s => s.ReleasedAt == null &&
                    (setup.GatewayId.HasValue && s.GatewayId == setup.GatewayId || setup.UavId.HasValue && s.UavId == setup.UavId ||
                     setup.SensorNodeId.HasValue && s.SensorNodeId == setup.SensorNodeId)))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ReturnedAt, now), ct);
        Record(row, actor, now, "hq-receipt", new { ItemId = item.Id, Note = Note(input.Note) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task InspectAsync(int id, int itemId, int actor, InspectionInput input, CancellationToken ct)
    {
        await AuthorizeAsync(actor, true, ct);
        if (input.Condition is not (nameof(RentalRetrievalInspection.Available) or nameof(RentalRetrievalInspection.WaitingRepair)))
            throw new ValidationException("Chọn tình trạng kiểm kê hợp lệ.");
        var inspection = Enum.Parse<RentalRetrievalInspection>(input.Condition);
        var note = Note(input.Note, inspection == RentalRetrievalInspection.WaitingRepair);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockWorkAsync(id, ct);
        var item = Item(row, itemId);
        if (item.Inspection == inspection) return;
        RequireRevision(row, input.Revision);
        if (row.Status != RentalRetrievalStatus.Approved || row.Trip.ReturnedAt is null || !item.CanInspect(inspection))
            throw new ConflictException("Serial chưa được tiếp nhận, đã kiểm kê hoặc đang hỏng.");
        var serial = item.Setup.StockSerial;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT \"Id\" FROM inventory_devices WHERE \"Id\" = {serial.InventoryDeviceId} FOR UPDATE", ct);
        await db.Entry(serial.Device).ReloadAsync(ct);
        if (serial.ReleasedAt != null || serial.Device.Status != InventoryDeviceStatus.Issued ||
            await db.Set<InstallationDeviceSetup>().AnyAsync(x => x.ReleasedAt == null &&
                x.StockSerial.InventoryDeviceId == serial.InventoryDeviceId, ct))
            throw new ConflictException("Tình trạng serial đã thay đổi hoặc còn cấu hình lắp đặt hoạt động.");
        var now = clock.GetUtcNow();
        var target = inspection == RentalRetrievalInspection.Available ? InventoryDeviceStatus.Available : InventoryDeviceStatus.WaitingRepair;
        item.StockMovement = new StockMovement
        {
            Device = serial.Device, ActorId = actor, CreatedAt = now, PreviousStatus = serial.Device.Status,
            Status = target, Reason = $"Thu hồi Zone #{row.Id}, serial {serial.Device.DeviceCode}. {note}"
        };
        item.Inspection = inspection;
        item.InspectedAt = now;
        serial.ReleasedAt = now;
        serial.Device.Status = target;
        Record(row, actor, now, "stock-inspection", new { ItemId = item.Id, Condition = input.Condition, Note = note });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static bool CanApprove(RentalZoneRetrieval row, RentalRetrievalItem item) =>
        row.Status == RentalRetrievalStatus.Completed && !item.Open && item.RedeploymentApprovedAt == null &&
        item.Outcome == RentalRetrievalOutcome.Removed && item.RemovedAt != null && item.ReceivedAt != null &&
        item.Inspection == RentalRetrievalInspection.Available && item.InspectedAt != null && item.StockMovementId != null &&
        item.Setup.GatewayId != null && item.Setup.ReleasedAt != null && item.Setup.StockSerial.ReleasedAt != null &&
        item.Setup.StockSerial.Device.Status == InventoryDeviceStatus.Available;

    public async Task ApproveRedeploymentAsync(int id, int itemId, int actor, ActionInput input, CancellationToken ct)
    {
        await AuthorizeAsync(actor, true, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockWorkAsync(id, ct);
        var item = Item(row, itemId);
        if (item.RedeploymentApprovedAt != null) return;
        RequireRevision(row, input.Revision);
        var serial = item.Setup.StockSerial;
        var now = clock.GetUtcNow();
        await RentalStock.LockTypesAsync(db, [serial.Device.ProductId], ct);
        var free = GatewayRedeployment.Candidates(db, now, approved: false);
        if (!CanApprove(row, item) ||
            !await free.AnyAsync(x => x.Id == itemId, ct) ||
            await RentalStock.ClaimedDeviceIds(db).ContainsAsync(serial.InventoryDeviceId, ct))
            throw new ConflictException("Thiết bị chưa hoàn tất thu hồi, còn ràng buộc hoặc danh tính không hợp lệ.");
        await GuardFlightAvailabilityAsync(db, item.Setup.GatewayId, null, null, now, ct);
        item.RedeploymentApprovedAt = now;
        Record(row, actor, now, "approve-redeployment", new { ItemId = item.Id, item.SetupId, item.Setup.GatewayId, Note = Note(input.Note) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static RentalRetrievalItem Item(RentalZoneRetrieval row, int id) =>
        row.Items.SingleOrDefault(x => x.Id == id) ?? throw new NotFoundException("Serial không nằm trong chuyến thu hồi.");

    private static void CloseItems(RentalZoneRetrieval row)
    {
        foreach (var item in row.Items) item.Open = false;
    }

    private static void Cancel(RentalZoneRetrieval row)
    {
        if (row.Trip.Number > 1)
        {
            row.Status = RentalRetrievalStatus.Reported;
            return;
        }
        row.Status = RentalRetrievalStatus.Cancelled;
        CloseItems(row);
    }

    private static string? Note(string? input, bool required = false)
    {
        var note = input?.Trim();
        if (note?.Length > 2000 || required && string.IsNullOrWhiteSpace(note))
            throw new ValidationException("Nhập ghi chú hoặc lý do hợp lệ, tối đa 2.000 ký tự.");
        return note;
    }

    private static EvidenceImageData[] ValidateImages(EvidenceImageData[]? images)
    {
        EvidenceImages.Decode(images);
        return images ?? [];
    }

    internal static async Task GuardFlightAvailabilityAsync(AppDbContext db, int? gateway, int? uav, int? node,
        DateTimeOffset now, CancellationToken ct)
    {
        if (await db.Missions.AnyAsync(x => (x.Status == MissionStatus.RUNNING || x.Status == MissionStatus.SCHEDULED) &&
            (gateway.HasValue && (x.GatewayId == gateway || x.Targets.Any(t => db.GatewaySensorRegistrations.Any(r =>
                r.SensorGatewayId == gateway && r.RevokedAt == null && r.SensorNodeId == t.SensorNodeId))) ||
             uav.HasValue && x.UavId == uav || node.HasValue && x.Targets.Any(t => t.SensorNodeId == node)), ct) ||
            await FlightReservation.Active(db, now).AnyAsync(x => gateway.HasValue && x.GatewayId == gateway ||
                uav.HasValue && x.UavId == uav, ct) ||
            await FlightReservation.Services(db).AnyAsync(x => gateway.HasValue && x.GatewayId == gateway ||
                uav.HasValue && x.UavId == uav, ct))
            throw new ConflictException("Thiết bị đang được Mission hoặc lịch bay sử dụng.");
    }

    internal static async Task ReleaseSetupAsync(AppDbContext db, InstallationDeviceSetup setup, int actor, DateTimeOffset now, CancellationToken ct,
        bool replaceGatewayAcrossZones = false)
    {
        var gateway = setup.GatewayId;
        var uav = setup.UavId;
        var node = setup.SensorNodeId;
        await GuardFlightAvailabilityAsync(db, gateway, uav, node, now, ct);
        setup.ReleasedAt = now;
        var bindings = db.Set<InstallationChannelBinding>().Where(x => x.SetupId == setup.Id && x.ReleasedAt == null);
        var channels = await bindings.Select(x => x.SensorChannelId).ToArrayAsync(ct);
        await bindings.ExecuteUpdateAsync(p => p.SetProperty(x => x.ReleasedAt, now), ct);
        await db.SaveChangesAsync(ct);
        var setups = db.Set<InstallationDeviceSetup>();
        var nodeStillInstalled = node.HasValue && await setups.AnyAsync(x => x.SensorNodeId == node && x.ReleasedAt == null, ct);
        var gatewayStillInstalled = gateway.HasValue && await setups.AnyAsync(x => x.GatewayId == gateway && x.ReleasedAt == null, ct);
        var uavStillInstalled = uav.HasValue && await setups.AnyAsync(x => x.UavId == uav && x.ReleasedAt == null, ct);
        var revoke = db.GatewaySensorRegistrations.Where(x => x.RevokedAt == null &&
            (replaceGatewayAcrossZones && gateway.HasValue || setup.ZoneId == null || x.SensorNode.ZoneId == setup.ZoneId) &&
            (gateway.HasValue && !gatewayStillInstalled && (x.SensorGatewayId == gateway || x.UavGatewayId == gateway) ||
             node.HasValue && !nodeStillInstalled && x.SensorNodeId == node));
        await revoke.ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now).SetProperty(x => x.RevokedByUserId, actor), ct);
        if (gateway.HasValue && !gatewayStillInstalled || uav.HasValue && !uavStillInstalled)
        {
            var mounts = await db.Gateways.Where(g => g.UavId != null &&
                (gateway.HasValue && !gatewayStillInstalled && g.Id == gateway || uav.HasValue && !uavStillInstalled && g.UavId == uav) &&
                !db.GatewaySensorRegistrations.Any(r => r.UavGatewayId == g.Id && r.RevokedAt == null &&
                    db.Set<ElectronicRentalZone>().Any(z => z.ZoneId == r.SensorNode.ZoneId && z.EndsAt > now &&
                        z.Rental.ActivatedAt != null && z.Rental.CancellationJson == null)))
                .ToArrayAsync(ct);
            foreach (var mount in mounts)
            {
                if (EquipmentService.ApplyUavAssignment(mount, null, actor, now) is { } history) db.Add(history);
            }
        }
        var configurations = await db.Set<InstallationGatewayConfiguration>().Where(x =>
            x.HardwareInvalidatedAt == null && x.SupersededAt == null &&
            (x.SensorGatewaySetupId == setup.Id || x.UavGatewaySetupId == setup.Id ||
             x.Registration.SensorNode.ZoneId == setup.ZoneId)).ToArrayAsync(ct);
        foreach (var config in configurations)
        {
            if (config.SensorGatewaySetupId == setup.Id || config.UavGatewaySetupId == setup.Id ||
                Read<FieldClusterConfiguration>(config.PayloadJson).Sensors.Any(s => s.SetupId == setup.Id))
                config.HardwareInvalidatedAt = now;
        }
        await db.SensorChannels.Where(x => channels.Contains(x.Id) &&
            !db.Set<InstallationChannelBinding>().Any(b => b.SensorChannelId == x.Id && b.ReleasedAt == null))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false), ct);
        if (node.HasValue && !nodeStillInstalled)
            await db.SensorNodes.Where(x => x.Id == node && !db.GatewaySensorRegistrations.Any(r => r.SensorNodeId == x.Id && r.RevokedAt == null))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false), ct);
        var sourceJob = await db.Set<InstallationStockSerial>().Where(x => x.Id == setup.StockSerialId)
            .Select(x => (int?)x.Report.JobId).SingleOrDefaultAsync(ct);
        await db.InstallationDeviceAllocations.Where(x => x.JobId == sourceJob && x.ReleasedAt == null &&
            (gateway.HasValue && !gatewayStillInstalled && x.GatewayId == gateway || uav.HasValue && !uavStillInstalled && x.UavId == uav ||
             node.HasValue && !nodeStillInstalled && x.SensorNodeId == node))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ReleasedAt, now), ct);
    }

    public async Task<(byte[] Content, string Type)?> ImageAsync(int id, int item, int actor, CancellationToken ct)
    {
        var admin = await AuthorizeAsync(actor, false, ct);
        var query = from work in db.Set<RentalZoneRetrieval>().AsNoTracking()
                    from entry in work.Items
                    join product in db.Set<InventoryDeviceType>() on entry.Setup.StockSerial.Device.ProductId equals product.Id
                    where work.Id == id && entry.Id == item && (admin || work.Trip.TechnicianId == actor)
                    select new { product.Image, product.ImageType };
        var result = await query.SingleOrDefaultAsync(ct);
        return result is { Image: not null, ImageType: not null } ? (result.Image, result.ImageType) : null;
    }
}
