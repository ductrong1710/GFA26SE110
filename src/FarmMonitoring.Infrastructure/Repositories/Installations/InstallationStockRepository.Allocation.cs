using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Status = FarmMonitoring.Domain.Entities.InstallationStockReportStatus;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal sealed partial class InstallationStockRepository
{
    // Historical entries are JSON arrays. Only automatic requests use this versioned object.
    private sealed record Allocation(int Schema, HeldLine[] Scope, StockSpareQuantity[] Spares,
        StockPreparationEntry[] Entries, DateTimeOffset Appointment, int RequestRevision,
        DateTimeOffset? ReceivedAt = null, int? ReceivedBy = null, string? Issue = null, string? FlaggedSerial = null,
        FieldStockReturn[]? Returns = null, StockDiscrepancyItem[]? Issues = null);

    private static Allocation? ReadAllocation(InstallationStockReport? report) =>
        report is null ? null : ReadAllocation(report.EntriesJson);

    private static Allocation? ReadAllocation(string json) => json.TrimStart().StartsWith('{')
        ? JsonSerializer.Deserialize<Allocation>(json, Json) is { Schema: 1 } value ? value
            : throw new ConflictException("Phiên bản cấp phát chưa được hỗ trợ.")
        : null;

    internal static async Task DiscardBeforePickupAsync(AppDbContext db, int jobId, DateTimeOffset now, CancellationToken ct)
    {
        var reports = await db.Set<InstallationStockReport>().Include(x => x.Serials).ThenInclude(x => x.Device)
            .Where(x => x.JobId == jobId && (x.Status == Status.AllocationPending || x.Status == Status.Allocated ||
                x.Status == Status.PickupBlocked)).ToArrayAsync(ct);
        if (reports.Length == 0) return;
        if (reports.Any(x => x.Status == Status.PickupBlocked))
            throw new ConflictException("Cần đối soát sự cố tại kho trước khi đổi lịch hoặc phân công.");
        var locks = reports.SelectMany(x => x.Serials).Where(x => x.ReleasedAt == null).ToArray();
        await RentalStock.LockTypesAsync(db, locks.Select(x => x.Device.ProductId).Distinct().ToArray(), ct);
        foreach (var line in locks)
        {
            if (line.Device.Status != InventoryDeviceStatus.Available)
                throw new ConflictException("Cần đối soát thiết bị trước khi đổi phân công.");
            line.ReleasedAt = now;
        }
        foreach (var report in reports)
        {
            report.Status = Status.Discarded;
            report.ReviewReason = "Hủy cấp phát trước khi nhận do thay đổi lịch hoặc phân công.";
        }
    }

    internal static FieldStockSummary? SummarizeStock(InstallationStockReport[] reports, HashSet<int> installed, HashSet<int> faults)
    {
        var received = 0;
        var used = 0;
        var spare = 0;
        var missing = 0;
        var damaged = new HashSet<int>(faults);
        var pending = 0;
        var automatic = false;
        foreach (var report in reports)
        {
            var data = ReadAllocation(report);
            automatic |= data != null;
            var entries = Entries(report);
            var issued = entries.SelectMany(e => e.Serials).ToHashSet();
            var extras = entries.Where(e => e.ProposalLineId == null).SelectMany(e => e.Serials).ToHashSet();
            foreach (var line in report.Serials.Where(s => issued.Contains(s.Device.DeviceCode)))
            {
                received++;
                if (extras.Contains(line.Device.DeviceCode))
                {
                    spare++;
                    if (line.LineKey != null) used++;
                }
                var condition = data?.Returns?.FirstOrDefault(r => r.SerialId == line.Id)?.Condition;
                if (condition == "missing") missing++;
                if (condition == "damaged") damaged.Add(line.Id);
                if (line.ReleasedAt == null && !installed.Contains(line.Id)) pending++;
            }
        }
        return automatic ? new(received, installed.Count, used, spare - used, damaged.Count, missing, pending) : null;
    }

    internal static FieldStockReturn[]? DeclaredReturns(InstallationStockReport report) =>
        ReadAllocation(report) is { } allocation ? allocation.Returns ?? [] : null;

    internal static void DeclareReturns(InstallationStockReport report, IEnumerable<FieldStockReturn> items)
    {
        var allocation = ReadAllocation(report)!;
        report.EntriesJson = JsonSerializer.Serialize(allocation with { Returns = [.. allocation.Returns ?? [], .. items] }, Json);
    }

    private static bool Automatic(Preparation plan, InstallationStockReport? report) =>
        (plan.IsInitialQuantityFlow || plan.HasApprovedScope && !plan.IsCropConversion && plan.Requirements.All(x => x.LineId > 0)) &&
        (report is null || report.TripId != plan.SupplementTripId || ReadAllocation(report) is not null);

    // The approved report keeps its original timestamp. Only an audited change on this trip can supersede it.
    private static bool MatchesAppointment(Preparation plan, Allocation data) =>
        data.Appointment == plan.Job.ScheduledAt || plan.PreviousAppointments.Contains(data.Appointment);

    private static void VerifyAllocation(Preparation plan, Allocation data, InstallationStockReport report)
    {
        if (!plan.SnapshotMatches || plan.Hold.Id != report.HoldId || plan.Hold.Status != RentalStockHoldStatus.Confirmed ||
            plan.Hold.ReleasedAt != null || !plan.Covers(report.TechnicianId) ||
            plan.SupplementTripId != report.TripId || !MatchesAppointment(plan, data) ||
            !HeldScope(plan).SequenceEqual(data.Scope) || !(plan.HasApprovedScope || MatchesConfirmedScope(plan)))
            throw new ConflictException("Phạm vi giữ kho, lịch hoặc phân công đã thay đổi. Hãy tải lại nhiệm vụ.");
    }

    private async Task<InstallationStockReport> RequestAllocationAsync(Preparation plan, InstallationStockReport? previous,
        RequestStockQuantities request, int actor, DateTimeOffset now, CancellationToken ct)
    {
        var job = plan.Job;
        if (plan.Requirements.Length == 0 || plan.Requirements.Any(x => x.Quantity <= 0) ||
            plan.Requirements.Sum(x => (long)x.Quantity) + request.Spares.Sum(x => x.Quantity) > 1000)
            throw new ValidationException("Cần từ 1 đến 1.000 thiết bị trong một lần cấp phát.");
        var data = new Allocation(1, HeldScope(plan), request.Spares, [], job.ScheduledAt, job.Revision);
        var report = new InstallationStockReport
        {
            JobId = job.Id, HoldId = plan.Hold.Id, TechnicianId = actor, TripId = plan.SupplementTripId,
            Version = (previous?.Version ?? 0) + 1, SubmittedAt = now, Status = Status.AllocationPending,
            EntriesJson = JsonSerializer.Serialize(data, Json)
        };
        VerifyAllocation(plan, data, report);
        db.Add(report);
        job.Revision++;
        Log(job, actor, InstallationJobAction.STOCK_SUBMITTED, "Đã gửi yêu cầu cấp phát.", now);
        await db.SaveChangesAsync(ct);
        foreach (var admin in await WorkflowNotifications.RecipientsForRoleAsync(db, RoleNames.FarmAdministrator, ct))
            Notify(admin, "Yêu cầu cấp phát", $"Nhiệm vụ #{job.Id} · yêu cầu #{report.Id} đang chờ duyệt.", now);
        await db.SaveChangesAsync(ct);
        return report;
    }

    internal async Task AllocateApprovedSupplementAsync(InstallationJob job, int reviewer, DateTimeOffset now, CancellationToken ct)
    {
        var plan = await PreparationAsync(job, ct);
        if (!plan.HasApprovedScope || !Automatic(plan, null))
            throw new ConflictException("Chuyến bổ sung chưa có phạm vi cấp phát hợp lệ.");
        var previous = await Reports.Where(r => r.JobId == job.Id).OrderByDescending(r => r.Version).FirstOrDefaultAsync(ct);
        var data = new Allocation(1, HeldScope(plan), [], [], job.ScheduledAt, job.Revision);
        var report = new InstallationStockReport
        {
            JobId = job.Id, HoldId = plan.Hold.Id, TechnicianId = job.TechnicianId, TripId = plan.SupplementTripId,
            Version = (previous?.Version ?? 0) + 1, SubmittedAt = now, Status = Status.AllocationPending,
            EntriesJson = JsonSerializer.Serialize(data, Json)
        };
        VerifyAllocation(plan, data, report);
        db.Add(report);
        await db.SaveChangesAsync(ct);
        await DecideAsync(job, report, reviewer, new ReviewStockPreparation(report.Version, true, null, job.Revision), now, ct);
    }

    // An inspected return must match the latest released setup of this exact device.
    private IQueryable<InventoryDevice> Eligible(int typeId, string? role, int? ownReport = null)
    {
        var claimed = RentalStock.ClaimedDeviceIds(db, installationReportId: ownReport);
        var devices = db.Set<InventoryDevice>().Where(d => d.ProductId == typeId &&
            d.Status == InventoryDeviceStatus.Available &&
            !claimed.Contains(d.Id) &&
            !db.Set<InstallationDeviceSetup>().Any(x => x.StockSerial.InventoryDeviceId == d.Id && x.ReleasedAt == null));
        if (role is "SENSOR_GATEWAY" or "UAV_GATEWAY")
        {
            var expected = role == "SENSOR_GATEWAY" ? GatewayTypes.Sensor : GatewayTypes.Uav;
            var gateways = db.Gateways;
            var returns = GatewayRedeployment.Candidates(db, clock.GetUtcNow(), approved: true);
            devices = devices.Where(d => returns.Any(item => item.Setup.StockSerial.InventoryDeviceId == d.Id) || (
                !db.Set<InstallationDeviceSetup>().Any(s => s.StockSerial.InventoryDeviceId == d.Id && s.GatewayId != null) &&
                gateways.Count(g => g.SerialNumber != null && g.SerialNumber.Trim().ToUpper() == d.DeviceCode.Trim().ToUpper()) <= 1 &&
                !gateways.Any(g => g.SerialNumber != null && g.SerialNumber.Trim().ToUpper() == d.DeviceCode.Trim().ToUpper() &&
                    (!g.IsActive || g.GatewayType != expected || g.CommissionedAt != null ||
                    db.Set<InstallationDeviceSetup>().Any(s => s.GatewayId == g.Id) ||
                    db.InstallationDeviceAllocations.Any(a => a.GatewayId == g.Id && a.ReleasedAt == null) ||
                    db.Set<GatewayCredential>().Any(c => c.GatewayId == g.Id && (!c.IsActive || c.RevokedAt != null))))));
        }
        if (role == "UAV")
            devices = devices.Where(d => !db.Uavs.Any(u => u.SerialNumber != null &&
                u.SerialNumber.Trim().ToUpper() == d.DeviceCode.Trim().ToUpper() &&
                (!u.IsActive || db.Set<InstallationDeviceSetup>().Any(s => s.UavId == u.Id && s.ReleasedAt == null) ||
                db.InstallationDeviceAllocations.Any(a => a.UavId == u.Id && a.ReleasedAt == null))));
        return devices;
    }

    private async Task<StockPreparationType[]> AllocationCatalogAsync(Preparation plan, StockPreparationType[] catalog,
        InstallationStockReport? report, CancellationToken ct)
    {
        var ids = catalog.Select(x => x.Id).ToArray();
        var types = await db.Set<InventoryDeviceType>().AsNoTracking().Where(t => ids.Contains(t.Id))
            .Select(t => new { t.Id, t.DeploymentRole, t.Active }).ToDictionaryAsync(t => t.Id, ct);
        var balances = await RentalStock.Balances(db).Where(b => ids.Contains(b.TypeId))
            .Select(b => new { b.TypeId, Free = db.Set<InventoryDevice>().Count(d => d.ProductId == b.TypeId &&
                d.Status == InventoryDeviceStatus.Available) - b.Held }).ToDictionaryAsync(x => x.TypeId, x => x.Free, ct);
        var locked = report?.Status is Status.Allocated or Status.PickupBlocked ? report.Id : (int?)null;
        // For a return visit, installed units and faults still awaiting a replacement
        // cannot be credited a second time against the original hold.
        Dictionary<int, int> consumed = [];
        if (plan.HasApprovedScope && !locked.HasValue)
        {
            var faults = db.Set<InstallationDeviceFault>();
            consumed = await Serials.Where(s => s.Report.HoldId == plan.Hold.Id && s.ProposalLineId != null &&
                    (s.ReleasedAt == null && s.FieldUnavailableAt == null && !faults.Any(f => f.StockSerialId == s.Id) ||
                     faults.Any(f => f.StockSerialId == s.Id && f.ReplacementStockSerialId == null && f.SupplementReservedAt == null)))
                .GroupBy(s => s.Device.ProductId).Select(g => new { Id = g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.Id, g => g.Count, ct);
        }
        var results = new List<StockPreparationType>();
        foreach (var item in catalog)
        {
            var main = plan.Requirements.Where(x => x.TypeId == item.Id).Sum(x => x.Quantity);
            var held = plan.Hold.Lines.Where(x => x.InventoryDeviceTypeId == item.Id).Sum(x => x.Quantity);
            var own = Math.Clamp(held - consumed.GetValueOrDefault(item.Id), 0, main);
            var extra = locked.HasValue ? ReadAllocation(report)!.Spares.FirstOrDefault(x => x.TypeId == item.Id)?.Quantity ?? 0 : 0;
            var type = types[item.Id];
            var supply = type.Active ? await Eligible(item.Id, type.DeploymentRole, locked).CountAsync(ct) : 0;
            var capacity = Math.Clamp(balances[item.Id] + own + extra, 0, supply);
            results.Add(item with { HeldForJob = own, Allocatable = capacity, Available = Math.Max(0, capacity - main - extra) });
        }
        return results.ToArray();
    }

    private async Task<Preparation> LockedPlanAsync(InstallationJob job, InstallationStockReport report,
        Allocation data, CancellationToken ct)
    {
        EnsureEditable(job);
        var plan = await PreparationAsync(job, ct);
        await LockTypesAsync(plan, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM rental_stock_holds WHERE id = {report.HoldId} FOR UPDATE", ct);
        plan = await PreparationAsync(job, ct);
        VerifyAllocation(plan, data, report);
        if (!await HasRoleAsync(job.TechnicianId, RoleNames.Technician, ct))
            throw new ConflictException("Phân công kỹ thuật viên không còn hợp lệ.");
        return plan;
    }

    private async Task DecideAsync(InstallationJob job, InstallationStockReport report, int actor,
        ReviewStockPreparation input, DateTimeOffset now, CancellationToken ct)
    {
        if (input.ExpectedJobRevision != job.Revision) throw new ConflictException("Tải lại phiên bản nhiệm vụ trước khi duyệt.");
        EnsureEditable(job);
        var data = ReadAllocation(report)!;
        if (input.Approve)
        {
            var plan = await LockedPlanAsync(job, report, data, ct);
            if (job.TripEndAt is null || clock.GetUtcNow() >= job.TripEndAt)
                throw new ConflictException("Lịch công tác đã hết hiệu lực. Cần cập nhật lịch trước khi cấp phát.");
            var ids = plan.Requirements.Select(x => x.TypeId).Distinct().ToArray();
            var types = await db.Set<InventoryDeviceType>().Where(t => ids.Contains(t.Id)).ToArrayAsync(ct);
            var catalog = await AllocationCatalogAsync(plan,
                types.Select(t => new StockPreparationType(t.Id, t.Title, t.Sku, false, 0)).ToArray(), report, ct);
            var entries = new List<StockPreparationEntry>();
            foreach (var type in catalog.OrderBy(t => t.Id))
            {
                var lines = plan.Requirements.Where(l => l.TypeId == type.Id).OrderBy(l => l.LineId).ToArray();
                var spare = data.Spares.SingleOrDefault(x => x.TypeId == type.Id)?.Quantity ?? 0;
                var total = lines.Sum(x => x.Quantity) + spare;
                var capacity = type.Allocatable!.Value;
                if (capacity < total) throw RentalStock.Shortage(type.Name, type.Sku, total, capacity);
                var role = types.Single(t => t.Id == type.Id).DeploymentRole;
                var devices = await Eligible(type.Id, role).OrderBy(d => d.ImportDate).ThenBy(d => d.BatchCode)
                    .ThenBy(d => d.StockImportId).ThenBy(d => d.Id).Take(total).ToArrayAsync(ct);
                if (devices.Length != total) throw RentalStock.Shortage(type.Name, type.Sku, total, devices.Length);
                var offset = 0;
                void Assign(int? lineId, int count)
                {
                    var slice = devices.AsSpan(offset, count).ToArray();
                    offset += count;
                    entries.Add(new(lineId, type.Id, slice.Select(d => d.DeviceCode).ToArray()));
                    foreach (var device in slice)
                        report.Serials.Add(new() { Device = device, ProposalLineId = lineId });
                }
                foreach (var line in lines) Assign(line.LineId, line.Quantity);
                if (spare > 0) Assign(null, spare);
            }
            ValidateLayout(plan, entries.ToArray(), true);
            if (plan.HasApprovedScope)
                await ReserveSupplementQuantitiesAsync(plan, [], now, ct);
            report.EntriesJson = JsonSerializer.Serialize(data with { Entries = entries.ToArray() }, Json);
        }
        report.Status = input.Approve ? Status.Allocated : Status.AllocationRejected;
        report.ReviewedById = actor;
        report.ReviewedAt = now;
        report.ReviewReason = input.Reason?.Trim();
        job.Revision++;
        var title = input.Approve ? "Đã cấp mã thiết bị, chờ nhận tại kho" : "Đã từ chối yêu cầu cấp phát";
        Log(job, actor, input.Approve ? InstallationJobAction.DEVICES_ALLOCATED : InstallationJobAction.STOCK_RETURNED,
            input.Approve ? title : report.ReviewReason!, now);
        Notify(job.TechnicianId, title, $"Nhiệm vụ #{job.Id} · {report.ReviewReason ?? "Mở nhiệm vụ để xem danh sách và giờ nhận."}", now);
        await db.SaveChangesAsync(ct);
    }

    private async Task<string?> PickupBlockedAsync(Preparation plan, Allocation data, CancellationToken ct)
    {
        // JSON retains ticks, PostgreSQL timestamptz stores microseconds.
        static long Micros(DateTimeOffset value) => value.UtcTicks / TimeSpan.TicksPerMicrosecond;
        var job = plan.Job;
        if ((plan.PreviousAppointments.Length > 0 || plan.HasApprovedScope) && clock.GetUtcNow() < job.TripStartAt)
            return "Chưa đến giờ chuẩn bị theo lịch mới.";
        if (job.Status != InstallationJobStatus.ACCEPTED || !MatchesAppointment(plan, data) ||
            job.TripStartAt is not { } start || job.TripEndAt is not { } end ||
            job.TripPlanJson is null || JsonSerializer.Deserialize<InstallationTripPlan>(job.TripPlanJson, Json) is not { } trip ||
            Micros(trip.AppointmentAt) != Micros(job.ScheduledAt) || Micros(trip.EarliestDepartureAt) != Micros(start) ||
            Micros(trip.ExpectedReturnAt) != Micros(end))
            return "Lịch nhận thiết bị đã thay đổi hoặc không hợp lệ.";
        if (await db.Set<InstallationTrip>().AnyAsync(t => t.TechnicianId == job.TechnicianId &&
            t.DepartedAt != null && t.ReturnedAt == null, ct)) return "Cần xác nhận về trụ sở sau chuyến trước.";
        return null;
    }

    private async Task<InstallationStockReport> CurrentAllocationAsync(int jobId, int reportId, CancellationToken ct)
    {
        var report = await Reports.Include(x => x.Serials).ThenInclude(x => x.Device)
            .Where(x => x.JobId == jobId).OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
        if (report?.Id != reportId || ReadAllocation(report) is null)
            throw new ConflictException("Yêu cầu cấp phát đã thay đổi.");
        return report;
    }

    public async Task<StockPreparationView> ReceiveAsync(int jobId, int actor, ConfirmStockPickup input, DateTimeOffset now, CancellationToken ct)
    {
        if (!input.ReceivedInFull) throw new ValidationException("Cần đối chiếu đủ số lượng, loại và tình trạng thiết bị.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var job = await TechnicianJobAsync(jobId, actor, true, ct, viewHistory: true);
        var report = await CurrentAllocationAsync(jobId, input.ReportId, ct);
        var data = ReadAllocation(report)!;
        if (report.Status == Status.Approved && data.ReceivedBy == actor)
        {
            await tx.CommitAsync(ct);
            return await TechnicianViewAsync(jobId, actor, ct);
        }
        if (job.Revision != input.ExpectedRevision || report.Status != Status.Allocated || data.Issue != null)
            throw new ConflictException("Yêu cầu chưa được cấp đủ hoặc đã thay đổi.");
        var plan = await LockedPlanAsync(job, report, data, ct);
        now = clock.GetUtcNow();
        if (await PickupBlockedAsync(plan, data, ct) is { } reason) throw new ConflictException(reason);
        // Check the assigned trip, not the interval between warehouse pickup and travel.
        await Mf01Calendar.EnsureFreeAsync(db, actor, job.TripStartAt!.Value, job.TripEndAt!.Value,
            jobId, null, ct, now, true, job.ScheduledAt);
        ValidateLayout(plan, data.Entries, true);
        var devices = await ValidateDevicesAsync(plan, data.Entries, report.Id, ct);
        var locks = report.Serials.Where(s => s.ReleasedAt == null).ToArray();
        if (devices.Count != locks.Length || !devices.Select(x => (x.Device.Id, x.LineId)).ToHashSet()
            .SetEquals(locks.Select(x => (x.InventoryDeviceId, x.LineKey))) ||
            !data.Spares.Select(s => (s.TypeId, s.Quantity)).ToHashSet()
            .SetEquals(data.Entries.Where(x => x.ProposalLineId == null).Select(x => (x.TypeId, x.Serials.Length))))
            throw new ConflictException("Danh sách thiết bị đang khóa không khớp yêu cầu được duyệt.");
        foreach (var group in devices.GroupBy(x => x.Device.ProductId))
        {
            var ids = group.Select(x => x.Device.Id).ToArray();
            var role = await db.Set<InventoryDeviceType>().Where(t => t.Id == group.Key).Select(t => t.DeploymentRole).SingleAsync(ct);
            if (await Eligible(group.Key, role, report.Id).CountAsync(x => ids.Contains(x.Id), ct) != ids.Length)
                throw new ConflictException("Thiết bị không còn đủ điều kiện. Hãy báo kho để đối soát.");
        }
        await IssueAsync(plan, report, devices, actor, now, ct);
        report.EntriesJson = JsonSerializer.Serialize(data with { ReceivedAt = now, ReceivedBy = actor }, Json);
        job.Revision++;
        Log(job, actor, InstallationJobAction.STOCK_ISSUED, $"KTV đã nhận đủ thiết bị theo yêu cầu #{report.Id}.", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(plan, actor, report.Id, ct);
    }

    public async Task<StockPreparationView> FlagAsync(int jobId, int actor, StockDiscrepancy input, DateTimeOffset now, CancellationToken ct)
    {
        var items = input.Items ?? [new StockDiscrepancyItem(input.Serial ?? "", input.Reason ?? "")];
        if (items.Length == 0 || items.Any(x => x is null || string.IsNullOrWhiteSpace(x.Serial)) ||
            items.Select(x => x.Serial).Distinct().Count() != items.Length)
            throw new ValidationException("Chọn ít nhất một mã thiết bị và không chọn trùng.");
        if (items.Any(x => x.Reason?.Trim() is not { Length: > 0 and <= 800 }))
            throw new ValidationException("Nhập nguyên nhân thiếu hoặc hỏng thiết bị, tối đa 800 ký tự.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var job = await TechnicianJobAsync(jobId, actor, true, ct);
        var report = await CurrentAllocationAsync(jobId, input.ReportId, ct);
        var data = ReadAllocation(report)!;
        if (job.Revision != input.ExpectedRevision || report.Status != Status.Allocated || !((await PreparationAsync(job, ct)).Covers(report.TechnicianId)) ||
            items.Any(item => !report.Serials.Any(s => s.ReleasedAt == null && s.Device.DeviceCode == item.Serial)))
            throw new ConflictException("Mã không thuộc lần cấp phát đang chờ nhận.");
        var issues = items.Select(x => x with { Reason = x.Reason.Trim() }).ToArray();
        var notes = issues.Select(x => $"{x.Serial} · {x.Reason}").ToArray();
        report.Status = Status.PickupBlocked;
        report.EntriesJson = JsonSerializer.Serialize(data with { Issue = string.Join("\n", notes), Issues = issues }, Json);
        job.Revision++;
        foreach (var note in notes) Log(job, actor, InstallationJobAction.STOCK_RETURNED, note, now);
        foreach (var admin in await WorkflowNotifications.RecipientsForRoleAsync(db, RoleNames.FarmAdministrator, ct))
            Notify(admin, "Cần đối soát thiết bị tại kho", $"Nhiệm vụ #{jobId} · yêu cầu #{report.Id}.", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await TechnicianViewAsync(jobId, actor, ct);
    }

    private async Task ResolveAsync(InstallationJob job, InstallationStockReport report, int actor,
        ReviewStockPreparation input, DateTimeOffset now, CancellationToken ct)
    {
        if (job.Revision != input.ExpectedJobRevision) throw new ConflictException("Hãy tải lại yêu cầu.");
        var data = ReadAllocation(report)!;
        await LockedPlanAsync(job, report, data, ct);
        await db.Entry(report).Collection(x => x.Serials).Query().Include(x => x.Device).LoadAsync(ct);
        // Previously blocked requests only stored one serial.
        var issues = data.Issues ?? [new StockDiscrepancyItem(data.FlaggedSerial!, data.Issue ?? "")];
        var reasons = issues.ToDictionary(x => x.Serial, x => x.Reason);
        var flagged = report.Serials.Where(s => s.ReleasedAt == null && reasons.ContainsKey(s.Device.DeviceCode)).ToArray();
        if (flagged.Length == 0 || flagged.Length != issues.Length ||
            flagged.Any(s => s.Device.Status != InventoryDeviceStatus.Available))
            throw new ConflictException("Trạng thái thiết bị đã thay đổi, cần đối soát kho.");
        var replacements = new Dictionary<string, string>();
        foreach (var group in flagged.GroupBy(s => s.Device.ProductId))
        {
            var type = await db.Set<InventoryDeviceType>().SingleAsync(t => t.Id == group.Key, ct);
            var count = group.Count();
            var devices = await Eligible(type.Id, type.DeploymentRole).OrderBy(d => d.ImportDate).ThenBy(d => d.BatchCode)
                .ThenBy(d => d.StockImportId).ThenBy(d => d.Id).Take(count).ToArrayAsync(ct);
            if (!input.Approve || devices.Length != count ||
                !await RentalStock.Balances(db).AnyAsync(b => b.TypeId == type.Id && b.Available >= count, ct))
                throw new ConflictException("Chưa đủ thiết bị thay cùng SKU. Giữ khóa và chờ đối soát hoặc nhập bổ sung.");
            foreach (var (old, next) in group.OrderBy(s => s.Id).Zip(devices))
            {
                old.ReleasedAt = now;
                old.Device.Status = InventoryDeviceStatus.WaitingRepair;
                db.Add(new StockMovement { Device = old.Device, ActorId = actor, InstallationStockReportId = report.Id, CreatedAt = now,
                    PreviousStatus = InventoryDeviceStatus.Available, Status = old.Device.Status,
                    Reason = $"Cách ly chờ kiểm tra: {reasons[old.Device.DeviceCode]}" });
                report.Serials.Add(new() { Device = next, ProposalLineId = old.ProposalLineId });
                replacements.Add(old.Device.DeviceCode, next.DeviceCode);
                Log(job, actor, InstallationJobAction.DEVICES_ALLOCATED,
                    $"Thay {old.Device.DeviceCode} bằng {next.DeviceCode} cho yêu cầu #{report.Id}.", now);
            }
        }
        var entries = data.Entries.Select(e => e with { Serials = e.Serials.Select(s => replacements.GetValueOrDefault(s, s)).ToArray() }).ToArray();
        report.EntriesJson = JsonSerializer.Serialize(data with { Issue = null, FlaggedSerial = null, Issues = null, Entries = entries }, Json);
        report.Status = Status.Allocated;
        job.Revision++;
        Notify(job.TechnicianId, "Đã thay thiết bị tại kho",
            $"Đã thay {replacements.Count} thiết bị cho yêu cầu #{report.Id}. Kiểm tra lại danh sách trước khi nhận.", now);
        await db.SaveChangesAsync(ct);
    }
}
