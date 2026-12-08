using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed class RentalRepository(AppDbContext db) : IRentalRepository
{
    private async Task<IQueryable<RentalContract>> ScopeAsync(int actor, CancellationToken ct)
    {
        var roles = await db.UserRoles.Where(x => x.UserId == actor && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
        var admin = roles.Contains(RoleNames.FarmAdministrator); var engineer = roles.Contains(RoleNames.FarmEngineer);
        if (!admin && !engineer && !roles.Contains(RoleNames.FarmOwner)) throw new AccessDeniedException("Bạn không có quyền truy cập hợp đồng thuê này.");
        var farms = FarmAccessQuery.AssignedFarmIds(db, actor);
        return db.RentalContracts.AsNoTracking().Where(x => !db.Set<ElectronicRental>().Any(e => e.RentalContractId == x.Id) &&
            (admin || x.OwnerId == actor && farms.Contains(x.FarmId) ||
                engineer && x.InstallationJob.InstallationRequest.Proposal.Consultation.EngineerId == actor));
    }
    public async Task<PagedResult<RentalSummary>> ListAsync(int actorId, PageQuery query, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await ScopeAsync(actorId, ct); var count = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new RentalSummary(x.Id, x.InstallationJobId, x.FarmId, x.OwnerId, x.StartAt, x.EndAt,
                x.Status == RentalStatus.ACTIVE && x.EndAt <= now ? "EXPIRED" : x.Status.ToString(), x.Revision)).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }
    public async Task<RentalDetail> GetAsync(int id, int actorId, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await ScopeAsync(actorId, ct);
        var row = await rows.Include(x => x.Devices).Include(x => x.History).Include(x => x.InstallationJob).ThenInclude(x => x.InstallationRequest).ThenInclude(x => x.Proposal).ThenInclude(x => x.Lines).AsSplitQuery().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null)
        {
            if (await db.RentalContracts.AnyAsync(x => x.Id == id, ct)) throw AccessDeniedException.OutsideScope();
            throw new NotFoundException("Không tìm thấy hợp đồng thuê.");
        }
        var proposal = row.InstallationJob.InstallationRequest.Proposal;
        var paper = await db.InstallationReports.Where(x => x.JobId == row.InstallationJobId && x.Approved == true).OrderByDescending(x => x.Revision).Select(x => x.PaperworkJson).FirstOrDefaultAsync(ct);
        return new(row.Id, row.InstallationJobId, row.FarmId, row.OwnerId, row.StartAt, row.EndAt, row.EffectiveStatus(now).ToString(), row.Revision,
            row.Devices.OrderBy(x => x.Id).Select(x => new RentalDeviceResponse(x.Id, x.SensorNodeId, x.UavId, x.GatewayId, x.Code, x.Name, x.InstallationLocation, x.ReturnedAt)).ToArray(),
            row.History.OrderBy(x => x.Id).Select(x => new RentalHistoryResponse(x.Id, x.Action, x.UserId, x.Note, x.CreatedAt, x.StartAt, x.EndAt)).ToArray(),
            proposal.Lines.OrderBy(x=>x.Id).Select(x=>new ProposalLineResponse(x.Id,x.SurveyZoneId,x.DeviceType,x.Quantity,x.InstallationLocation,x.PublicContentId,x.PriceRevision,x.MonthlyRentVnd,x.ProductName,x.EquipmentScope)).ToArray(),
            proposal.Lines.Any(x=>x.MonthlyRentVnd == null) ? null : proposal.Lines.Sum(x=>x.MonthlyRentVnd!.Value*x.Quantity)*proposal.RentalMonths,paper);
    }
    public async Task<int> CreateAsync(int jobId, int actorId, CreateRentalRequest request, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        var id = await CreateWithinAsync(jobId,actorId,request,now,ct);
        await transaction.CommitAsync(ct); return id;
    }
    internal async Task<int> CreateWithinAsync(int jobId,int actorId,CreateRentalRequest request,DateTimeOffset now,CancellationToken ct)
    {
        await LockAdminAsync(actorId, ct);
        var job = await db.InstallationJobs.FromSqlInterpolated($"SELECT * FROM installation_jobs WHERE id = {jobId} FOR UPDATE").SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy công việc lắp đặt.");
        if (job.Status != InstallationJobStatus.APPROVED) throw new ConflictException("Duyệt lắp đặt trước khi tạo hợp đồng thuê.");
        if (await db.RentalContracts.AnyAsync(x => x.InstallationJobId == jobId, ct)) throw new ConflictException("Công việc lắp đặt này đã có hợp đồng thuê.");
        var installation = await db.InstallationRequests.SingleAsync(x => x.Id == job.InstallationRequestId, ct);
        if (installation.SurveyZoneLinksJson is not null)
            throw new ConflictException("Hồ sơ này sử dụng hợp đồng điện tử và kích hoạt sau nghiệm thu, thanh toán.");
        var report = await db.InstallationReports.Include(x => x.Devices).Where(x => x.JobId == jobId).OrderByDescending(x => x.Revision).FirstAsync(ct);
        if (report.Approved != true || report.PaperworkJson is null && report.ConfirmedAt is null) throw new ConflictException("Cần minh chứng lắp đặt đã xác nhận và được duyệt.");
        if (request.StartAt != OperationalRules.RentalStart(report.CompletedAt ?? report.CreatedAt))
            throw new BusinessRuleException("Hợp đồng thuê phải bắt đầu lúc 0 giờ Việt Nam của ngày sau khi hoàn tất bàn giao lắp đặt.");
        var allocations = await db.InstallationDeviceAllocations.Where(x => x.JobId == jobId && x.ReleasedAt == null).ToArrayAsync(ct);
        if (allocations.Length == 0 || allocations.Length != report.Devices.Count) throw new ConflictException("Danh sách thiết bị lắp đặt không còn khớp với phương án đã duyệt.");
        var rental = new RentalContract { InstallationJobId = jobId, FarmId = installation.FarmId, OwnerId = installation.OwnerId,
            StartAt = request.StartAt, EndAt = request.EndAt, Status = RentalStatus.DRAFT, CreatedAt = now };
        foreach (var allocation in allocations)
        {
            var check = report.Devices.SingleOrDefault(x => x.ProposalLineId == allocation.ProposalLineId && x.SensorNodeId == allocation.SensorNodeId && x.UavId == allocation.UavId && x.GatewayId == allocation.GatewayId);
            if (check is null) throw new ConflictException("Báo cáo đã duyệt phải khớp với danh sách thiết bị được cấp.");
            rental.Devices.Add(new() { InstallationAllocationId = allocation.Id, SensorNodeId = allocation.SensorNodeId, UavId = allocation.UavId,
                GatewayId = allocation.GatewayId, Code = allocation.Code, Name = allocation.Name, InstallationLocation = check.InstallationLocation });
        }
        await EnsureEligibleAsync(rental, ct);
        History(rental, "CREATED", actorId, request.Note, now); db.RentalContracts.Add(rental);
        await db.SaveChangesAsync(ct); return rental.Id;
    }
    public async Task ChangeAsync(int id, int actorId, string action, int expectedRevision, string note, DateTimeOffset? agreedDate, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        await LockAdminAsync(actorId, ct);
        var rental = await db.RentalContracts.FromSqlInterpolated($"SELECT * FROM rental_contracts WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy hợp đồng thuê.");
        if (await db.Set<ElectronicRental>().AnyAsync(x => x.RentalContractId == id, ct))
            throw new ConflictException("Hợp đồng điện tử được quản lý theo quy trình kích hoạt dịch vụ.");
        await db.Entry(rental).Collection(x => x.Devices).LoadAsync(ct);
        if (rental.Revision != expectedRevision) throw new ConflictException("Hợp đồng thuê đã thay đổi. Vui lòng tải lại phiên bản mới nhất.");
        if (rental.Status == RentalStatus.ENDED) throw new ConflictException("Không thể thay đổi hợp đồng đã kết thúc.");
        if (action == "START_CONFIRMED")
        {
            if (rental.Status != RentalStatus.DRAFT || agreedDate is null) throw new ConflictException("Chỉ được đổi thời điểm bắt đầu đã thống nhất khi hợp đồng còn là bản nháp.");
            var agreement = await db.InstallationReports.Where(x => x.JobId == rental.InstallationJobId && x.Approved == true)
                .Select(x => new { Handover = x.CompletedAt ?? x.CreatedAt, x.Job.InstallationRequest.Proposal.RentalMonths }).SingleAsync(ct);
            var vietnam = TimeSpan.FromHours(7);
            if (agreedDate.Value.ToOffset(vietnam).Date < agreement.Handover.ToOffset(vietnam).Date)
                throw new BusinessRuleException("Hợp đồng thuê không thể bắt đầu trước ngày bàn giao lắp đặt.");
            var agreedEnd = agreedDate.Value.ToOffset(vietnam).AddMonths(agreement.RentalMonths ?? throw new ConflictException("Cần thời hạn thuê của hợp đồng cũ.")).ToUniversalTime();
            if (agreedEnd <= now) throw new BusinessRuleException("Thời hạn thuê đã thống nhất đã kết thúc.");
            rental.StartAt = agreedDate.Value; rental.EndAt = agreedEnd;
        }
        else if (action == "ACTIVATED")
        {
            if (rental.Status != RentalStatus.DRAFT || rental.StartAt > now || rental.EndAt <= now) throw new ConflictException("Chỉ được kích hoạt hợp đồng nháp trong thời hạn thuê đã thống nhất.");
            await EnsureEligibleAsync(rental, ct); rental.Status = RentalStatus.ACTIVE;
        }
        else if (action == "EXTENDED")
        {
            if (rental.Status is not (RentalStatus.ACTIVE or RentalStatus.EXPIRED) || agreedDate is null || agreedDate <= rental.EndAt || agreedDate <= now)
                throw new ConflictException("Hãy chọn ngày kết thúc mới muộn hơn ngày đã xác nhận để gia hạn hợp đồng đang hiệu lực hoặc đã hết hạn.");
            await EnsureEligibleAsync(rental, ct); rental.EndAt = agreedDate.Value; rental.WarnedForEndAt = null; rental.Status = RentalStatus.ACTIVE;
        }
        else if (action == "ENDED")
        {
            var uavs = rental.Devices.Where(x => x.ReturnedAt == null && x.UavId.HasValue).Select(x => x.UavId!.Value).ToArray();
            var gateways = rental.Devices.Where(x => x.ReturnedAt == null && x.GatewayId.HasValue).Select(x => x.GatewayId!.Value).ToArray();
            if (await db.Missions.AnyAsync(x => x.Status == MissionStatus.RUNNING &&
                (x.UavId.HasValue && uavs.Contains(x.UavId.Value) || x.GatewayId.HasValue && gateways.Contains(x.GatewayId.Value)), ct) ||
                await FlightReservation.Active(db, now).AnyAsync(x => gateways.Contains(x.GatewayId) || uavs.Contains(x.UavId), ct))
                throw new ConflictException("Hoàn tất các chuyến bay đang hoạt động trước khi ghi nhận thu hồi thiết bị.");
            var allocationIds = rental.Devices.Where(x => x.ReturnedAt == null).Select(x => x.InstallationAllocationId).ToArray();
            var allocations = await db.InstallationDeviceAllocations.Where(x => allocationIds.Contains(x.Id)).ToArrayAsync(ct);
            foreach (var device in rental.Devices.Where(x => x.ReturnedAt == null)) device.ReturnedAt = now;
            foreach (var allocation in allocations.Where(x => x.ReleasedAt == null)) allocation.ReleasedAt = now;
            rental.Status = RentalStatus.ENDED;
        }
        else throw new BusinessRuleException("Thao tác hợp đồng thuê không được hỗ trợ.");
        rental.Revision++; History(rental, action, actorId, note, now);
        var subject = action switch
        {
            "START_CONFIRMED" => "Đã xác nhận ngày bắt đầu thuê",
            "ACTIVATED" => "Đã kích hoạt hợp đồng thuê",
            "EXTENDED" => "Đã gia hạn hợp đồng thuê",
            "ENDED" => "Đã kết thúc hợp đồng thuê",
            _ => "Đã cập nhật hợp đồng thuê"
        };
        await NotifyAsync(rental, subject, now, ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
    }
    public async Task MonitorAsync(DateTimeOffset now, int warningDays, int batchSize, CancellationToken ct)
    {
        var warningAt = now.AddDays(warningDays);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        var starting = await db.RentalContracts.FromSqlInterpolated($"SELECT * FROM rental_contracts r WHERE status = 'DRAFT' AND start_at <= {now} AND end_at > {now} AND EXISTS (SELECT 1 FROM rental_history h WHERE h.contract_id = r.id AND h.action = 'START_CONFIRMED') ORDER BY id LIMIT {batchSize} FOR UPDATE SKIP LOCKED").ToArrayAsync(ct);
        foreach (var rental in starting)
        {
            await db.Entry(rental).Collection(x => x.Devices).LoadAsync(ct);
            await EnsureEligibleAsync(rental, ct);
            rental.Status = RentalStatus.ACTIVE; rental.Revision++;
            History(rental, "ACTIVATED", null, "Đã tự động kích hoạt vào thời điểm bắt đầu thuê đã thống nhất.", now);
            await NotifyAsync(rental, "Đã kích hoạt hợp đồng thuê", now, ct);
        }
        var due = await db.RentalContracts.FromSqlInterpolated($"""
            SELECT r.* FROM rental_contracts r
            WHERE r.status = 'ACTIVE' AND r.end_at <= {warningAt}
              AND (r.end_at <= {now} OR (r.warned_for_end_at IS DISTINCT FROM r.end_at
                   AND NOT EXISTS (SELECT 1 FROM electronic_rentals e WHERE e."RentalContractId" = r.id)))
            ORDER BY r.end_at, r.id LIMIT {batchSize} FOR UPDATE SKIP LOCKED
            """).ToArrayAsync(ct);
        foreach (var rental in due)
        {
            if (rental.EndAt <= now)
            {
                rental.Status = RentalStatus.EXPIRED; rental.Revision++;
                History(rental, "EXPIRED", null, "Thời hạn thuê đã kết thúc. Thiết bị vẫn được giữ cho đến khi ghi nhận thu hồi.", now);
                await NotifyAsync(rental, "Hợp đồng thuê đã hết hạn", now, ct);
            }
            else
            {
                rental.WarnedForEndAt = rental.EndAt;
                await NotifyAsync(rental, "Hợp đồng thuê sắp hết hạn", now, ct, $"Hợp đồng thuê #{rental.Id} sẽ hết hạn vào {rental.EndAt:O}.");
            }
        }
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
    }
    private async Task LockAdminAsync(int actorId, CancellationToken ct)
    {
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actorId} FOR UPDATE").ToArrayAsync(ct);
        if (!await db.UserRoles.AnyAsync(x => x.UserId == actorId && x.User.IsActive && x.Role.Name == RoleNames.FarmAdministrator, ct))
            throw new AccessDeniedException("Cần quyền quản trị viên.");
    }
    private async Task EnsureEligibleAsync(RentalContract rental, CancellationToken ct)
    {
        if (!await db.Farms.AnyAsync(x => x.Id == rental.FarmId && x.IsActive, ct) || !await FarmAccessQuery.AssignedFarmIds(db, rental.OwnerId).ContainsAsync(rental.FarmId, ct))
            throw new BusinessRuleException("Cần nông trại đang hoạt động và chủ nông trại hiện còn liên kết.");
        if (!rental.Devices.Any(x => x.ReturnedAt == null)) throw new BusinessRuleException("Các thiết bị thuê phải vẫn đang được cấp.");
        var ids = rental.Devices.Where(x => x.ReturnedAt == null).Select(x => x.InstallationAllocationId).ToArray();
        if (await db.InstallationDeviceAllocations.CountAsync(x => ids.Contains(x.Id) && x.ReleasedAt == null, ct) != ids.Length)
            throw new BusinessRuleException("Quyền giữ thiết bị không còn hiệu lực.");
        var sensors = rental.Devices.Where(x => x.ReturnedAt == null && x.SensorNodeId.HasValue).Select(x => x.SensorNodeId!.Value).ToArray();
        var uavs = rental.Devices.Where(x => x.ReturnedAt == null && x.UavId.HasValue).Select(x => x.UavId!.Value).ToArray();
        var gateways = rental.Devices.Where(x => x.ReturnedAt == null && x.GatewayId.HasValue).Select(x => x.GatewayId!.Value).ToArray();
        if (await db.SensorNodes.CountAsync(x => sensors.Contains(x.Id) && x.IsActive && x.Zone.FarmId == rental.FarmId, ct) != sensors.Length ||
            await db.Uavs.CountAsync(x => uavs.Contains(x.Id) && x.IsActive, ct) != uavs.Length || await db.Gateways.CountAsync(x => gateways.Contains(x.Id) && x.IsActive, ct) != gateways.Length)
            throw new BusinessRuleException("Thiết bị thuê phải đang hoạt động và cảm biến phải vẫn thuộc nông trại được phân công.");
    }
    private async Task NotifyAsync(RentalContract rental, string subject, DateTimeOffset now, CancellationToken ct, string? message = null)
    {
        message ??= $"Hợp đồng thuê #{rental.Id} của nông trại #{rental.FarmId} kết thúc vào {rental.EndAt:O} theo xác nhận.";
        if (await FarmAccessQuery.AssignedFarmIds(db, rental.OwnerId).ContainsAsync(rental.FarmId, ct)) await WorkflowNotifications.AddForUserAsync(db, rental.OwnerId, subject, message, now, ct);
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, subject, message, now, ct);
    }
    private static void History(RentalContract rental, string action, int? userId, string note, DateTimeOffset now) =>
        rental.History.Add(new() { Action = action, UserId = userId, Note = note.Trim(), CreatedAt = now, StartAt = rental.StartAt, EndAt = rental.EndAt });
}
