using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal sealed partial class InstallationStockRepository(AppDbContext db, TimeProvider clock,
    FarmRentalTestingOptions? farmRentalTesting = null) : IInstallationStockRepository
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private IQueryable<InstallationStockReport> Reports => db.Set<InstallationStockReport>();
    private IQueryable<InstallationStockSerial> Serials => db.Set<InstallationStockSerial>();
    private DbSet<InstallationStockSpareQuantity> SpareQuantities => db.Set<InstallationStockSpareQuantity>();
    private sealed record Preparation(InstallationJob Job, RentalStockHold Hold, string FarmName, StockPreparationRequirement[] Requirements,
        int? SupplementTripId, bool IsCropConversion, bool HasApprovedScope, bool IsInitialQuantityFlow, bool SnapshotMatches, DateTimeOffset[] PreviousAppointments, int[] PreviousTechnicians)
    {
        public bool Covers(int technicianId) => Job.TechnicianId == technicianId || PreviousTechnicians.Contains(technicianId);
    }

    private IQueryable<InstallationStockReport> ApprovedQuantities(Preparation plan) => Reports.Where(x =>
        x.JobId == plan.Job.Id && x.TripId == plan.SupplementTripId && x.Status == InstallationStockReportStatus.QuantityApproved);

    private bool QuantityFlowEnabled(Preparation plan) =>
        plan.IsInitialQuantityFlow || plan.HasApprovedScope || plan.IsCropConversion || farmRentalTesting?.Enabled == true;

    private string? QuantityRequestBlockedReason(Preparation plan, InstallationStockReport? previous)
    {
        if (plan.Job.Status != InstallationJobStatus.ACCEPTED)
            return "Nhiệm vụ chưa ở trạng thái có thể gửi yêu cầu số lượng.";
        if (!RequiresQuantityApproval(plan) || !QuantityFlowEnabled(plan))
            return "Nhiệm vụ chưa đủ điều kiện áp dụng quy trình duyệt số lượng.";
        if (plan.IsInitialQuantityFlow && previous?.TripId is not null)
            return "Nhiệm vụ đã có báo cáo kho của chuyến lắp đặt tiếp theo.";
        return previous is not null && previous.TripId == plan.SupplementTripId &&
            previous.Status is not (InstallationStockReportStatus.QuantityReturned or InstallationStockReportStatus.AllocationRejected or InstallationStockReportStatus.Discarded)
            ? "Nhiệm vụ đã có yêu cầu cấp phát hoặc báo cáo serial chưa thể gửi lại."
            : null;
    }

    public async Task<StockPreparationView> TechnicianViewAsync(int jobId, int actor, CancellationToken ct)
    {
        var job = await TechnicianJobAsync(jobId, actor, false, ct, viewHistory: true);
        return await ViewAsync(await PreparationAsync(job, ct), actor, null, ct);
    }

    public async Task<StockSerialCheck> CheckAsync(int jobId, int actor, CheckStockSerial request, CancellationToken ct)
    {
        var job = await TechnicianJobAsync(jobId, actor, false, ct);
        EnsureEditable(job);
        var plan = await PreparationAsync(job, ct);
        RequireType(plan, request.ProposalLineId, request.TypeId);
        if (await SerialSelectionBlockedAsync(plan, request.TypeId, request.ProposalLineId, ct) is { } blocked)
            return new(false, blocked);
        var serial = request.Serial?.Trim();
        if (string.IsNullOrEmpty(serial) || serial.Length > 120 || serial.Any(char.IsControl))
            return new(false, "Nhập mã serial hợp lệ, tối đa 120 ký tự.");
        var device = await db.Set<InventoryDevice>().AsNoTracking().SingleOrDefaultAsync(x => x.DeviceCode == serial, ct);
        var message = await DeviceErrorAsync(device, request.TypeId, null, ct);
        return message is null ? new(true, "Serial hợp lệ.") : new(false, message);
    }

    public async Task<IReadOnlyList<string>> ListSerialsAsync(int jobId, int actor, int typeId, int? proposalLineId,
        string? search, CancellationToken ct)
    {
        var job = await TechnicianJobAsync(jobId, actor, false, ct);
        EnsureEditable(job);
        var plan = await PreparationAsync(job, ct);
        RequireType(plan, proposalLineId, typeId);
        if (await SerialSelectionBlockedAsync(plan, typeId, proposalLineId, ct) is { } blocked)
            throw new ConflictException(blocked);
        var devices = db.Set<InventoryDevice>().Where(device => device.ProductId == typeId &&
            device.Status == InventoryDeviceStatus.Available &&
            !RentalStock.ClaimedDeviceIds(db).Contains(device.Id));
        var term = search?.Trim();
        if (term is { Length: > 120 })
            throw new ValidationException("Tìm kiếm serial tối đa 120 ký tự.");
        if (!string.IsNullOrEmpty(term))
        {
            var normalized = term.ToUpperInvariant();
            devices = devices.Where(device => device.DeviceCode.ToUpper().Contains(normalized));
        }
        return await devices.OrderBy(device => device.DeviceCode).Select(device => device.DeviceCode).Take(50).ToArrayAsync(ct);
    }

    private async Task<string?> SerialSelectionBlockedAsync(Preparation plan, int typeId, int? proposalLineId, CancellationToken ct)
    {
        if (await TestedSupplementOpensAtAsync(plan, ct) is { } opensAt && clock.GetUtcNow() < opensAt)
            return "Chưa đến thời gian chuẩn bị và nhận thiết bị theo lịch.";
        if (plan.IsInitialQuantityFlow)
        {
            var authorization = await ApprovedQuantities(plan).SingleOrDefaultAsync(ct);
            VerifyHeldScope(plan, authorization);
            var approved = authorization?.HoldId == plan.Hold.Id;
            if (await InitialPickupBlockedAsync(plan, approved, ct) is { } blocked) return blocked;
        }
        else if (RequiresQuantityApproval(plan) && (SerialEntryOpensAt(plan) is not DateTimeOffset opens ||
            clock.GetUtcNow() < opens || !await ApprovedQuantities(plan).AnyAsync(x => x.HoldId == plan.Hold.Id, ct)))
            return "Cần duyệt số lượng và đến giờ chuẩn bị mới được kiểm tra serial.";
        if (!await db.Set<InventoryDeviceType>().AnyAsync(x => x.Id == typeId && x.Active, ct))
            return "Loại thiết bị đã ngừng sử dụng.";
        if (proposalLineId is null && RequiresQuantityApproval(plan) &&
            !await SpareQuantities.AnyAsync(x => x.TypeId == typeId && x.Report.JobId == plan.Job.Id &&
                x.Report.TripId == plan.SupplementTripId && x.Report.Status == InstallationStockReportStatus.QuantityApproved, ct))
            return "SKU dự phòng chưa được duyệt.";
        if (proposalLineId is null && !RequiresQuantityApproval(plan) && !await RentalStock.Balances(db)
                .AnyAsync(x => x.TypeId == typeId && x.Available > 0, ct))
            return "Không còn tồn tự do cho thiết bị dự phòng.";
        return null;
    }

    public async Task<StockPreparationPhoto> PhotoAsync(int jobId, int typeId, int actor, CancellationToken ct)
    {
        var admin = await HasRoleAsync(actor, RoleNames.FarmAdministrator, ct);
        var job = admin
            ? await db.InstallationJobs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == jobId, ct)
                ?? throw new NotFoundException("Không tìm thấy nhiệm vụ lắp đặt.")
            : await TechnicianJobAsync(jobId, actor, false, ct);
        var plan = await PreparationAsync(job, ct);
        RequireType(plan, null, typeId);
        var image = await db.Set<InventoryDeviceType>().Where(x => x.Id == typeId && x.Image != null && x.ImageType != null)
            .Select(x => new StockPreparationPhoto(x.Image!, x.ImageType!)).SingleOrDefaultAsync(ct);
        return image ?? throw new NotFoundException("Thiết bị chưa có ảnh.");
    }

    // Only a new first-trip request may use the already approved proposal. Never convert old decisions.
    private static bool MatchesConfirmedScope(Preparation plan) =>
        plan.IsInitialQuantityFlow && plan.SupplementTripId is null && plan.Requirements.Length > 0 &&
        plan.Hold is { Status: RentalStockHoldStatus.Confirmed, ConfirmedAt: not null, ReleasedAt: null, DeviceProposalId: > 0 } &&
        plan.Hold.Lines.Select(x => (x.InventoryDeviceTypeId, x.Quantity)).ToHashSet()
            .SetEquals(plan.Requirements.GroupBy(x => x.TypeId).Select(g => (g.Key, g.Sum(x => x.Quantity))));

    private sealed record HeldLine(int ProposalLineId, int TypeId, int? ZoneId, string Scope, int Quantity)
    {
        public string Source => "CONFIRMED_HOLD";
        public string[] Serials => [];
    }
    private static HeldLine[] HeldScope(Preparation plan) => plan.Requirements.OrderBy(x => x.LineId)
        .Select(x => new HeldLine(x.LineId, x.TypeId, x.ZoneId, x.EquipmentScope, x.Quantity)).ToArray();

    private static bool FromHold(InstallationStockReport? report)
    {
        if (report is not { Status: InstallationStockReportStatus.QuantityApproved, ReviewedById: null,
            ReviewedAt: not null, Version: 1 }) return false;
        using var snapshot = JsonDocument.Parse(report.EntriesJson);
        var lines = snapshot.RootElement;
        return lines.GetArrayLength() > 0 && lines[0].TryGetProperty("source", out var source)
            && source.GetString() == "CONFIRMED_HOLD";
    }

    private static void VerifyHeldScope(Preparation plan, InstallationStockReport? approval)
    {
        if (FromHold(approval) && (!MatchesConfirmedScope(plan) || approval!.HoldId != plan.Hold.Id ||
            !plan.Covers(approval.TechnicianId) ||
            !(JsonSerializer.Deserialize<HeldLine[]>(approval.EntriesJson, Json) ?? []).SequenceEqual(HeldScope(plan))))
            throw new ConflictException("Phạm vi cấp phát hoặc phân công đã thay đổi. Hãy kiểm tra lại phương án.");
    }

    public async Task<StockPreparationView> RequestQuantitiesAsync(int jobId, int actor, RequestStockQuantities request,
        DateTimeOffset now, CancellationToken ct)
    {
        if (request.Spares is not { Length: <= 100 } ||
            request.Spares.Any(x => x is null || x.Quantity is < 0 or > 1000 || x.Reason?.Trim().Length > 1000) ||
            request.Spares.Select(x => x.TypeId).Distinct().Count() != request.Spares.Length)
            throw new ValidationException("Mỗi SKU dự phòng cần số lượng hợp lệ và chỉ được đề nghị một lần.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var job = await TechnicianJobAsync(jobId, actor, true, ct);
        EnsureEditable(job);

        var plan = await PreparationAsync(job, ct);
        var previous = await Reports.Where(x => x.JobId == jobId).OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
        if (ReadAllocation(previous) is { } pending && previous!.TechnicianId == actor &&
            pending.RequestRevision == request.ExpectedRevision && previous.Status == InstallationStockReportStatus.AllocationPending &&
            pending.Spares.SequenceEqual(request.Spares.Where(x => x.Quantity > 0)))
        {
            await tx.CommitAsync(ct);
            return await ViewAsync(plan, actor, previous.Id, ct);
        }
        if (job.Revision != request.ExpectedRevision) throw new ConflictException("Nhiệm vụ đã thay đổi. Hãy tải lại.");
        if (QuantityRequestBlockedReason(plan, previous) is { } blocked)
            throw new ConflictException(blocked);
        foreach (var line in request.Spares) RequireType(plan, null, line.TypeId);
        request = request with { Spares = request.Spares.Where(x => x.Quantity > 0).ToArray() };
        if (request.UseConfirmedHold && (previous is not null || request.Spares.Length != 0 || !MatchesConfirmedScope(plan)))
            throw new ConflictException("Lượt giữ chỉ áp dụng cho thiết bị chính của chuyến đầu.");
        if (Automatic(plan, previous))
        {
            var submitted = await RequestAllocationAsync(plan, previous, request, actor, now, ct);
            await tx.CommitAsync(ct);
            return await ViewAsync(plan, actor, submitted.Id, ct);
        }
        if (plan.IsInitialQuantityFlow)
            await ValidateSpareAvailabilityAsync(plan, request.Spares, ct);
        if (request.UseConfirmedHold)
        {
            if (previous is not null || request.Spares.Length != 0 || !MatchesConfirmedScope(plan))
                throw new ConflictException("Chỉ dùng lượt giữ đã xác nhận cho lần cấp chính đầu tiên, không kèm dự phòng.");
            await LockTypesAsync(plan, ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM rental_stock_holds WHERE id = {plan.Hold.Id} FOR UPDATE", ct);
            var lockedPlan = await PreparationAsync(job, ct);
            if (plan.Hold.Id != lockedPlan.Hold.Id || !HeldScope(plan).SequenceEqual(HeldScope(lockedPlan)) ||
                !MatchesConfirmedScope(lockedPlan))
                throw new ConflictException("Lượt giữ đã thay đổi. Hãy tải lại.");
            var ids = plan.Requirements.Select(x => x.TypeId).Distinct().ToArray();
            var physical = db.Set<InventoryDevice>();
            if (await RentalStock.Balances(db).AnyAsync(b => ids.Contains(b.TypeId) &&
                b.Held > physical.Count(d => d.ProductId == b.TypeId && d.Status == InventoryDeviceStatus.Available), ct))
                throw new ConflictException("Tồn vật lý không đủ cho các lượt giữ. Cần Admin đối soát kho.");
        }
        var report = new InstallationStockReport
        {
            JobId = jobId, HoldId = plan.Hold.Id, TechnicianId = actor, TripId = plan.SupplementTripId, Version = (previous?.Version ?? 0) + 1,
            Status = InstallationStockReportStatus.QuantityPending, SubmittedAt = now
        };
        if (request.UseConfirmedHold)
        {
            report.Status = InstallationStockReportStatus.QuantityApproved;
            report.ReviewedAt = now;
            report.Note = $"Tự cấp theo phương án #{plan.Hold.DeviceProposalId}, lượt giữ #{plan.Hold.Id}.";
            report.EntriesJson = JsonSerializer.Serialize(HeldScope(plan), Json);
        }
        db.Add(report);
        SpareQuantities.AddRange(request.Spares.Select(x => new InstallationStockSpareQuantity
        {
            Report = report, TypeId = x.TypeId, Quantity = x.Quantity, Reason = x.Reason?.Trim() ?? string.Empty
        }));
        job.Revision++;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(plan, actor, report.Id, ct);
    }

    private static bool RequiresQuantityApproval(Preparation plan) =>
        plan.IsInitialQuantityFlow || plan.HasApprovedScope ||
        plan.SupplementTripId is null && (plan.IsCropConversion || plan.Requirements.Any(line => line.EquipmentScope == "FARM"));

    private async Task ValidateSpareAvailabilityAsync(Preparation plan, IReadOnlyList<StockSpareQuantity> spares, CancellationToken ct)
    {
        if (spares.Count == 0) return;
        var ids = spares.Select(x => x.TypeId).ToArray();
        var availability = await RentalStock.Balances(db).Where(x => ids.Contains(x.TypeId))
            .ToDictionaryAsync(x => x.TypeId, x => x.Available, ct);
        var activeTypes = (await db.Set<InventoryDeviceType>().Where(x => ids.Contains(x.Id) && x.Active)
            .Select(x => x.Id).ToArrayAsync(ct)).ToHashSet();
        foreach (var spare in spares)
        {
            var available = activeTypes.Contains(spare.TypeId) ? availability.GetValueOrDefault(spare.TypeId) : 0;
            if (spare.Quantity <= available) continue;
            var line = plan.Requirements.First(x => x.TypeId == spare.TypeId);
            throw RentalStock.Shortage(line.Name, line.Sku, spare.Quantity, available);
        }
    }

    private static DateTimeOffset? SerialEntryOpensAt(Preparation plan) =>
        !plan.IsInitialQuantityFlow && RequiresQuantityApproval(plan) && plan.Job.TripPlanJson is { } json
            ? JsonSerializer.Deserialize<InstallationTripPlan>(json, Json)?.EarliestDepartureAt : null;

    private Task<bool> HasUnfinishedTripAsync(InstallationJob job, CancellationToken ct) =>
        db.Set<InstallationTrip>().AnyAsync(x => x.JobId != job.Id && x.TechnicianId == job.TechnicianId &&
            x.DepartedAt != null && x.ReturnedAt == null, ct);

    private async Task<string?> InitialPickupBlockedAsync(Preparation plan, bool approvedForHold, CancellationToken ct)
    {
        if (plan.Job.Status != InstallationJobStatus.ACCEPTED)
            return "Nhiệm vụ chưa ở trạng thái có thể nhận thiết bị tại kho.";
        if (!approvedForHold)
            return "Chờ Admin duyệt yêu cầu cấp phát theo lượt giữ kho hiện tại.";
        return await HasUnfinishedTripAsync(plan.Job, ct)
            ? "Cần hoàn tất chuyến lắp đặt trước khi nhận thiết bị."
            : null;
    }

    private async Task<DateTimeOffset?> TestedSupplementOpensAtAsync(Preparation plan, CancellationToken ct) =>
        plan.SupplementTripId.HasValue && await db.Set<InstallationTestAttempt>()
            .AnyAsync(row => row.InstallationJobId == plan.Job.Id, ct)
            ? plan.Job.TripStartAt : null;

    public async Task<StockPreparationView> SaveAsync(int jobId, int actor, SaveStockPreparation request, bool submit,
        DateTimeOffset now, CancellationToken ct)
    {
        if (request.ExpectedRevision <= 0 || request.Entries is null || request.Entries.Length > 1000 ||
            request.Note?.Trim().Length > 2000 || request.Entries.Any(entry => entry is null || entry.Serials is null ||
                entry.Serials.Length > 1000 || entry.Reason?.Trim().Length > 1000 ||
                entry.Serials.Any(serial => serial is null || serial.Trim().Length > 120 || serial.Any(char.IsControl))) ||
            request.Entries.Sum(x => x.Serials.Length) > 1000)
            throw new ValidationException("Dữ liệu chuẩn bị thiết bị không hợp lệ.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var job = await TechnicianJobAsync(jobId, actor, true, ct);
        EnsureEditable(job);
        if (job.Revision != request.ExpectedRevision)
            throw new ConflictException("Nhiệm vụ đã thay đổi. Hãy tải lại trước khi lưu.");
        var plan = await PreparationAsync(job, ct);
        if (Automatic(plan, await Reports.Where(x => x.JobId == job.Id).OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct)))
            throw new ConflictException("Kho tự cấp mã theo yêu cầu đã duyệt.");
        if (await TestedSupplementOpensAtAsync(plan, ct) is { } opensAt && now < opensAt)
            throw new ConflictException("Chưa đến thời gian chuẩn bị và nhận thiết bị theo lịch.");
        var entries = request.Entries.Select(x => x with
        {
            Serials = x.Serials.Select(code => code.Trim()).ToArray(), Reason = x.Reason?.Trim()
        }).ToArray();
        ValidateLayout(plan, entries, submit);
        if (RequiresQuantityApproval(plan) && !QuantityFlowEnabled(plan))
            throw new ConflictException("Chưa mở cấp phát thiết bị Farm ngoài kiểm thử cô lập.");
        var approved = RequiresQuantityApproval(plan)
            ? await ApprovedQuantities(plan).SingleOrDefaultAsync(ct)
            : null;
        VerifyHeldScope(plan, approved);
        if (plan.IsInitialQuantityFlow &&
            await InitialPickupBlockedAsync(plan, approved?.HoldId == plan.Hold.Id, ct) is { } pickupBlocked)
            throw new ConflictException(pickupBlocked);
        if (RequiresQuantityApproval(plan) && approved is null)
            throw new ConflictException("Admin cần duyệt số lượng trước khi nhập serial.");
        if (approved is not null && !plan.IsInitialQuantityFlow)
        {
            if (SerialEntryOpensAt(plan) is not DateTimeOffset opens || now < opens)
                throw new ConflictException("Chưa đến thời gian chuẩn bị và nhận thiết bị theo lịch.");
            if (await HasUnfinishedTripAsync(job, ct))
                throw new ConflictException("Cần hoàn tất chuyến lắp đặt trước khi nhận thiết bị.");
        }
        var reservation = approved is null ? [] : await SpareQuantities.AsNoTracking().Where(x => x.ReportId == approved.Id).ToArrayAsync(ct);
        if (approved is not null && (approved.HoldId != plan.Hold.Id || (submit &&
            !reservation.Select(x => (x.TypeId, x.Quantity)).ToHashSet().SetEquals(entries.Where(x => x.ProposalLineId is null)
                .Select(x => (x.TypeId, x.Serials.Length))))))
            throw new ConflictException("Số lượng serial dự phòng phải đúng yêu cầu đã duyệt.");
        var report = await Reports.Where(x => x.JobId == jobId).OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
        if (report is not { Status: InstallationStockReportStatus.Draft, TechnicianId: var technician } || technician != actor)
        {
            if (report?.Status == InstallationStockReportStatus.Draft) report.Status = InstallationStockReportStatus.Discarded;
            report = new InstallationStockReport { JobId = jobId, HoldId = plan.Hold.Id, TechnicianId = actor,
                TripId = plan.SupplementTripId, Version = (report?.Version ?? 0) + 1 };
            db.Add(report);
        }
        report.EntriesJson = JsonSerializer.Serialize(entries, Json);
        report.Note = request.Note?.Trim() ?? "";
        job.Revision++;
        if (submit)
        {
            await LockTypesAsync(plan, ct);
            var devices = await ValidateDevicesAsync(plan, entries, null, ct, reservation);
            report.Serials = devices.Select(x => new InstallationStockSerial
            {
                Device = x.Device, ProposalLineId = x.LineId > 0 ? x.LineId : null,
                RentalSupplementLineId = !plan.IsCropConversion && x.LineId < 0 ? -x.LineId : null,
                CropConversionLineNo = plan.IsCropConversion && x.LineId < 0 ? -x.LineId : null
            }).ToList();
            report.Status = InstallationStockReportStatus.Pending;
            report.SubmittedAt = now;
            job.Status = InstallationJobStatus.STOCK_REVIEW;
            Log(job, actor, InstallationJobAction.STOCK_SUBMITTED, "Đã gửi báo cáo đề nghị xuất kho.", now);
            await db.SaveChangesAsync(ct);
            var admins = await WorkflowNotifications.RecipientsForRoleAsync(db, RoleNames.FarmAdministrator, ct);
            foreach (var admin in admins)
                Notify(admin, "Yêu cầu xuất kho chờ duyệt", $"Yêu cầu xuất kho #{report.Id} của nhiệm vụ lắp đặt #{job.Id} đã được gửi.", now);
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await ViewAsync(plan, actor, null, ct);
    }

    public async Task<PagedResult<StockPreparationSummary>> ListAsync(int actor, PageQuery query, CancellationToken ct)
    {
        await RequireRoleAsync(actor, RoleNames.FarmAdministrator, ct);
        var rows = from report in Reports.AsNoTracking()
                   join technician in db.Users on report.TechnicianId equals technician.Id
                   where report.SubmittedAt != null
                   select new { Report = report, TechnicianName = technician.FullName, FarmName = report.Job.InstallationRequest.Farm.Name };
        if (query.Search?.Trim() is { Length: > 0 } search)
        {
            _ = int.TryParse(search.TrimStart('#'), out var key);
            var term = search.ToLowerInvariant();
            rows = rows.Where(x => x.Report.Id == key || x.Report.JobId == key ||
                x.TechnicianName.ToLower().Contains(term) || x.FarmName.ToLower().Contains(term));
        }
        var total = await rows.CountAsync(ct);
        var pageRows = await rows.OrderByDescending(x => x.Report.SubmittedAt).ThenByDescending(x => x.Report.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new { x.Report.EntriesJson, Summary = new StockPreparationSummary(x.Report.Id, x.Report.JobId, x.TechnicianName, x.FarmName,
                x.Report.Status == InstallationStockReportStatus.QuantityPending || x.Report.Status == InstallationStockReportStatus.QuantityApproved ||
                x.Report.Status == InstallationStockReportStatus.QuantityReturned
                    ? x.Report.Hold.CropConversionId != null ? x.Report.Hold.Lines.Sum(line => line.Quantity) : x.Report.Hold.Proposal.Lines.Sum(line => line.Quantity)
                    : x.Report.Serials.Count(s => s.ProposalLineId != null || s.RentalSupplementLineId != null || s.CropConversionLineNo != null),
                (SpareQuantities.Where(s => s.ReportId == x.Report.Id).Sum(s => (int?)s.Quantity) ?? 0) +
                x.Report.Serials.Count(s => s.ProposalLineId == null && s.RentalSupplementLineId == null && s.CropConversionLineNo == null),
                x.Report.SubmittedAt, x.Report.Status.ToString()) }).ToArrayAsync(ct);
        var items = pageRows.Select(x => ReadAllocation(x.EntriesJson) is { } allocation
            ? x.Summary with { MainCount = allocation.Scope.Sum(l => l.Quantity), SpareCount = allocation.Spares.Sum(l => l.Quantity) }
            : x.Summary).ToArray();
        return new(items, total, query.Page, query.PageSize);
    }

    public async Task<StockPreparationView> AdminViewAsync(int reportId, int actor, CancellationToken ct)
    {
        await RequireRoleAsync(actor, RoleNames.FarmAdministrator, ct);
        var job = await Reports.AsNoTracking().Where(x => x.Id == reportId && x.SubmittedAt != null)
            .Select(x => x.Job).SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy yêu cầu xuất kho.");
        return await ViewAsync(await PreparationAsync(job, ct, reportId), null, reportId, ct);
    }

    public async Task ReviewAsync(int reportId, int actor, ReviewStockPreparation request, DateTimeOffset now, CancellationToken ct)
    {
        var reason = request.Reason?.Trim();
        if (request.ExpectedVersion <= 0 || reason?.Length > 1000 || (!request.Approve && string.IsNullOrWhiteSpace(reason)))
            throw new ValidationException("Cần phiên bản hợp lệ và lý do chỉnh sửa tối đa 1.000 ký tự.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockActorAsync(actor, ct);
        await RequireRoleAsync(actor, RoleNames.FarmAdministrator, ct);
        var jobId = await Reports.Where(x => x.Id == reportId).Select(x => (int?)x.JobId).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy yêu cầu xuất kho.");
        var job = await LockJobAsync(jobId, ct);
        var report = await Reports.Include(x => x.Serials)
            .Where(x => x.JobId == jobId).OrderByDescending(x => x.Version).FirstAsync(ct);
        if (report.Id != reportId || report.Version != request.ExpectedVersion)
            throw new ConflictException("Báo cáo đã có phiên bản mới. Hãy tải lại.");
        if (request.CancelAllocation)
        {
            if (request.Approve || request.ResolveDiscrepancy || job.Revision != request.ExpectedJobRevision ||
                report.Status != InstallationStockReportStatus.Allocated)
                throw new ConflictException("Chỉ hủy cấp phát chưa nhận, không có sự cố đang chờ.");
            await DiscardBeforePickupAsync(db, job.Id, now, ct);
            report.ReviewReason = reason;
            job.Revision++;
            Log(job, actor, InstallationJobAction.STOCK_RETURNED, reason!, now);
            Notify(job.TechnicianId, "Đã hủy cấp phát trước khi nhận", $"Nhiệm vụ #{job.Id} · {reason}", now);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return;
        }
        if (request.ResolveDiscrepancy != (report.Status == InstallationStockReportStatus.PickupBlocked))
            throw new ConflictException("Hãy tải lại để kiểm tra sự cố tại kho.");
        if (report.Status == InstallationStockReportStatus.PickupBlocked)
        {
            await ResolveAsync(job, report, actor, request, now, ct);
            await transaction.CommitAsync(ct);
            return;
        }
        if (report.Status == InstallationStockReportStatus.Allocated && request.Approve) return;
        if (report.Status == InstallationStockReportStatus.AllocationPending)
        {
            await DecideAsync(job, report, actor, request, now, ct);
            await transaction.CommitAsync(ct);
            return;
        }
        if (request.Approve && report.Status == InstallationStockReportStatus.QuantityApproved) return;
        if (request.Approve && report.Status == InstallationStockReportStatus.Approved) return;
        if (request.ExpectedJobRevision.HasValue && request.ExpectedJobRevision != job.Revision)
            throw new ConflictException("Nhiệm vụ đã thay đổi. Hãy tải lại trước khi duyệt.");
        if (report.Status == InstallationStockReportStatus.QuantityPending)
        {
            EnsureEditable(job);
            var quantitiesPlan = await PreparationAsync(job, ct);
            if (!RequiresQuantityApproval(quantitiesPlan) || !QuantityFlowEnabled(quantitiesPlan) ||
                report.HoldId != quantitiesPlan.Hold.Id || report.TripId != quantitiesPlan.SupplementTripId || !quantitiesPlan.Covers(report.TechnicianId))
                throw new ConflictException("Nhiệm vụ hoặc lượt giữ kho đã thay đổi.");
            if (request.Approve)
            {
                await LockTypesAsync(quantitiesPlan, ct);
                var spares = await SpareQuantities.Where(x => x.ReportId == report.Id).ToArrayAsync(ct);
                if (quantitiesPlan.HasApprovedScope) await ReserveSupplementQuantitiesAsync(quantitiesPlan, spares, now, ct);
                else if (quantitiesPlan.IsInitialQuantityFlow)
                    await ValidateSpareAvailabilityAsync(quantitiesPlan,
                        spares.Select(x => new StockSpareQuantity(x.TypeId, x.Quantity)).ToArray(), ct);
                else
                {
                    var ids = spares.Select(x => x.TypeId).ToArray();
                    var availability = await RentalStock.Balances(db).Where(x => ids.Contains(x.TypeId))
                        .ToDictionaryAsync(x => x.TypeId, x => x.Available, ct);
                    if (spares.Any(x => availability.GetValueOrDefault(x.TypeId) < x.Quantity))
                        throw new ConflictException("Tồn kho khả dụng không đủ cho thiết bị dự phòng.");
                }
            }
            report.Status = request.Approve ? InstallationStockReportStatus.QuantityApproved : InstallationStockReportStatus.QuantityReturned;
            report.ReviewedById = actor;
            report.ReviewedAt = now;
            report.ReviewReason = reason;
            job.Revision++;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return;
        }
        if (report.Status != InstallationStockReportStatus.Pending || job.Status != InstallationJobStatus.STOCK_REVIEW)
            throw new ConflictException("Báo cáo không còn chờ duyệt.");
        var plan = await PreparationAsync(job, ct);
        await LockTypesAsync(plan, ct);
        if (RequiresQuantityApproval(plan) && !QuantityFlowEnabled(plan))
            throw new ConflictException("Chưa mở xuất kho thiết bị Farm ngoài kiểm thử cô lập.");
        if (request.Approve)
        {
            if (report.TripId != plan.SupplementTripId || !plan.Covers(report.TechnicianId) || !await HasRoleAsync(job.TechnicianId, RoleNames.Technician, ct))
                throw new ConflictException("Chuyến hoặc quyền của kỹ thuật viên đã thay đổi.");
            if (plan.IsInitialQuantityFlow && await HasUnfinishedTripAsync(job, ct))
                throw new ConflictException("Cần hoàn tất chuyến lắp đặt trước khi nhận thiết bị.");
            var entries = Entries(report);
            ValidateLayout(plan, entries, true);
            var quantity = RequiresQuantityApproval(plan) ? await ApprovedQuantities(plan).SingleOrDefaultAsync(ct) : null;
            if (RequiresQuantityApproval(plan) && quantity?.HoldId != plan.Hold.Id)
                throw new ConflictException("Phê duyệt số lượng không còn khớp lượt giữ kho.");
            VerifyHeldScope(plan, quantity);
            var reserved = quantity is null ? null : await SpareQuantities.Where(x => x.ReportId == quantity.Id).ToArrayAsync(ct);
            if (reserved is not null && !reserved.Select(x => (x.TypeId, x.Quantity)).ToHashSet()
                .SetEquals(entries.Where(x => x.ProposalLineId == null).Select(x => (x.TypeId, x.Serials.Length))))
                throw new ConflictException("Số lượng serial dự phòng phải đúng yêu cầu đã duyệt.");
            var devices = await ValidateDevicesAsync(plan, entries, report.Id, ct, reserved);
            var requested = devices.Select(x => (x.Device.Id, x.LineId)).ToHashSet();
            var locked = report.Serials.Where(x => x.ReleasedAt == null).Select(x => (x.InventoryDeviceId, x.LineKey)).ToHashSet();
            if (plan.Hold.Id != report.HoldId || !requested.SetEquals(locked))
                throw new ConflictException("Khóa serial hoặc lượt giữ kho của báo cáo đã thay đổi.");
            await IssueAsync(plan, report, devices, actor, now, ct);
        }
        else
        {
            foreach (var serial in report.Serials) serial.ReleasedAt = now;
            report.Status = InstallationStockReportStatus.Returned;
            job.Status = InstallationJobStatus.ACCEPTED;
        }
        report.ReviewReason = reason;
        report.ReviewedById = actor;
        report.ReviewedAt = now;
        job.Revision++;
        Log(job, actor, request.Approve ? InstallationJobAction.STOCK_ISSUED : InstallationJobAction.STOCK_RETURNED,
            request.Approve ? "Đã duyệt xuất kho. Nhiệm vụ sẵn sàng di chuyển." : reason!, now);
        Notify(job.TechnicianId, request.Approve ? "Đã duyệt xuất kho" : "Cần chỉnh sửa báo cáo xuất kho",
            $"Nhiệm vụ lắp đặt #{job.Id}: {(request.Approve ? "Thiết bị đã được xuất kho. Nhiệm vụ sẵn sàng di chuyển." : reason)}", now);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task IssueAsync(Preparation plan, InstallationStockReport report,
        List<(int? LineId, InventoryDevice Device)> devices, int actor, DateTimeOffset now, CancellationToken ct)
    {
        var job = plan.Job;
        var jobId = job.Id;
        if (report.TripId is not null)
        {
            var shortages = await SupplementFaults(jobId).OrderBy(x => x.Id).ToArrayAsync(ct);
            foreach (var group in report.Serials.Where(x => x.ReleasedAt == null && x.LineKey.HasValue).GroupBy(x => x.LineKey))
            {
                var faults = shortages.Where(x => x.LineKey == group.Key).ToArray();
                var stock = group.OrderBy(x => x.Id).ToArray();
                if (!plan.HasApprovedScope && faults.Length != stock.Length)
                    throw new ConflictException("Số lượng thiết bị bổ sung đã thay đổi.");
                for (var i = 0; i < Math.Min(faults.Length, stock.Length); i++)
                    faults[i].ReplacementStockSerialId = stock[i].Id;
            }
        }
        foreach (var (_, device) in devices)
        {
            db.Add(new StockMovement { Device = device, InstallationStockReportId = report.Id, ActorId = actor, CreatedAt = now,
                PreviousStatus = device.Status, Status = InventoryDeviceStatus.Issued, Reason = $"Xuất kho cho nhiệm vụ lắp đặt #{job.Id}." });
            device.Status = InventoryDeviceStatus.Issued;
        }
        report.Status = InstallationStockReportStatus.Approved;
        job.Status = InstallationJobStatus.READY_TO_TRAVEL;
    }

    private IQueryable<InstallationDeviceFault> SupplementFaults(int jobId) => db.Set<InstallationDeviceFault>()
        .Where(x => x.ReplacementStockSerialId == null && x.SupplementReservedAt != null &&
            db.Set<InstallationTrip>().Any(t => t.Id == x.TripId && t.JobId == jobId));

    private async Task ReserveSupplementQuantitiesAsync(Preparation plan, InstallationStockSpareQuantity[] spares,
        DateTimeOffset now, CancellationToken ct)
    {
        var holds = await db.Set<RentalStockHoldLine>().Where(x => x.HoldId == plan.Hold.Id)
            .ToDictionaryAsync(x => x.InventoryDeviceTypeId, ct);
        var stock = Serials.Where(x => x.Report.HoldId == plan.Hold.Id && x.ProposalLineId != null);
        var faults = await db.Set<InstallationDeviceFault>().Where(x => x.ReplacementStockSerialId == null &&
            stock.Any(s => s.Id == x.StockSerialId)).OrderBy(x => x.Id).ToArrayAsync(ct);
        var active = await stock.Where(x => x.ReleasedAt == null && x.FieldUnavailableAt == null &&
                !db.Set<InstallationDeviceFault>().Any(f => f.StockSerialId == x.Id))
            .GroupBy(x => x.Device.ProductId).Select(x => new { Type = x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Type, x => x.Count, ct);
        var faultIds = faults.Select(x => x.StockSerialId).ToArray();
        var faultTypes = await stock.Where(x => faultIds.Contains(x.Id))
            .Select(x => new { x.Id, TypeId = x.Device.ProductId })
            .ToDictionaryAsync(x => x.Id, x => x.TypeId, ct);
        var balances = await RentalStock.Balances(db).ToDictionaryAsync(x => x.TypeId, x => x.Available, ct);
        foreach (var lines in plan.Requirements.GroupBy(x => x.TypeId))
        {
            var type = lines.Key;
            var main = lines.Sum(x => x.Quantity);
            var line = lines.First();
            var spare = spares.SingleOrDefault(x => x.TypeId == type)?.Quantity ?? 0;
            var matchingFaults = faults.Where(f => faultTypes[f.StockSerialId] == type &&
                    lines.Any(x => x.LineId == f.LineKey)).GroupBy(f => f.LineKey)
                .SelectMany(g => g.Take(lines.Single(x => x.LineId == g.Key).Quantity)).ToArray();
            var newlyReservedFaults = matchingFaults.Count(f => f.SupplementReservedAt == null);
            var untouchedFaults = faults.Count(f => faultTypes[f.StockSerialId] == type &&
                f.SupplementReservedAt == null && !matchingFaults.Contains(f));
            var hold = holds[type];
            var extra = Math.Max(0, main + active.GetValueOrDefault(type) + untouchedFaults - hold.Quantity);
            var requiredFree = Math.Max(extra + newlyReservedFaults + spare, 0);
            var free = balances.GetValueOrDefault(type);
            if (requiredFree > free) throw RentalStock.Shortage(line.Name, line.Sku, requiredFree, free);
            hold.Quantity += extra;
            foreach (var f in matchingFaults)
            {
                f.SupplementRequestedAt ??= now;
                f.SupplementReservedAt ??= now;
            }
        }
    }

    private async Task<Preparation> PreparationAsync(InstallationJob job, CancellationToken ct, int? reportId = null)
    {
        var installation = await db.InstallationRequests.AsNoTracking().Include(x => x.Farm)
            .Include(x => x.Proposal).ThenInclude(x => x.Lines)
            .SingleAsync(x => x.Id == job.InstallationRequestId, ct);
        var expansion = await ZoneExpansionRepository.ForProposalAsync(db, installation.ProposalId, ct);
        if (expansion is not null)
        {
            if (db.Database.CurrentTransaction is not null)
                expansion = await ZoneExpansionRepository.LockAsync(db, expansion.Id, ct);
            await ZoneExpansionRepository.RequireInstallationAsync(db, expansion, DateTimeOffset.UtcNow, ct);
        }
        RentalStockHold hold;
        StockPreparationRequirement[] requirements;
        var snapshotMatches = true;
        var isCropConversion = installation.CropConversionEstimateId.HasValue;
        if (isCropConversion)
        {
            var work = await CropConversionInstallation.LoadAsync(db, installation, ct);
            if (!reportId.HasValue || db.Database.CurrentTransaction is not null)
                CropConversionInstallation.RequireReady(work, clock.GetUtcNow());
            hold = work.Estimate.Hold ?? throw new ConflictException("Thiếu lượt giữ kho của chuyển đổi.");
            var zoneName = await db.Zones.Where(x => x.Id == work.Conversion.ZoneId)
                .Select(x => x.Name).SingleAsync(ct);
            requirements = work.NewEquipment.Select(line => new StockPreparationRequirement(line.Key, work.Conversion.ZoneId,
                zoneName, line.Item.NewDevice!.TypeId, line.Item.NewDevice.Name, line.Item.NewDevice.Sku, line.Item.Quantity)).ToArray();
        }
        else if (installation.RentalSupplementId is int supplement)
        {
            var (row, quote) = await RentalSupplementInstallation.ReadyAsync(db, supplement, DateTimeOffset.UtcNow, ct, preparing: true);
            hold = await db.Set<RentalStockHold>().AsNoTracking().Include(x => x.Lines).SingleAsync(x => x.Id == quote.HoldId, ct);
            var zoneName = await db.Zones.Where(x => x.Id == row.RentalZone.ZoneId).Select(x => x.Name).SingleAsync(ct);
            requirements = RentalSupplementRepository.ReadQuote(quote).Lines.Select(x => new StockPreparationRequirement(
                -row.Lines.Single(line => line.ProductId == x.ProductId).Id, row.RentalZone.ZoneId, zoneName,
                x.TypeId, x.Title, x.Sku, x.Quantity)).ToArray();
        }
        else
        {
        var proposal = installation.Proposal;
        if (installation.SurveyZoneLinksJson is null || proposal.ApprovedRentalZonesJson is null)
            throw new ConflictException("Nhiệm vụ không có phương án thuê theo Zone để chuẩn bị.");
        hold = await db.Set<RentalStockHold>().AsNoTracking().Include(x => x.Lines)
            .SingleOrDefaultAsync(x => x.DeviceProposalId == proposal.Id && x.Status == RentalStockHoldStatus.Confirmed, ct)
            ?? throw new ConflictException("Phương án chưa có lượt giữ kho đã xác nhận.");
        var zones = JsonSerializer.Deserialize<ApprovedRentalZone[]>(proposal.ApprovedRentalZonesJson, Json) ?? [];
        var farm = proposal.ApprovedRentalFarmJson is { } farmJson
            ? JsonSerializer.Deserialize<ApprovedRentalFarm>(farmJson, Json) : null;
        requirements = proposal.Lines.OrderBy(x => x.SurveyZoneId).ThenBy(x => x.Id).Select(line =>
        {
            var zone = zones.SingleOrDefault(x => x.SurveyZoneId == line.SurveyZoneId);
            var shared = line.EquipmentScope == "FARM";
            var snapshot = (shared ? farm?.Devices : zone?.Devices)?
                .FirstOrDefault(x => x.Snapshot.PublicContentId == line.PublicContentId)?.Snapshot;
            if (snapshot?.InventoryDeviceTypeId is not > 0 || line.Quantity <= 0 ||
                (shared ? snapshot.DeploymentRole is not ("UAV" or "UAV_GATEWAY") : zone is null))
                throw new ConflictException("Phương án đã duyệt thiếu thông tin SKU hoặc phạm vi thiết bị.");
            snapshotMatches &= snapshot.Quantity == line.Quantity;
            return new StockPreparationRequirement(line.Id, line.SurveyZoneId, shared ? "Dùng chung cấp Farm" : zone!.Name,
                snapshot.InventoryDeviceTypeId.Value, snapshot.ProductName ?? line.ProductName ?? line.DeviceType,
                snapshot.Sku, line.Quantity, line.EquipmentScope);
        }).ToArray();
        }
        if (!isCropConversion && requirements.Length == 0 || requirements.GroupBy(x => x.TypeId).Any(group =>
            hold.Lines.Where(x => x.InventoryDeviceTypeId == group.Key).Sum(x => x.Quantity) < group.Sum(x => x.Quantity)))
            throw new ConflictException("Số lượng giữ kho không đủ cho phương án lắp đặt.");
        var history = reportId.HasValue ? await Reports.AsNoTracking().SingleAsync(x => x.Id == reportId, ct) : null;
        var supplementTripId = history is not null ? history.TripId :
            await db.Set<InstallationTrip>().Where(x => x.JobId == job.Id && x.Number > 1 && x.DepartedAt == null && x.ReturnedAt == null)
                .Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);
        var source = supplementTripId.HasValue ? await db.Set<InstallationTrip>()
            .Where(x => x.Id == supplementTripId).Select(x => x.SupplementSourceReportId).SingleAsync(ct) : null;
        if (source is int sourceId)
        {
            var snapshot = await db.InstallationReports.Where(x => x.Id == sourceId && x.JobId == job.Id && x.Approved == true)
                .Select(x => x.FieldSnapshotJson).SingleAsync(ct);
            var shortages = JsonSerializer.Deserialize<InstallationFieldRepository.ReportSnapshot>(snapshot!, Json)!.Shortages!;
            var missing = shortages.Where(x => x.Missing > 0).ToDictionary(x => x.LineId);
            requirements = requirements.Where(x => missing.ContainsKey(x.LineId))
                .Select(x => x with { Quantity = missing[x.LineId].Missing }).ToArray();
        }
        else if (supplementTripId.HasValue)
        {
            if (history is null && job.Status == InstallationJobStatus.READY_TO_TRAVEL)
                history = await Reports.AsNoTracking().Where(x => x.JobId == job.Id && x.TripId == supplementTripId &&
                    x.Status == InstallationStockReportStatus.Approved).OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
            var counts = history is not null
                ? Entries(history).Where(x => x.ProposalLineId != null).ToDictionary(x => x.ProposalLineId!.Value, x => x.Serials.Length)
                : await SupplementFaults(job.Id).GroupBy(x => x.ProposalLineId ?? -(x.RentalSupplementLineId ?? x.CropConversionLineNo!.Value)).ToDictionaryAsync(x => x.Key, x => x.Count(), ct);
            requirements = requirements.Where(x => counts.ContainsKey(x.LineId)).Select(x => x with { Quantity = counts[x.LineId] }).ToArray();
        }
        var initialQuantityFlow = false;
        if (!isCropConversion && installation.RentalSupplementId is null && expansion is null && supplementTripId is null &&
            installation.Status == InstallationRequestStatus.APPROVED &&
            job.TripPlanJson is { } tripJson &&
            JsonSerializer.Deserialize<InstallationTripPlan>(tripJson, Json) is { EarliestDepartureAt: var opensAt } &&
            opensAt != default)
        {
            // Preserve the workflow for jobs that already started with a serial report.
            var firstStatus = await Reports.Where(x => x.JobId == job.Id && x.TripId == null)
                .OrderBy(x => x.Version).Select(x => (InstallationStockReportStatus?)x.Status).FirstOrDefaultAsync(ct);
            initialQuantityFlow = firstStatus is null or InstallationStockReportStatus.QuantityPending
                or InstallationStockReportStatus.QuantityApproved or InstallationStockReportStatus.QuantityReturned
                or InstallationStockReportStatus.AllocationPending or InstallationStockReportStatus.Allocated
                or InstallationStockReportStatus.AllocationRejected or InstallationStockReportStatus.PickupBlocked or InstallationStockReportStatus.Discarded
                or InstallationStockReportStatus.Approved;
        }
        var previousAppointments = await Mf01Journal.Events(db, "installation", job.Id)
            .Where(e => e.TripId == supplementTripId && (e.Action == "AGREED" ||
                e.Action == "REASSIGNED" && e.PreviousAt != e.AppointmentAt))
            .Select(e => e.PreviousAt).ToArrayAsync(ct);
        var previousTechnicians = await Mf01Journal.Events(db, "installation", job.Id)
            .Where(e => e.TripId == supplementTripId && e.Action == "REASSIGNED" && e.PreviousEmployeeId != null)
            .Select(e => e.PreviousEmployeeId!.Value).Distinct().ToArrayAsync(ct);
        return new(job, hold, installation.Farm.Name, requirements, supplementTripId, isCropConversion, source.HasValue,
            initialQuantityFlow, snapshotMatches, previousAppointments, previousTechnicians);
    }

    private static void ValidateLayout(Preparation plan, StockPreparationEntry[] entries, bool submit)
    {
        if (plan.SupplementTripId.HasValue && !plan.HasApprovedScope && (plan.Requirements.Length == 0 || entries.Any(x => x.ProposalLineId is null)))
            throw new ValidationException("Chuyến bổ sung chỉ cấp serial cho số lượng còn thiếu.");
        if (entries.Where(x => x.ProposalLineId.HasValue).Select(x => x.ProposalLineId).Distinct().Count() != entries.Count(x => x.ProposalLineId.HasValue) ||
            entries.Where(x => !x.ProposalLineId.HasValue).Select(x => x.TypeId).Distinct().Count() != entries.Count(x => !x.ProposalLineId.HasValue))
            throw new ValidationException("Mỗi dòng phương án và mỗi loại dự phòng chỉ được nhập một lần.");
        foreach (var entry in entries)
        {
            var line = RequireType(plan, entry.ProposalLineId, entry.TypeId);
            if (line is not null && entry.Serials.Length > line.Quantity)
                throw new ValidationException($"Số serial vượt số lượng yêu cầu của {line.Name}.");
            if (submit && (entry.Serials.Length == 0 || entry.Serials.Any(string.IsNullOrWhiteSpace)))
                throw new ValidationException("Hãy nhập đủ serial cho từng loại thiết bị.");
            if (submit && line is null && !RequiresQuantityApproval(plan) && string.IsNullOrWhiteSpace(entry.Reason))
                throw new ValidationException("Hãy nhập lý do cho thiết bị dự phòng chưa qua bước duyệt số lượng.");
        }
        if (submit && plan.Requirements.Any(line => !entries.Any(x => x.ProposalLineId == line.LineId && x.Serials.Length == line.Quantity)))
            throw new ValidationException("Chưa nhập đủ serial thiết bị chính.");
    }

    private static StockPreparationRequirement? RequireType(Preparation plan, int? lineId, int typeId)
    {
        var line = plan.Requirements.FirstOrDefault(x => x.TypeId == typeId && (!lineId.HasValue || x.LineId == lineId));
        if (line is null) throw new ValidationException("Loại thiết bị không thuộc dòng phương án đã duyệt.");
        return lineId.HasValue ? line : null;
    }

    private async Task LockTypesAsync(Preparation plan, CancellationToken ct)
    {
        var ids = plan.Requirements.Select(x => x.TypeId).Distinct().ToArray();
        var types = await RentalStock.LockTypesAsync(db, ids, ct);
        if (types.Count != ids.Length || types.Any(x => !x.Active))
            throw new ConflictException("Một loại thiết bị không còn sử dụng được.");
    }

    private async Task<List<(int? LineId, InventoryDevice Device)>> ValidateDevicesAsync(Preparation plan,
        StockPreparationEntry[] entries, int? reportId, CancellationToken ct, InstallationStockSpareQuantity[]? reservations = null)
    {
        var codes = entries.SelectMany(x => x.Serials).ToArray();
        if (codes.Distinct(StringComparer.Ordinal).Count() != codes.Length)
            throw new ValidationException("Serial bị trùng trong báo cáo.");
        var devices = await db.Set<InventoryDevice>().Where(x => codes.Contains(x.DeviceCode)).ToDictionaryAsync(x => x.DeviceCode, ct);
        var ids = devices.Values.Select(x => x.Id).ToArray();
        var unavailable = (await RentalStock.ClaimedDeviceIds(db, installationReportId: reportId)
            .Where(id => ids.Contains(id)).ToArrayAsync(ct)).ToHashSet();
        var spares = entries.Where(x => x.ProposalLineId == null).ToArray();
        if (spares.Length > 0)
        {
            var types = spares.Select(x => x.TypeId).ToArray();
            var available = await RentalStock.Balances(db).Where(x => types.Contains(x.TypeId))
                .ToDictionaryAsync(x => x.TypeId, x => x.Available, ct);
            var ownSpareLocks = reportId.HasValue
                ? await Serials.Where(x => x.ReportId == reportId && x.ReleasedAt == null && x.ProposalLineId == null && x.RentalSupplementLineId == null && x.CropConversionLineNo == null &&
                    x.Device.Status == InventoryDeviceStatus.Available).GroupBy(x => x.Device.ProductId)
                    .ToDictionaryAsync(x => x.Key, x => x.Count(), ct) : [];
            foreach (var spare in spares)
                if (spare.Serials.Length > available[spare.TypeId] + ownSpareLocks.GetValueOrDefault(spare.TypeId)
                    + (reservations?.SingleOrDefault(x => x.TypeId == spare.TypeId)?.Quantity ?? 0))
                    throw new ConflictException($"Tồn tự do không đủ cho loại dự phòng {plan.Requirements.First(x => x.TypeId == spare.TypeId).Name}.");
        }
        var result = new List<(int?, InventoryDevice)>(codes.Length);
        foreach (var entry in entries)
        foreach (var code in entry.Serials)
        {
            devices.TryGetValue(code, out var device);
            var error = DeviceError(device, entry.TypeId);
            if (error is not null) throw new ConflictException($"Sê-ri {code}: {error}");
            if (unavailable.Contains(device!.Id)) throw new ConflictException($"Serial {code} đã được giữ cho nhiệm vụ khác.");
            result.Add((entry.ProposalLineId, device));
        }
        return result;
    }

    private async Task<string?> DeviceErrorAsync(InventoryDevice? device, int typeId, int? reportId, CancellationToken ct)
    {
        var error = DeviceError(device, typeId);
        if (error is not null) return error;
        return await RentalStock.ClaimedDeviceIds(db, installationReportId: reportId).ContainsAsync(device!.Id, ct)
            ? "Serial đã được khóa hoặc cấp phát." : null;
    }

    private static string? DeviceError(InventoryDevice? device, int typeId) => device switch
    {
        null => "Không tìm thấy serial trong kho.",
        { ProductId: var id } when id != typeId => "Serial không thuộc đúng SKU yêu cầu.",
        { Status: not InventoryDeviceStatus.Available } => "Thiết bị đã xuất kho, bị hỏng hoặc ngừng sử dụng.",
        _ => null
    };

    private async Task<StockPreparationView> ViewAsync(Preparation plan, int? technician, int? reportId, CancellationToken ct)
    {
        var job = plan.Job;
        var types = plan.Requirements.Select(x => x.TypeId).Distinct().ToArray();
        var catalog = await (from type in db.Set<InventoryDeviceType>().AsNoTracking()
                             join balance in RentalStock.Balances(db) on type.Id equals balance.TypeId
                             where types.Contains(type.Id)
                             orderby type.Title
                             select new StockPreparationType(type.Id, type.Title, type.Sku, type.ImageType != null,
                                 type.Active ? balance.Available : 0)).ToArrayAsync(ct);
        var reports = await (from report in Reports.AsNoTracking()
                             where report.JobId == job.Id && (report.SubmittedAt != null ||
                                 (report.Status == InstallationStockReportStatus.Draft && report.TechnicianId == technician))
                             join admin in db.Users.AsNoTracking() on report.ReviewedById equals (int?)admin.Id into admins
                             from admin in admins.DefaultIfEmpty()
                             orderby report.Version descending
                             select new { Report = report, ReviewedBy = admin == null ? null : admin.FullName }).ToArrayAsync(ct);
        static string? Reviewer(InstallationStockReport report, string? name) =>
            FromHold(report) ? $"Hệ thống · lượt giữ #{report.HoldId}" : name;
        var row = reportId.HasValue ? reports.FirstOrDefault(x => x.Report.Id == reportId) :
            reports.FirstOrDefault(x => !plan.HasApprovedScope || x.Report.TripId == plan.SupplementTripId);
        var technicianId = row?.Report.TechnicianId ?? job.TechnicianId;
        var name = await db.Users.Where(x => x.Id == technicianId).Select(x => x.FullName).SingleAsync(ct);
        var quantityReport = reports.FirstOrDefault(x => x.Report.TripId == plan.SupplementTripId &&
            x.Report.Status == InstallationStockReportStatus.QuantityApproved)?.Report;
        var allocation = ReadAllocation(row?.Report);
        var spareSourceId = row?.Report.Status is InstallationStockReportStatus.QuantityPending or InstallationStockReportStatus.QuantityReturned
            ? row!.Report.Id : quantityReport?.Id;
        var spareQuantities = spareSourceId is int quantityId ? await SpareQuantities.AsNoTracking()
            .Where(x => x.ReportId == quantityId).Select(x => new StockSpareQuantity(x.TypeId, x.Quantity, x.Reason)).ToArrayAsync(ct) : null;
        var current = row is null ? null : new StockPreparationReport(row.Report.Id, row.Report.Version, row.Report.Status.ToString(),
            row.Report.Note, Entries(row.Report), row.Report.SubmittedAt, row.Report.ReviewedAt, Reviewer(row.Report, row.ReviewedBy), row.Report.ReviewReason, allocation?.Spares ?? spareQuantities);
        var history = reports.Where(x => x.Report.SubmittedAt != null).Select(x => new StockPreparationHistory(x.Report.Id, x.Report.Version,
            x.Report.Status.ToString(), x.Report.SubmittedAt, x.Report.ReviewedAt, Reviewer(x.Report, x.ReviewedBy), x.Report.ReviewReason)).ToArray();
        var latest = technician.HasValue
            ? await Reports.AsNoTracking().Where(x => x.JobId == job.Id)
                .OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct)
            : null;
        var blocked = technician.HasValue ? QuantityRequestBlockedReason(plan, latest) : null;
        var automatic = allocation != null || Automatic(plan, row?.Report);
        if (automatic && (row is null || row.Report.Status != InstallationStockReportStatus.Approved))
            catalog = await AllocationCatalogAsync(plan, catalog, row?.Report, ct);
        var reportsInitialPickup = !automatic && technician.HasValue && plan.IsInitialQuantityFlow;
        var pickupBlocked = reportsInitialPickup
            ? await InitialPickupBlockedAsync(plan, quantityReport?.HoldId == plan.Hold.Id, ct)
            : null;
        if (automatic && technician.HasValue && allocation?.ReceivedAt == null)
        {
            reportsInitialPickup = true;
            pickupBlocked = row?.Report.Status == InstallationStockReportStatus.Allocated
                ? await PickupBlockedAsync(plan, allocation!, ct)
                : "Chờ duyệt cấp phát thiết bị.";
        }
        return new(job.Id, job.Revision, job.Status.CurrentStatus().ToString(), plan.FarmName, name, plan.Requirements, catalog, current,
            history, plan.SupplementTripId.HasValue, automatic ? job.TripStartAt : SerialEntryOpensAt(plan) ?? await TestedSupplementOpensAtAsync(plan, ct),
            RequiresQuantityApproval(plan), clock.GetUtcNow(), technician.HasValue && blocked is null, blocked,
            reportsInitialPickup ? pickupBlocked is null : null, pickupBlocked,
            technician.HasValue && blocked is null && latest is null && MatchesConfirmedScope(plan),
            automatic ? plan.Hold.Id : FromHold(quantityReport) ? quantityReport!.HoldId : null,
            automatic, allocation?.ReceivedAt, allocation?.Issue);
    }

    private async Task<InstallationJob> TechnicianJobAsync(int id, int actor, bool write, CancellationToken ct, bool viewHistory = false)
    {
        if (write) await LockActorAsync(actor, ct);
        await RequireRoleAsync(actor, RoleNames.Technician, ct);
        var job = write ? await LockJobAsync(id, ct) : await db.InstallationJobs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy nhiệm vụ lắp đặt.");
        if (job.TechnicianId != actor) throw AccessDeniedException.OutsideScope();
        if (job.Status is InstallationJobStatus.PENDING_ACCEPTANCE or InstallationJobStatus.DECLINED or InstallationJobStatus.ACCEPTANCE_EXPIRED)
            throw new ConflictException("Cần tiếp nhận nhiệm vụ trước khi thao tác thiết bị.");
        if (viewHistory && await Reports.AnyAsync(report => report.JobId == id && report.SubmittedAt != null, ct))
            return job;
        if (job.Status.CurrentStatus() is not (InstallationJobStatus.ACCEPTED or InstallationJobStatus.STOCK_REVIEW or InstallationJobStatus.READY_TO_TRAVEL))
            throw new ConflictException("Cần tiếp nhận nhiệm vụ trước khi chuẩn bị thiết bị.");
        return job;
    }

    private static void EnsureEditable(InstallationJob job)
    {
        if (job.Status != InstallationJobStatus.ACCEPTED)
            throw new ConflictException("Báo cáo chờ duyệt hoặc đã xuất kho, không thể chỉnh sửa.");
    }

    private async Task RequireRoleAsync(int id, string role, CancellationToken ct)
    {
        if (!await HasRoleAsync(id, role, ct)) throw AccessDeniedException.OutsideScope();
    }

    private Task<bool> HasRoleAsync(int id, string role, CancellationToken ct) => db.Users.AnyAsync(
        x => x.Id == id && x.IsActive && x.UserRoles.Any(r => r.Role.Name == role), ct);

    private Task LockActorAsync(int id, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM users WHERE id = {id} FOR UPDATE", ct);

    private async Task<InstallationJob> LockJobAsync(int id, CancellationToken ct)
    {
        await CropConversionInstallation.LockForJobAsync(db, id, ct);
        return await db.InstallationJobs.FromSqlInterpolated($"SELECT * FROM installation_jobs WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy nhiệm vụ lắp đặt.");
    }

    private static StockPreparationEntry[] Entries(InstallationStockReport report) =>
        ReadAllocation(report)?.Entries ?? (FromHold(report) ? [] : JsonSerializer.Deserialize<StockPreparationEntry[]>(report.EntriesJson, Json) ?? []);

    private void Notify(int userId, string subject, string message, DateTimeOffset now) => db.Notifications.Add(new()
    {
        UserId = userId, Subject = subject, Message = message, Channel = NotificationChannel.WEB, Status = NotificationStatus.UNREAD, CreatedAt = now
    });

    private static void Log(InstallationJob job, int actor, InstallationJobAction action, string note, DateTimeOffset now) =>
        job.History.Add(new() { UserId = actor, TechnicianId = job.TechnicianId, ScheduledAt = job.ScheduledAt,
            ScheduledEndAt = job.ScheduledEndAt, Action = action, Note = note, CreatedAt = now });
}
