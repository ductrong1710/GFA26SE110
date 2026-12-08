using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed class ServiceReplacementRepository(AppDbContext db) : IServiceReplacementRepository
{
    private Task<string[]> RolesAsync(int actor, CancellationToken ct) => db.UserRoles.Where(x => x.UserId == actor && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
    private async Task<RentalDeviceAssignment> CurrentAsync(ServiceJob job, CancellationToken ct)
    {
        var replacement = await db.ServiceDeviceReplacements.Where(x => x.JobId == job.Id).OrderByDescending(x => x.Id).Select(x => (int?)x.NewAssignmentId).FirstOrDefaultAsync(ct);
        var id = replacement ?? job.RentalDeviceAssignmentId;
        return await db.RentalDeviceAssignments.Include(x => x.Contract).SingleAsync(x => x.Id == id, ct);
    }
    private IQueryable<ReplacementOption> Candidates(RentalDeviceAssignment old)
    {
        var allocations = db.InstallationDeviceAllocations.Where(x => x.ReleasedAt == null);
        var electronic = FarmAccessQuery.Mf01ClaimedSetups(db).Where(x => x.ReleasedAt == null);
        var rentals = db.RentalDeviceAssignments.Where(x => x.ReturnedAt == null);
        var pending = db.ServicePlans.Where(x => x.Status == ServicePlanStatus.PROPOSED || x.Status == ServicePlanStatus.APPROVED || x.Status == ServicePlanStatus.EXECUTED);
        if (old.SensorNodeId.HasValue)
            return db.SensorNodes.Where(x => x.IsActive && x.Zone.FarmId == old.Contract.FarmId && !pending.Any(a => a.SensorNodeId == x.Id) && !allocations.Any(a => a.SensorNodeId == x.Id) && !rentals.Any(a => a.SensorNodeId == x.Id) && !electronic.Any(a => a.SensorNodeId == x.Id))
                .Select(x => new ReplacementOption { SensorNodeId = x.Id, UavId = null, GatewayId = null, Code = x.DeviceCode, Name = x.Name });
        if (old.UavId.HasValue)
            return db.Uavs.Where(x => x.IsActive && !pending.Any(a => a.UavId == x.Id) && !allocations.Any(a => a.UavId == x.Id) && !rentals.Any(a => a.UavId == x.Id) && !electronic.Any(a => a.UavId == x.Id))
                .Select(x => new ReplacementOption { SensorNodeId = null, UavId = x.Id, GatewayId = null, Code = x.Code, Name = x.Name });
        return db.Gateways.Where(x => x.IsActive && !pending.Any(a => a.GatewayId == x.Id) && !allocations.Any(a => a.GatewayId == x.Id) && !rentals.Any(a => a.GatewayId == x.Id) && !electronic.Any(a => a.GatewayId == x.Id))
            .Select(x => new ReplacementOption { SensorNodeId = null, UavId = null, GatewayId = x.Id, Code = x.Code, Name = x.Name });
    }
    public async Task<PagedResult<ReplacementOption>> OptionsAsync(int jobId, int actorId, PageQuery query, CancellationToken ct)
    {
        var roles = await RolesAsync(actorId, ct);
        if (!roles.Contains(RoleNames.FarmAdministrator) && !roles.Contains(RoleNames.Technician)) throw new AccessDeniedException("Cần quyền thực hiện công việc kỹ thuật.");
        var job = await db.ServiceJobs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == jobId, ct) ?? throw new NotFoundException("Không tìm thấy công việc dịch vụ.");
        if (!roles.Contains(RoleNames.FarmAdministrator) && job.TechnicianId != actorId) throw new AccessDeniedException("Cần quyền của kỹ thuật viên được phân công.");
        if (job.RentalDeviceAssignmentId is null)
        {
            var spares = ElectronicServiceReplacement.Options(db, job);
            if (!string.IsNullOrWhiteSpace(query.Search)) spares = spares.Where(x => x.Code.Contains(query.Search) || x.Name.Contains(query.Search));
            return new(await spares.OrderBy(x => x.Code).ThenBy(x => x.MaterialSerialId).Skip((query.Page - 1) * query.PageSize)
                .Take(query.PageSize).ToArrayAsync(ct), await spares.CountAsync(ct), query.Page, query.PageSize);
        }
        var old = await CurrentAsync(job, ct);
        if (!await ReportableRentalEquipment.UnclaimedLegacyDevices(db).AnyAsync(x => x.Id == old.Id, ct))
            return new([], 0, query.Page, query.PageSize);
        var rows = Candidates(old);
        if (!string.IsNullOrWhiteSpace(query.Search)) rows = rows.Where(x => x.Code.Contains(query.Search) || x.Name.Contains(query.Search));
        var count = await rows.CountAsync(ct);
        return new(await rows.OrderBy(x => x.Code).ThenBy(x => x.SensorNodeId).ThenBy(x => x.UavId).ThenBy(x => x.GatewayId).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToArrayAsync(ct), count, query.Page, query.PageSize);
    }
    public Task ReplaceAsync(int jobId, int actorId, ServiceReplacementRequest request, DateTimeOffset now, CancellationToken ct) =>
        throw new ConflictException("Không thể thay ngay thiết bị. Hãy gửi phương án dịch vụ, xin quản trị viên phê duyệt, đính kèm chứng từ giấy đã ký và gửi báo cáo cuối cùng.");

    // Called only inside the final report approval transaction, after its advisory lock.
    internal async Task ApplyPendingAsync(int jobId, int actorId, DateTimeOffset now, CancellationToken ct)
    {
        if (!(await RolesAsync(actorId, ct)).Contains(RoleNames.FarmAdministrator)) throw new AccessDeniedException("Cần quyền quản trị viên.");
        var job = await db.ServiceJobs.FromSqlInterpolated($"SELECT * FROM service_jobs WHERE id = {jobId} FOR UPDATE").SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy công việc dịch vụ.");
        var plan = await db.ServicePlans.SingleOrDefaultAsync(x => x.JobId == jobId && x.Status == ServicePlanStatus.EXECUTED,ct);
        if (plan is null) return;
        if (job.RentalDeviceAssignmentId is null && (plan.SensorNodeId.HasValue || plan.UavId.HasValue || plan.GatewayId.HasValue))
            throw new ConflictException("Công việc này chỉ hỗ trợ sửa thiết bị theo hợp đồng điện tử.");
        if (plan.MaterialSerialId != null) await ElectronicServiceReplacement.ActivateAsync(db, job, plan, actorId, now, ct);
        plan.Status = ServicePlanStatus.APPLIED;
        await db.SaveChangesAsync(ct);
        if (!plan.SensorNodeId.HasValue && !plan.UavId.HasValue && !plan.GatewayId.HasValue) return;
        var request = new ServiceReplacementRequest(job.Revision,plan.SensorNodeId,plan.UavId,plan.GatewayId,true,plan.Note);
        var old = await CurrentAsync(job, ct);
        if (old.Id != plan.OldAssignmentId) throw new ConflictException("Thiết bị gặp sự cố đã thay đổi kể từ khi duyệt phương án.");
        if (!await ReportableRentalEquipment.UnclaimedLegacyDevices(db).AnyAsync(x => x.Id == old.Id, ct))
            throw new ConflictException("Thiết bị không còn đủ điều kiện thay theo hồ sơ thuê cũ.");
        await CropConversionRepository.GuardReplacementAsync(db, old.Id, ct);
        await db.RentalContracts.FromSqlInterpolated($"SELECT * FROM rental_contracts WHERE id = {old.ContractId} FOR UPDATE").ToArrayAsync(ct);
        if (old.ReturnedAt is not null || old.Contract.Status == RentalStatus.ENDED) throw new ConflictException("Thiết bị gặp sự cố không còn được cấp.");
        if (!await db.Farms.AnyAsync(x => x.Id == old.Contract.FarmId && x.IsActive, ct) || !await FarmAccessQuery.AssignedFarmIds(db, old.Contract.OwnerId).ContainsAsync(old.Contract.FarmId, ct))
            throw new BusinessRuleException("Cần nông trại đang hoạt động và chủ nông trại hiện còn liên kết.");
        if (old.SensorNodeId.HasValue != request.SensorNodeId.HasValue || old.UavId.HasValue != request.UavId.HasValue || old.GatewayId.HasValue != request.GatewayId.HasValue)
            throw new BusinessRuleException("Chọn cùng loại thiết bị thực tế.");
        var target = await Candidates(old).SingleOrDefaultAsync(x => x.SensorNodeId == request.SensorNodeId && x.UavId == request.UavId && x.GatewayId == request.GatewayId, ct)
            ?? throw new ConflictException("Thiết bị thay thế không khả dụng hoặc đã được giữ.");
        var uavs = new[] { old.UavId, request.UavId }.Where(x => x.HasValue).Select(x => x!.Value).ToArray();
        var gateways = new[] { old.GatewayId, request.GatewayId }.Where(x => x.HasValue).Select(x => x!.Value).ToArray();
        var sensors = new[] { old.SensorNodeId, request.SensorNodeId }.Where(x => x.HasValue).Select(x => x!.Value).ToArray();
        if (await db.Missions.AnyAsync(x => x.Status == MissionStatus.RUNNING &&
            (x.UavId.HasValue && uavs.Contains(x.UavId.Value) || x.GatewayId.HasValue && gateways.Contains(x.GatewayId.Value) || x.Targets.Any(t => sensors.Contains(t.SensorNodeId))), ct) ||
            await FlightReservation.Active(db, now).AnyAsync(x => uavs.Contains(x.UavId) || gateways.Contains(x.GatewayId), ct))
            throw new ConflictException("Hoàn tất chuyến bay đang hoạt động hoặc đang khôi phục trước khi thay thiết bị.");
        var oldAllocation = await db.InstallationDeviceAllocations.SingleAsync(x => x.Id == old.InstallationAllocationId, ct);
        if (oldAllocation.ReleasedAt is not null) throw new ConflictException("Thiết bị cũ đã được giải phóng.");
        old.ReturnedAt = now; oldAllocation.ReleasedAt = now;
        // Retrieved failed equipment requires explicit administrator reactivation after repair.
        if (old.SensorNodeId is int sensor) await db.SensorNodes.Where(x => x.Id == sensor).ExecuteUpdateAsync(x => x.SetProperty(d => d.IsActive, false).SetProperty(d=>d.Status,"FAULTY_AWAITING_COLLECTION"), ct);
        if (old.UavId is int uav) await db.Uavs.Where(x => x.Id == uav).ExecuteUpdateAsync(x => x.SetProperty(d => d.IsActive, false).SetProperty(d=>d.Status,"FAULTY_AWAITING_COLLECTION"), ct);
        if (old.GatewayId is int gateway) await db.Gateways.Where(x => x.Id == gateway).ExecuteUpdateAsync(x => x.SetProperty(d => d.IsActive, false).SetProperty(d=>d.Status,"FAULTY_AWAITING_COLLECTION"), ct);
        await db.SaveChangesAsync(ct);
        var allocation = new InstallationDeviceAllocation { JobId = oldAllocation.JobId, ProposalLineId = oldAllocation.ProposalLineId,
            SensorNodeId = target.SensorNodeId, UavId = target.UavId, GatewayId = target.GatewayId, Code = target.Code, Name = target.Name, AllocatedByUserId = actorId, AllocatedAt = now };
        db.InstallationDeviceAllocations.Add(allocation);
        try
        {
            await db.SaveChangesAsync(ct);
            var next = new RentalDeviceAssignment { ContractId = old.ContractId, InstallationAllocationId = allocation.Id,
                SensorNodeId = target.SensorNodeId, UavId = target.UavId, GatewayId = target.GatewayId, Code = target.Code, Name = target.Name, InstallationLocation = old.InstallationLocation };
            db.RentalDeviceAssignments.Add(next);
            var replacement = new ServiceDeviceReplacement { JobId = jobId, OldAssignment = old, NewAssignment = next, OldDeviceCode = old.Code, NewDeviceCode = next.Code, TechnicianId = job.TechnicianId, CreatedAt = now, Note = request.Note.Trim() };
            db.ServiceDeviceReplacements.Add(replacement);
            old.Contract.Revision++;
            job.History.Add(new() { Action = ServiceJobAction.DEVICE_REPLACED, UserId = actorId, TechnicianId = job.TechnicianId, ScheduledAt = job.ScheduledAt, Note = $"{old.Code} -> {next.Code}: {request.Note.Trim()}", CreatedAt = now });
            old.Contract.History.Add(new() { Action = "DEVICE_REPLACED", UserId = actorId, Note = $"Service job #{jobId}: {old.Code} -> {next.Code}", CreatedAt = now, StartAt = old.Contract.StartAt, EndAt = old.Contract.EndAt });
            await WorkflowNotifications.AddForUserAsync(db, old.Contract.OwnerId, "Đã thay thiết bị", $"Đã thay thiết bị {old.Code} bằng {next.Code} cho công việc #{jobId}. Vui lòng xem báo cáo dịch vụ tiếp theo.", now, ct);
            await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Đã thay thiết bị", $"Công việc dịch vụ #{jobId}: đã thay {old.Code} bằng {next.Code}.", now, ct);
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { throw new ConflictException("Thiết bị thay thế vừa được giữ cho công việc khác. Tải lại danh sách thiết bị khả dụng."); }
    }
}
