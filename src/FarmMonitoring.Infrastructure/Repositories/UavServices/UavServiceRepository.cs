using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.UavServices;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class UavServiceRepository(AppDbContext db) : IUavServiceRepository
{
    private Task<string[]> Roles(int actor, CancellationToken ct) => db.UserRoles.Where(x => x.UserId == actor && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
    private async Task Authorize(int actor, UavServiceRequest row, UavServiceAccess access, CancellationToken ct)
    {
        var roles = await Roles(actor, ct);
        var admin = roles.Contains(RoleNames.FarmAdministrator);
        var owner = roles.Contains(RoleNames.FarmOwner) && row.RequestedById == actor && await FarmAccessQuery.AssignedFarmIds(db, actor).ContainsAsync(row.FarmId, ct);
        var assigned = row.OperatorId == actor && (roles.Contains(RoleNames.Technician) || roles.Contains(RoleNames.FarmEngineer));
        var allowed = access switch { UavServiceAccess.Admin => admin, UavServiceAccess.Owner => owner, UavServiceAccess.Operator => assigned, _ => admin || owner || assigned };
        if (!allowed) throw AccessDeniedException.OutsideScope();
    }

    public async Task<int> CreateAsync(int actor, UavServiceRequest row, CancellationToken ct)
    {
        await Authorize(actor, row, UavServiceAccess.Owner, ct);
        if (!await db.Farms.AnyAsync(x => x.Id == row.FarmId && x.IsActive, ct)) throw new BusinessRuleException("Chọn nông trại đang hoạt động.");
        if (row.ZoneId is int zone && !await db.Zones.AnyAsync(x => x.Id == zone && x.FarmId == row.FarmId, ct)) throw new BusinessRuleException("Khu vực phải thuộc nông trại được yêu cầu.");
        db.Add(row); await db.SaveChangesAsync(ct); return row.Id;
    }

    public async Task<PagedResult<UavServiceSummary>> ListAsync(int actor, PageQuery query, CancellationToken ct)
    {
        var roles = await Roles(actor, ct);
        var admin = roles.Contains(RoleNames.FarmAdministrator);
        var owner = roles.Contains(RoleNames.FarmOwner);
        var op = roles.Contains(RoleNames.Technician) || roles.Contains(RoleNames.FarmEngineer);
        var farms = FarmAccessQuery.AssignedFarmIds(db, actor);
        var rows = db.Set<UavServiceRequest>().AsNoTracking().Where(x => admin || owner && x.RequestedById == actor && farms.Contains(x.FarmId) || op && x.OperatorId == actor);
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new UavServiceSummary(x.Id,x.FarmId,x.ZoneId,x.RequestedById,x.Type,x.Revision,x.Status,
                x.MissionId == null ? x.FlightStatus : db.Missions.Where(m => m.Id == x.MissionId).Select(m => m.Status.ToString()).First(),
                x.UploadStatus,x.AcceptanceStatus,x.DesiredStartAt,x.OperatorId,x.MissionId)).ToArrayAsync(ct);
        return new(items,count,query.Page,query.PageSize);
    }

    private IQueryable<UavServiceRequest> Graph() => db.Set<UavServiceRequest>().Include(x => x.Quotes).ThenInclude(x => x.Payment).Include(x => x.Videos).Include(x => x.History).AsSplitQuery();
    public async Task<UavServiceDetail> GetAsync(int actor,int id,DateTimeOffset now,CancellationToken ct)
    {
        var row = await Graph().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id,ct) ?? throw new NotFoundException("Không tìm thấy dịch vụ UAV.");
        await Authorize(actor,row,UavServiceAccess.Read,ct);
        var roles = await Roles(actor,ct);
        var quotes = row.Quotes.OrderBy(x => x.Version).Select(x => new UavQuoteView(x.Version,x.Scope,x.FlightMinutes,JsonSerializer.Deserialize<UavQuoteLine[]>(x.LinesJson)!,x.TotalVnd,x.CreatedAt,x.AcceptedAt,x.Payment != null)).ToArray();
        var current = quotes.LastOrDefault();
        var flight = row.MissionId is int mission ? (await db.Missions.Where(x => x.Id == mission).Select(x => x.Status).SingleAsync(ct)).ToString() : row.FlightStatus;
        var actions = new List<string>();
        if (roles.Contains(RoleNames.FarmAdministrator))
        {
            if (row.StartAt == null && current?.Paid != true) actions.Add("QUOTE");
            if (row.StartAt == null && current?.AcceptedAt != null)
            {
                if (current.TotalVnd > 0 && !current.Paid) actions.Add("PAYMENT");
                if (current.TotalVnd == 0 || current.Paid) actions.Add("SCHEDULE");
            }
        }
        if (actor == row.RequestedById && roles.Contains(RoleNames.FarmOwner))
        {
            if (current != null && current.AcceptedAt == null) actions.Add("ACCEPT_QUOTE");
            if (flight == "COMPLETED" && (row.Type == "SENSOR" || row.Videos.Any(x => x.RetainUntil > now)) && row.AcceptanceStatus != "ACCEPTED") actions.Add("ACCEPTANCE");
        }
        if (row.OperatorId == actor && (roles.Contains(RoleNames.Technician) || roles.Contains(RoleNames.FarmEngineer)))
        {
            if (row.Type == "VIDEO" && flight is "SCHEDULED" or "RUNNING") actions.Add("FLIGHT");
            if (row.Type != "SENSOR" && flight == "COMPLETED" && row.AcceptanceStatus != "ACCEPTED") actions.Add("UPLOAD");
        }
        return new(row.Id,row.FarmId,row.ZoneId,row.RequestedById,row.Type,row.Revision,row.Status,row.DesiredStartAt,row.DesiredEndAt,row.Notes,row.OperatorId,row.ScheduledById,row.CoveredContractId,row.CoverageReason,
            row.MissionId,row.UavId,row.GatewayId,row.StartAt,row.EndAt,flight,row.FlightNote,row.UploadStatus,row.AcceptanceStatus,row.AcceptanceReason,current,quotes,
            row.Videos.Select(x => new UavVideoView(x.Id,x.Name,x.Bytes,x.DurationSeconds,x.UploadedAt,x.RetainUntil,x.RetainUntil > now)).ToArray(),
            row.History.OrderBy(x => x.Id).Select(x => new UavHistoryView(x.Action,x.ActorId,x.At,x.Note)).ToArray(),actions.ToArray());
    }

    public async Task<T> WithAsync<T>(int actor,int id,UavServiceAccess access,Func<UavServiceRequest,Task<T>> change,CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db,ct);
        // Upload uses two transactions in one request; reload after the reservation lock.
        db.ChangeTracker.Clear();
        var row = await db.Set<UavServiceRequest>().FromSqlInterpolated($"SELECT * FROM uav_service_requests WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy dịch vụ UAV.");
        await Graph().Where(x => x.Id == id).LoadAsync(ct);
        await Authorize(actor,row,access,ct);
        var result = await change(row);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return result;
    }
    public async Task ValidateOperatorAsync(int actor,CancellationToken ct)
    {
        var roles = await Roles(actor,ct);
        if (!roles.Contains(RoleNames.Technician) && !roles.Contains(RoleNames.FarmEngineer)) throw new BusinessRuleException("Chọn kỹ thuật viên hoặc kỹ sư nông nghiệp đang hoạt động để vận hành.");
    }
    public async Task ValidateCoverageAsync(int contractId,UavServiceRequest row,DateTimeOffset end,CancellationToken ct)
    {
        if (!await db.RentalContracts.AnyAsync(x => x.Id == contractId && x.FarmId == row.FarmId && x.OwnerId == row.RequestedById && x.Status == RentalStatus.ACTIVE && x.StartAt <= row.DesiredStartAt && x.EndAt >= end,ct))
            throw new BusinessRuleException("Dịch vụ đi kèm cần hợp đồng đang có hiệu lực cho đúng chủ nông trại, nông trại và thời gian cung cấp dịch vụ.");
    }
    public async Task<UavOperator[]> OperatorsAsync(int actor,CancellationToken ct)
    {
        if (!(await Roles(actor,ct)).Contains(RoleNames.FarmAdministrator)) throw new AccessDeniedException("Cần quyền quản trị viên.");
        return await db.Users.Where(x => x.IsActive && x.UserRoles.Any(r => r.Role.Name == RoleNames.Technician || r.Role.Name == RoleNames.FarmEngineer)).OrderBy(x => x.FullName).Select(x => new UavOperator(x.Id,x.FullName)).ToArrayAsync(ct);
    }
}
