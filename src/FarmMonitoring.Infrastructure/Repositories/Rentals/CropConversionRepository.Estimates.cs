using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class CropConversionRepository
{
    private static JsonSerializerOptions Json => ElectronicRentalFlow.Json;
    private const string EstimateConsent = "Tôi đồng ý với phương án thiết bị và báo giá dự kiến. Số tiền chính thức được xác định sau khi nghiệm thu.";

    private Task<bool> IsAssignedEngineerAsync(int actor, int id, CancellationToken ct) =>
        db.Set<CropConversion>().AnyAsync(x => x.Id == id && x.Consultation.EngineerId == actor &&
            db.UserRoles.Any(r => r.UserId == actor && r.User.IsActive && r.Role.Name == RoleNames.FarmEngineer), ct);

    private Task<bool> OwnerCanAccessAsync(int actor, int id, CancellationToken ct) =>
        db.Set<CropConversion>().AnyAsync(x => x.Id == id && x.OwnerId == actor &&
            FarmAccessQuery.AssignedFarmIds(db, actor).Contains(x.Consultation.FarmId!.Value) &&
            db.UserRoles.Any(r => r.UserId == actor && r.User.IsActive && r.Role.Name == RoleNames.FarmOwner), ct);

    private Task<CropConversion> LockAsync(int id, CancellationToken ct) => LockAsync(db, id, ct);

    private static async Task<CropConversion> LockAsync(AppDbContext db, int id, CancellationToken ct)
    {
        var zoneId = await db.Set<CropConversion>().Where(x => x.Id == id).Select(x => (int?)x.ZoneId).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy yêu cầu chuyển đổi cây trồng.");
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM zones WHERE id = {zoneId} FOR UPDATE", ct);
        var row = await db.Set<CropConversion>().Include(x => x.Consultation).SingleAsync(x => x.Id == id, ct);
        await db.Entry(row).ReloadAsync(ct);
        await db.Entry(row.Consultation).ReloadAsync(ct);
        return row;
    }

    private async Task<ElectronicRentalZone> RequireTermAsync(CropConversion row, DateTimeOffset now, CancellationToken ct)
    {
        var term = await EligibleZones(row.OwnerId, row.ZoneId, now).AsNoTracking().Include(x => x.Rental).ThenInclude(x => x.RentalContract)
            .SingleOrDefaultAsync(x => x.Id == row.RentalZoneId, ct)
            ?? throw new ConflictException("Khu vực hoặc hợp đồng đã hết hiệu lực.");
        if (term.Rental.RentalContract!.FarmId != row.Consultation.FarmId ||
            await OpenSupplements(row.ZoneId).AnyAsync(ct) || await HasReplacementConflictAsync(row.ZoneId, ct))
            throw new ConflictException("Khu vực đang có nghiệp vụ thay đổi thiết bị khác.");
        return term;
    }

    private Task<bool> HasReplacementConflictAsync(int zoneId, CancellationToken ct)
    {
        var zones = ReplacementZones(db).Where(x => x.ZoneId == zoneId);
        return (from plan in db.ServicePlans
         join assignment in db.RentalDeviceAssignments on plan.OldAssignmentId equals assignment.Id
         where assignment.ReturnedAt == null && zones.Any(x => x.AssignmentId == assignment.Id) &&
             (plan.SensorNodeId != null || plan.UavId != null || plan.GatewayId != null) &&
             (plan.Status == ServicePlanStatus.PROPOSED || plan.Status == ServicePlanStatus.APPROVED || plan.Status == ServicePlanStatus.EXECUTED)
         select plan.Id).AnyAsync(ct);
    }

    private sealed class ReplacementZone
    {
        public int AssignmentId { get; init; }
        public int ZoneId { get; init; }
    }

    private static IQueryable<ReplacementZone> ReplacementZones(AppDbContext db) =>
        (from assignment in db.RentalDeviceAssignments
         join node in db.SensorNodes on assignment.SensorNodeId equals (int?)node.Id
         select new ReplacementZone { AssignmentId = assignment.Id, ZoneId = node.ZoneId }).Union(
         from link in db.Set<RentalInstalledSerial>()
         join term in db.Set<ElectronicRentalZone>() on link.RentalZoneId equals term.Id
         from assignment in db.RentalDeviceAssignments
         where term.Rental.RentalContractId == assignment.ContractId && link.Setup.ReleasedAt == null &&
             (assignment.GatewayId != null && link.Setup.GatewayId == assignment.GatewayId ||
              assignment.UavId != null && link.Setup.UavId == assignment.UavId)
         select new ReplacementZone { AssignmentId = assignment.Id, ZoneId = term.ZoneId });

    internal static async Task GuardReplacementAsync(AppDbContext db, int assignmentId, CancellationToken ct)
    {
        var zones = await ReplacementZones(db).Where(x => x.AssignmentId == assignmentId).Select(x => x.ZoneId).OrderBy(x => x).ToArrayAsync(ct);
        if (zones.Length == 0) return;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM zones WHERE id = ANY({zones}) ORDER BY id FOR UPDATE", ct);
        if (await db.Set<CropConversion>().AnyAsync(x => zones.Contains(x.ZoneId) &&
            x.Status != CropConversionStatus.Completed && x.Status != CropConversionStatus.Cancelled, ct))
            throw new ConflictException("Khu vực đang xử lý yêu cầu chuyển đổi cây trồng.");
    }

    private static DateTimeOffset EndOfTerm(ElectronicRentalZone term) =>
        term.EndsAt < term.Rental.RentalContract!.EndAt ? term.EndsAt : term.Rental.RentalContract.EndAt;

    private async Task<int> RequireApprovedSurveyAsync(CropConversion row, CancellationToken ct)
    {
        var report = await db.Set<OnlineConsultationReport>().AsNoTracking().Where(x => x.ConsultationId == row.ConsultationId)
            .OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);
        if (report is not { Status: OnlineReportStatus.Approved } || !ConsultationRepository.ReadContent(report).IsCropConversion)
            throw new ConflictException("Cần báo cáo khảo sát chuyển đổi đã được duyệt.");
        return report.Id;
    }

    private Task<CropConversionPlan?> LatestPlanAsync(int id, CancellationToken ct) =>
        db.Set<CropConversionPlan>().Where(x => x.ConversionId == id).OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);

    private Task<CropConversionEstimate?> LatestEstimateAsync(int id, CancellationToken ct) =>
        db.Set<CropConversionEstimate>().Where(x => x.ConversionId == id).OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);

    private static CropConversionPlanSnapshot ReadPlan(CropConversionPlan plan) =>
        JsonSerializer.Deserialize<CropConversionPlanSnapshot>(plan.SnapshotJson, Json)!;

    internal static CropConversionEstimateSnapshot ReadEstimate(CropConversionEstimate estimate) =>
        JsonSerializer.Deserialize<CropConversionEstimateSnapshot>(estimate.SnapshotJson, Json)!;

    private static CropConversionPlanView PlanView(CropConversionPlan plan) =>
        new(plan.Version, plan.Status.ToString(), plan.ReviewReason, plan.CreatedAt, plan.SubmittedAt, plan.ReviewedAt, ReadPlan(plan));

    private static CropConversionEstimateView EstimateView(CropConversionEstimate row, int? installationId, bool staff)
    {
        var snapshot = ReadEstimate(row);
        if (!staff)
            snapshot = snapshot with { ApprovedById = null, Plan = snapshot.Plan with
            {
                Input = snapshot.Plan.Input with { Notes = null, Lines = snapshot.Plan.Input.Lines.Select(x => x with { Reason = null }).ToArray() },
                Items = snapshot.Plan.Items.Select(x => x with { Reason = null }).ToArray(),
                TechnicalPolicy = snapshot.Plan.TechnicalPolicy with { CreatedByUserId = null, UpdatedByName = null, ChangeReason = "" }
            } };
        return new(row.Version, row.Status.ToString(), row.Sha256, row.AcceptedAt, row.AcceptedById, installationId, row.CloseReason,
            snapshot, row.DeclineCategory, row.DeclinedById != null ? row.ClosedAt : null, row.ResponseAction?.ToString(),
            row.ResponseAt, staff ? row.ResponseNote : null);
    }

    private static bool CanWorkPlan(CropConversion row) =>
        row.Status is CropConversionStatus.Planning or CropConversionStatus.EstimateExpired ||
        row.Status == CropConversionStatus.Reconsulting && row.Consultation.Status == ConsultationStatus.IN_PROGRESS;

    public async Task<CropConversionPlanView> SavePlanAsync(int actor, int id, CropConversionPlanSave input, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockAsync(id, ct);
        if (!await IsAssignedEngineerAsync(actor, id, ct)) throw AccessDeniedException.OutsideScope();
        await RequireCommercialScopeEditableAsync(row.Id, ct);
        var prior = await LatestPlanAsync(id, ct);
        if (!CanWorkPlan(row) ||
            input.ExpectedVersion != (prior?.Version ?? 0))
            throw new ConflictException("Phương án đã thay đổi. Vui lòng tải lại.");
        var surveyId = await RequireApprovedSurveyAsync(row, ct);
        var snapshot = await BuildPlanAsync(row, input.Input, null, ct);
        var plan = new CropConversionPlan
        {
            ConversionId = id, Version = input.ExpectedVersion + 1, AuthorId = actor, SurveyReportId = surveyId,
            SnapshotJson = JsonSerializer.Serialize(snapshot, Json), CreatedAt = clock.GetUtcNow()
        };
        db.Add(plan);
        if (row.Status != CropConversionStatus.Reconsulting) row.Status = CropConversionStatus.Planning;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return PlanView(plan);
    }

    public async Task SubmitPlanAsync(int actor, int id, int version, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockAsync(id, ct);
        if (!await IsAssignedEngineerAsync(actor, id, ct)) throw AccessDeniedException.OutsideScope();
        var plan = await LatestPlanAsync(id, ct);
        if (!CanWorkPlan(row) || plan?.Version != version ||
            plan is not { Status: CropConversionPlanStatus.Draft } || plan.AuthorId != actor)
            throw new ConflictException("Chỉ gửi được bản nháp mới nhất của bạn.");
        await RequireCommercialScopeEditableAsync(row.Id, ct);
        var now = clock.GetUtcNow();
        await RequireUnchangedPlanAsync(row, plan, ct);
        plan.Status = CropConversionPlanStatus.Submitted;
        plan.SubmittedAt = now;
        row.Status = CropConversionStatus.PlanReview;
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Phương án chuyển đổi chờ duyệt",
            $"Yêu cầu #{id}, phương án phiên bản {version}.", now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task<CropConversionPlanSnapshot> RequireUnchangedPlanAsync(CropConversion row, CropConversionPlan plan, CancellationToken ct)
    {
        if (plan.SurveyReportId != await RequireApprovedSurveyAsync(row, ct) || plan.AuthorId != row.Consultation.EngineerId)
            throw new ConflictException("Báo cáo hoặc người phụ trách đã thay đổi. Cần lập lại phương án.");
        var saved = ReadPlan(plan);
        var current = await BuildPlanAsync(row, saved.Input, saved.Road, ct);
        if (JsonSerializer.Serialize(saved, Json) != JsonSerializer.Serialize(current, Json))
            throw new ConflictException("Thiết bị, giá, thời hạn hoặc quyền lợi đã thay đổi. Cần lưu và gửi phương án mới.");
        return saved;
    }

    private async Task<CropConversionPlanSnapshot> BuildReissueAsync(CropConversion row, CropConversionPlan plan,
        DateOnly? completion, CancellationToken ct)
    {
        if (plan.SurveyReportId != await RequireApprovedSurveyAsync(row, ct) || plan.AuthorId != row.Consultation.EngineerId)
            throw new ConflictException("Báo cáo hoặc người phụ trách đã thay đổi. Cần tư vấn lại.");
        var saved = ReadPlan(plan);
        var input = saved.Input with { CompletionDate = completion ?? saved.Input.CompletionDate };
        var current = await BuildPlanAsync(row, input, saved.Road, ct);
        if (JsonSerializer.Serialize(saved.Items, Json) != JsonSerializer.Serialize(current.Items, Json))
            throw new ConflictException("Thiết bị hoặc đơn giá đã thay đổi. Cần tư vấn lại.");
        return current;
    }

    public async Task<CropConversionPrice> PreviewReissueAsync(int actor, int id, CropConversionPlanDecision input, CancellationToken ct)
    {
        if (!await HasRoleAsync(actor, RoleNames.FarmAdministrator, ct)) throw AccessDeniedException.OutsideScope();
        var row = await db.Set<CropConversion>().AsNoTracking().Include(x => x.Consultation).SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy yêu cầu chuyển đổi cây trồng.");
        var plan = await LatestPlanAsync(id, ct);
        var estimate = await LatestEstimateAsync(id, ct);
        if (row.Status is not (CropConversionStatus.EstimateDeclined or CropConversionStatus.EstimateExpired) ||
            plan is not { Status: CropConversionPlanStatus.Approved } || plan.Version != input.Version ||
            estimate is null || estimate.ResponseAction != null || estimate.Version != input.EstimateVersion || estimate.PlanId != plan.Id)
            throw new ConflictException("Báo giá hoặc phương án đã thay đổi. Vui lòng tải lại.");
        return (await BuildReissueAsync(row, plan, input.CompletionDate, ct)).Price;
    }

    public async Task ReviewPlanAsync(int actor, int id, CropConversionPlanDecision input, CancellationToken ct)
    {
        if (!await HasRoleAsync(actor, RoleNames.FarmAdministrator, ct)) throw AccessDeniedException.OutsideScope();
        var reason = input.Reason?.Trim();
        if (reason?.Length > 2000 || !input.Approve && string.IsNullOrWhiteSpace(reason))
            throw new BusinessRuleException("Nhập lý do trả lại, tối đa 2.000 ký tự.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockAsync(id, ct);
        var plan = await LatestPlanAsync(id, ct);
        var latest = await LatestEstimateAsync(id, ct);
        if (input.Approve && plan?.Version == input.Version && latest?.PlanId == plan.Id &&
            (input.EstimateVersion is null || latest.Version == input.EstimateVersion + 1) &&
            latest.Status is CropConversionEstimateStatus.Offered or CropConversionEstimateStatus.Accepted)
            return;
        var declined = row.Status == CropConversionStatus.EstimateDeclined;
        var isRenewal = declined || row.Status == CropConversionStatus.EstimateExpired;
        if (plan is null || input.Version != plan.Version ||
            (!isRenewal && (row.Status != CropConversionStatus.PlanReview || plan.Status != CropConversionPlanStatus.Submitted)) ||
            (isRenewal && plan.Status != CropConversionPlanStatus.Approved) ||
            declined && (!input.Approve || latest is not { Status: CropConversionEstimateStatus.Declined, ResponseAction: null } ||
                latest.Version != input.EstimateVersion) ||
            input.EstimateVersion.HasValue && latest?.Version != input.EstimateVersion)
            throw new ConflictException("Phiên bản phương án không còn chờ xử lý.");
        await RequireCommercialScopeEditableAsync(row.Id, ct);
        var now = clock.GetUtcNow();
        if (!input.Approve)
        {
            plan.Status = CropConversionPlanStatus.Returned;
            plan.ReviewReason = reason;
            row.Status = latest?.ResponseAction == CropConversionResponseAction.Reconsult
                ? CropConversionStatus.Reconsulting : CropConversionStatus.Planning;
            await WorkflowNotifications.AddForUserAsync(db, plan.AuthorId, "Cần chỉnh sửa phương án chuyển đổi", reason!, now, ct);
        }
        else
        {
            var snapshot = isRenewal ? await BuildReissueAsync(row, plan, input.CompletionDate, ct)
                : await RequireUnchangedPlanAsync(row, plan, ct);
            if (isRenewal && input.ExpectedPrice is not null && input.ExpectedPrice != snapshot.Price)
                throw new ConflictException("Chi phí đã thay đổi. Hãy tính lại trước khi phát hành.");
            var demand = Demand(snapshot);
            var hold = demand.Count == 0 ? null :
                await RentalStock.HoldAsync(db, new RentalStockHold { CropConversionId = id }, demand, clock.GetUtcNow(), ct);
            if (hold is not null && hold.Lines.Any(line => snapshot.Items.Any(item =>
                item.NewDevice?.TypeId == line.InventoryDeviceTypeId && item.NewDevice.Sku != line.Sku)))
                throw new ConflictException("SKU trong kho đã thay đổi. Cần cập nhật phương án.");
            now = clock.GetUtcNow();
            var expires = now.AddHours(48);
            if (snapshot.ZoneEndsAt < expires) expires = snapshot.ZoneEndsAt;
            if (expires <= now || snapshot.Input.CompletionDate < SupplementRent.VietnamDate(now))
                throw new ConflictException("Khu vực hoặc ngày dự kiến hoàn thành đã hết hiệu lực.");
            if (hold is not null) hold.ExpiresAt = expires;
            var version = (latest?.Version ?? 0) + 1;
            await ReplaceAllocationAsync(row, version, snapshot.Price.Cost.SupportAmount, now, ct);
            var content = JsonSerializer.Serialize(new CropConversionEstimateSnapshot(plan.Version, version, actor, now, expires, snapshot, EstimateConsent), Json);
            db.Add(new CropConversionEstimate
            {
                ConversionId = id, PlanId = plan.Id, Version = version, Hold = hold,
                SnapshotJson = content, Sha256 = ZoneExpansionRepository.Hash(content), CreatedAt = now, ExpiresAt = expires,
            });
            plan.Status = CropConversionPlanStatus.Approved;
            plan.ReviewReason = null;
            row.Status = CropConversionStatus.EstimateOffered;
            if (declined) SetResponse(latest!, actor, CropConversionResponseAction.Reissued, null, now);
            await WorkflowNotifications.AddWebForUserAsync(db, row.OwnerId, "Có báo giá dự kiến chuyển đổi cây trồng",
                $"Mở yêu cầu chuyển đổi #{id} để xem báo giá phiên bản {version}.", now, ct);
        }
        if (!isRenewal || !input.Approve)
        {
            plan.ReviewedAt = now;
            plan.ReviewedById = actor;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static Dictionary<int, int> Demand(CropConversionPlanSnapshot plan) => plan.Items.Where(x => x.NewDevice != null)
        .GroupBy(x => x.NewDevice!.TypeId).ToDictionary(x => x.Key, x => x.Sum(y => y.Quantity));

    public async Task ConfirmEstimateAsync(int actor, int id, CropConversionEstimateConsent input, CancellationToken ct)
    {
        if (!input.Agreed) throw new BusinessRuleException("Vui lòng xác nhận đồng ý với báo giá.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockAsync(id, ct);
        if (!await OwnerCanAccessAsync(actor, id, ct)) throw AccessDeniedException.OutsideScope();
        var estimate = RequireEstimateVersion(await LatestEstimateAsync(id, ct), input.Version, input.Sha256);
        if (estimate.Status == CropConversionEstimateStatus.Accepted && estimate.AcceptedById == actor) return;
        var now = clock.GetUtcNow();
        var term = await RequireTermAsync(row, now, ct);
        if (row.Status != CropConversionStatus.EstimateOffered || estimate.Status != CropConversionEstimateStatus.Offered ||
            estimate.ExpiresAt <= now)
            throw new ConflictException("Báo giá đã hết hiệu lực hoặc đã đóng.");
        var snapshot = ReadEstimate(estimate);
        await CropConversionInstallation.RequireZoneEquipmentAsync(db, row.ZoneId,
            CropConversionInstallation.AffectedSetups(snapshot.Plan.Items), now, ct);
        if (EndOfTerm(term) != snapshot.Plan.ZoneEndsAt)
            throw new ConflictException("Thời hạn thuê đã thay đổi. Liên hệ Admin để lập lại báo giá.");
        if (snapshot.Plan.Input.CompletionDate < SupplementRent.VietnamDate(now))
            throw new ConflictException("Ngày hoàn thành dự kiến đã qua. Liên hệ Admin để lập lại báo giá.");
        var demand = Demand(snapshot.Plan);
        var hold = await HoldAsync(estimate, ct);
        if (demand.Count == 0 ? hold is not null :
            hold is null || hold.CropConversionId != id || hold.Status != RentalStockHoldStatus.Temporary ||
            hold.ExpiresAt is null || hold.ExpiresAt <= now ||
            !demand.OrderBy(x => x.Key).SequenceEqual(hold.Lines.OrderBy(x => x.InventoryDeviceTypeId)
                .Select(x => KeyValuePair.Create(x.InventoryDeviceTypeId, x.Quantity))))
            throw new ConflictException("Giữ kho thiết bị không còn hợp lệ.");
        await RequireAllocationAsync(row.Id, estimate.Version, snapshot.Plan.Price.Cost.SupportAmount, ct);
        if (hold is not null)
        {
            hold.Status = RentalStockHoldStatus.Confirmed;
            hold.ConfirmedAt = now;
            hold.ExpiresAt = null;
        }
        estimate.Status = CropConversionEstimateStatus.Accepted;
        estimate.AcceptedById = actor;
        estimate.AcceptedAt = now;
        estimate.Consent = snapshot.Consent;
        row.ExecutionDeadlineAt = ExecutionDeadline(snapshot.Plan);
        row.Status = snapshot.Plan.RequiresFieldWork ? CropConversionStatus.ReadyForFieldWork : CropConversionStatus.ReadyWithoutFieldWork;
        if (snapshot.Plan.RequiresFieldWork)
        {
            if (hold is null)
                estimate.Hold = new RentalStockHold
                {
                    CropConversionId = id, Status = RentalStockHoldStatus.Confirmed, CreatedAt = now, ConfirmedAt = now
                };
            db.InstallationRequests.Add(new InstallationRequest
            {
                CropConversionEstimateId = estimate.Id, FarmId = row.Consultation.FarmId!.Value,
                OwnerId = actor, SubmittedByUserId = actor, SubmittedAt = now, Status = InstallationRequestStatus.APPROVED
            });
        }
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Khách hàng đã xác nhận báo giá chuyển đổi",
            $"Yêu cầu #{id}, báo giá phiên bản {estimate.Version}.", now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task<RentalStockHold?> HoldAsync(CropConversionEstimate estimate, CancellationToken ct) =>
        estimate.HoldId is int id ? await db.Set<RentalStockHold>().Include(x => x.Lines).SingleAsync(x => x.Id == id, ct) : null;

    public async Task CancelAsync(int actor, int id, CropConversionCancellation input, CancellationToken ct)
    {
        var admin = await HasRoleAsync(actor, RoleNames.FarmAdministrator, ct);
        if (!admin && !await OwnerCanAccessAsync(actor, id, ct)) throw AccessDeniedException.OutsideScope();
        if (input.Reason?.Trim() is not { Length: > 0 and <= 2000 } reason)
            throw new BusinessRuleException("Nhập lý do hủy, tối đa 2.000 ký tự.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockAsync(id, ct);
        if (!admin && !await OwnerCanAccessAsync(actor, id, ct)) throw AccessDeniedException.OutsideScope();
        if (row.Status == CropConversionStatus.Cancelled) return;
        if (row.Status is CropConversionStatus.EstimateDeclined or CropConversionStatus.Reconsulting && !admin)
            throw AccessDeniedException.OutsideScope();
        if (row.Status is not (CropConversionStatus.Planning or CropConversionStatus.PlanReview or CropConversionStatus.EstimateOffered
            or CropConversionStatus.EstimateExpired or CropConversionStatus.ReadyForFieldWork or CropConversionStatus.ReadyWithoutFieldWork
            or CropConversionStatus.EstimateDeclined or CropConversionStatus.Reconsulting or CropConversionStatus.AwaitingOwnerResult
            or CropConversionStatus.AwaitingPayment or CropConversionStatus.Exception) || row.Status == CropConversionStatus.Exception && !admin)
            throw new ConflictException("Yêu cầu không còn ở giai đoạn có thể hủy trước khi thực hiện.");
        var now = clock.GetUtcNow();
        var estimate = await LatestEstimateAsync(id, ct);
        if (input.ExpectedStatus is not null && input.ExpectedStatus != row.Status.ToString() ||
            input.EstimateVersion.HasValue && input.EstimateVersion != estimate?.Version)
            throw new ConflictException("Hồ sơ hoặc báo giá đã thay đổi. Vui lòng tải lại.");
        if (await OpenPayments(db, id).AnyAsync(ct))
            throw new ConflictException("Cần đối soát giao dịch trước khi hủy.");
        if (estimate is { Status: CropConversionEstimateStatus.Offered or CropConversionEstimateStatus.Accepted })
            await CloseEstimateAsync(row, estimate, CropConversionEstimateStatus.Cancelled, reason, now, ct);
        if (estimate is { Status: CropConversionEstimateStatus.Declined, ResponseAction: null })
            SetResponse(estimate, actor, CropConversionResponseAction.Closed, reason, now);
        if (row.Status == CropConversionStatus.Reconsulting)
        {
            await LockConsultationAsync(row, ct);
            row.Consultation.Status = ConsultationStatus.COMPLETED;
        }
        row.Status = CropConversionStatus.Cancelled;
        row.ExecutionDeadlineAt = null;
        row.CancellationReason = reason;
        row.CancelledAt = now;
        row.CancelledById = actor;
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Yêu cầu chuyển đổi đã hủy", $"#{id} · {reason}", now, ct);
        await WorkflowNotifications.AddWebForUserAsync(db, row.OwnerId, "Yêu cầu chuyển đổi cây trồng đã đóng",
            $"Mở yêu cầu chuyển đổi #{id} để xem lý do đóng hồ sơ.", now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task ExpireAsync(CancellationToken ct)
    {
        var cutoff = clock.GetUtcNow();
        await ReconcileDuePaymentsAsync(cutoff, ct);
        var ids = await db.Set<CropConversionEstimate>().AsNoTracking().Where(x => x.Status == CropConversionEstimateStatus.Offered && x.ExpiresAt <= cutoff)
            .OrderBy(x => x.ExpiresAt).Select(x => x.ConversionId).Take(100).ToArrayAsync(ct);
        foreach (var id in ids)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var row = await LockAsync(id, ct);
            var estimate = await LatestEstimateAsync(id, ct);
            var now = clock.GetUtcNow();
            if (row.Status != CropConversionStatus.EstimateOffered ||
                estimate is not { Status: CropConversionEstimateStatus.Offered } || estimate.ExpiresAt > now) continue;
            await CloseEstimateAsync(row, estimate, CropConversionEstimateStatus.Expired, "Hết hạn xác nhận báo giá.", now, ct);
            row.Status = CropConversionStatus.EstimateExpired;
            await NotifyDeadlineAsync(row, "Báo giá chuyển đổi đã hết hạn", now, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        var accepted = await db.Set<CropConversion>().AsNoTracking().Where(x =>
            (x.Status == CropConversionStatus.ReadyForFieldWork || x.Status == CropConversionStatus.ReadyWithoutFieldWork ||
                x.Status == CropConversionStatus.AwaitingOwnerResult || x.Status == CropConversionStatus.AwaitingPayment ||
                x.Status == CropConversionStatus.AwaitingSettlement) &&
            (x.ExecutionDeadlineAt == null || x.ExecutionDeadlineAt <= cutoff || x.RentalZone.EndsAt <= cutoff ||
                x.RentalZone.Rental.RentalContract!.EndAt <= cutoff ||
                x.RentalZone.Rental.RentalContract.Status != RentalStatus.ACTIVE))
            .OrderBy(x => x.ExecutionDeadlineAt).ThenBy(x => x.Id).Select(x => x.Id).Take(100).ToArrayAsync(ct);
        foreach (var id in accepted)
            await ExpireAcceptedAsync(id, ct);
    }

    private async Task ExpireAcceptedAsync(int id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockAsync(id, ct);
        var estimate = await LatestEstimateAsync(id, ct);
        if (row.Status is not (CropConversionStatus.ReadyForFieldWork or CropConversionStatus.ReadyWithoutFieldWork or
            CropConversionStatus.AwaitingOwnerResult or CropConversionStatus.AwaitingPayment or CropConversionStatus.AwaitingSettlement) ||
            estimate is not { Status: CropConversionEstimateStatus.Accepted }) return;
        var now = clock.GetUtcNow();
        var term = await db.Set<ElectronicRentalZone>().AsNoTracking().Include(x => x.Rental).ThenInclude(x => x.RentalContract)
            .SingleAsync(x => x.Id == row.RentalZoneId, ct);
        row.ExecutionDeadlineAt ??= ExecutionDeadline(ReadEstimate(estimate).Plan);
        if (row.ExecutionDeadlineAt <= now || EndOfTerm(term) <= now || term.Rental.RentalContract!.Status != RentalStatus.ACTIVE)
        {
            var hasWork = await HasPhysicalWorkAsync(estimate.Id, ct);
            var hasUnresolvedPayment = await OpenPayments(db, id).AnyAsync(ct);
            if (hasWork || hasUnresolvedPayment)
            {
                row.Status = CropConversionStatus.Exception;
                row.ExecutionIssue = "Đã quá hạn và còn công tác, thao tác kho hoặc giao dịch thanh toán cần đối chiếu.";
                await NotifyDeadlineAsync(row, "Chuyển đổi cây trồng quá hạn cần xử lý", now, ct);
            }
            else
            {
                const string reason = "Đã quá hạn thực hiện hoặc xác nhận kết quả chuyển đổi.";
                await CloseEstimateAsync(row, estimate, CropConversionEstimateStatus.Expired, reason, now, ct);
                row.Status = CropConversionStatus.Cancelled;
                row.CancelledAt = now;
                row.CancellationReason = reason;
                row.ExecutionDeadlineAt = null;
                await NotifyDeadlineAsync(row, "Yêu cầu chuyển đổi đã đóng do quá hạn", now, ct);
            }
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task CloseEstimateAsync(CropConversion row, CropConversionEstimate estimate, CropConversionEstimateStatus status,
        string reason, DateTimeOffset now, CancellationToken ct)
    {
        var installation = await db.InstallationRequests.FromSqlInterpolated(
            $"SELECT * FROM installation_requests WHERE crop_conversion_estimate_id = {estimate.Id} FOR UPDATE").SingleOrDefaultAsync(ct);
        var hold = await HoldAsync(estimate, ct);
        if (await HasPhysicalWorkAsync(estimate.Id, ct))
            throw new ConflictException("Công tác đã khởi hành hoặc kho đã bàn giao thiết bị. Cần đối chiếu và xử lý công tác.");
        if (installation is not null)
        {
            installation.Status = InstallationRequestStatus.CANCELLED;
            var job = await db.InstallationJobs.SingleOrDefaultAsync(x => x.InstallationRequestId == installation.Id, ct);
            if (job is not null)
            {
                job.Status = InstallationJobStatus.DECLINED;
                job.Revision++;
                var reports = await db.Set<InstallationStockReport>().Include(x => x.Serials).ThenInclude(x => x.Device)
                    .Where(x => x.JobId == job.Id && (x.Status == InstallationStockReportStatus.Draft ||
                        x.Status == InstallationStockReportStatus.Pending || x.Status == InstallationStockReportStatus.QuantityPending ||
                        x.Status == InstallationStockReportStatus.QuantityApproved)).ToArrayAsync(ct);
                var types = reports.SelectMany(x => x.Serials).Select(x => x.Device.ProductId)
                    .Concat(hold?.Lines.Select(x => x.InventoryDeviceTypeId) ?? []).Distinct().ToArray();
                await RentalStock.LockTypesAsync(db, types, ct);
                foreach (var report in reports)
                {
                    report.Status = InstallationStockReportStatus.Discarded;
                    report.ReviewedAt = now;
                    foreach (var serial in report.Serials.Where(x => x.ReleasedAt == null)) serial.ReleasedAt = now;
                }
                await WorkflowNotifications.AddForUserAsync(db, job.TechnicianId, "Đã hủy công tác chuyển đổi",
                    $"Công tác #{job.Id} của hồ sơ chuyển đổi #{row.Id} đã đóng.", now, ct);
            }
        }
        if (hold is not null)
        {
            await RentalStock.LockTypesAsync(db, hold.Lines.Select(x => x.InventoryDeviceTypeId).ToArray(), ct);
            hold.Status = RentalStockHoldStatus.Released;
            hold.ReleasedAt = now;
            hold.ReleaseReason = reason.Length <= 1000 ? reason : reason[..1000];
        }
        await ReleaseAllocationAsync(row.Id, now, ct);
        estimate.Status = status;
        estimate.CloseReason = reason;
        estimate.ClosedAt = now;
    }

    private Task<bool> HasPhysicalWorkAsync(int estimateId, CancellationToken ct) =>
        db.InstallationJobs.AnyAsync(job => job.InstallationRequest.CropConversionEstimateId == estimateId &&
            (db.Set<InstallationTrip>().Any(trip => trip.JobId == job.Id && trip.DepartedAt != null) ||
             db.Set<InstallationStockReport>().Any(report => report.JobId == job.Id &&
                report.Status == InstallationStockReportStatus.Approved && report.Serials.Any())), ct);

    private async Task RequireCommercialScopeEditableAsync(int conversionId, CancellationToken ct)
    {
        if (await db.Set<CropConversionEstimate>().AnyAsync(estimate => estimate.ConversionId == conversionId &&
            (estimate.AcceptedAt != null || db.Set<InstallationStockReport>().Any(report =>
                report.Job.InstallationRequest.CropConversionEstimateId == estimate.Id &&
                report.Status == InstallationStockReportStatus.Approved && report.Serials.Any())), ct))
            throw new ConflictException("Phương án đã chấp nhận hoặc đã xuất serial. Giữ nguyên SKU và số lượng thiết bị.");
    }

    public async Task ResumeExecutionAsync(int actor, int id, CropConversionResumption input, CancellationToken ct)
    {
        if (!await HasRoleAsync(actor, RoleNames.FarmAdministrator, ct)) throw AccessDeniedException.OutsideScope();
        if (input.Note?.Trim() is not { Length: > 0 and <= 2000 } note || note.Contains('\0'))
            throw new BusinessRuleException("Nhập kết quả đối chiếu để tiếp tục xử lý.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockAsync(id, ct);
        var estimate = await LatestEstimateAsync(id, ct);
        if (row.Status != CropConversionStatus.Exception || estimate is not { Status: CropConversionEstimateStatus.Accepted } ||
            estimate.Version != input.EstimateVersion || await OpenPayments(db, id).AnyAsync(ct))
            throw new ConflictException("Hồ sơ đã đổi hoặc còn giao dịch cần đối soát.");
        var now = clock.GetUtcNow();
        var term = await RequireTermAsync(row, now, ct);
        var plan = ReadEstimate(estimate).Plan;
        if (EndOfTerm(term) != plan.ZoneEndsAt)
            throw new ConflictException("Kỳ thuê thay đổi so với báo giá đã duyệt.");
        var acceptedWork = plan.RequiresFieldWork && await db.Set<InstallationAcceptance>().AnyAsync(x =>
            x.Job.InstallationRequest.CropConversionEstimateId == estimate.Id && x.Outcome == InstallationAcceptanceOutcome.Accepted &&
            x.DecidedById == row.OwnerId, ct);
        row.Status = !plan.RequiresFieldWork ? CropConversionStatus.ReadyWithoutFieldWork :
            acceptedWork ? CropConversionStatus.AwaitingSettlement : CropConversionStatus.ReadyForFieldWork;
        row.ExecutionDeadlineAt = ResultDeadline(now, EndOfTerm(term));
        row.ExecutionIssue = null;
        db.Add(new RentalHistory
        {
            ContractId = term.Rental.RentalContract!.Id, Action = "CROP_CONVERSION_RESUMED", UserId = actor,
            CreatedAt = now, StartAt = now, EndAt = row.ExecutionDeadlineAt.Value, Note = $"Yêu cầu #{id} · {note}"
        });
        await NotifyDeadlineAsync(row, "Đã tiếp tục xử lý chuyển đổi cây trồng", now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
