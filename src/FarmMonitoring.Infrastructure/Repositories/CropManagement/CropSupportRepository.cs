using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.CropSupport;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed partial class CropSupportRepository(AppDbContext db, IDeviceIncidentRepository incidents) : ICropSupportRepository
{
    public async Task<PagedResult<SupportingCropSeason>> SeasonsAsync(int id, int actorId, PageQuery query, CancellationToken ct)
    {
        var reports = db.CropConditionReports.Where(r => r.Id == id && r.EngineerId == actorId &&
            db.UserRoles.Any(role => role.UserId == actorId && role.User.IsActive && role.Role.Name == RoleNames.FarmEngineer));
        if (!await reports.AnyAsync(ct))
        {
            if (!await db.CropConditionReports.AnyAsync(r => r.Id == id, ct)) throw new NotFoundException("Không tìm thấy báo cáo tình trạng cây trồng.");
            throw new AccessDeniedException("Chỉ kỹ sư được phân công mới được xem các mùa vụ liên quan.");
        }
        var seasons = db.CropSeasons.Where(s => reports.Any(r => r.ReporterId == s.OwnerId && r.FarmId == s.FarmId &&
            (r.ZoneId == null || r.ZoneId == s.ZoneId)));
        var count = await seasons.CountAsync(ct);
        var items = await seasons.OrderByDescending(s => s.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(s => new SupportingCropSeason(s.Id, s.Name, s.Crop, s.StartDate, s.EndDate, s.Status.ToString())).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }

    public async Task<PagedResult<CropSensorReading>> ReadingsAsync(int id, int actorId, CropEvidenceQuery query, CancellationToken ct)
    {
        var report = await EvidenceReportAsync(id, actorId, ct);
        var (from, to) = CropObservationTime.Window(query, report.ObservedAt);
        var reports = (await ScopeAsync(actorId, ct)).Where(x => x.Id == id);
        if (!await reports.AnyAsync(ct))
        {
            if (await db.CropConditionReports.AnyAsync(x => x.Id == id, ct)) throw AccessDeniedException.OutsideScope();
            throw new NotFoundException("Không tìm thấy báo cáo tình trạng cây trồng.");
        }
        var rows = db.SensorReadings.AsNoTracking().Where(reading => reports.Any(report =>
            report.Sensors.Any(sensor => sensor.SensorChannelId == reading.SensorChannelId) &&
            reading.HistoricalFarmId == report.FarmId && reading.HistoricalOwnerId == report.ReporterId &&
            (report.ZoneId == null || reading.HistoricalZoneId == report.ZoneId)) &&
            reading.Purpose == SensorReadingPurpose.Operational && reading.HistoricalFarmId != null && reading.HistoricalZoneId != null);
        if (query.SensorChannelId is int channel) rows = rows.Where(x => x.SensorChannelId == channel);
        if (from.HasValue) rows = rows.Where(x => x.MeasuredAt >= from && x.MeasuredAt <= to);
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(x => x.MeasuredAt).ThenByDescending(x => x.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new CropSensorReading(x.Id, x.SensorChannelId, x.SensorChannel.ChannelCode, x.SensorChannel.SensorType.Unit,
                x.Value, x.MeasuredAt, x.IsValid, x.QualityStatus)).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }
    public async Task ApplyAsync(int id, int actorId, CropConsultationAction action, CropConsultationRequest? request,
        List<EvidenceImage> images, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var targetUser = action == CropConsultationAction.ASSIGNED ? request?.EngineerId ?? actorId : actorId;
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actorId} OR id = {targetUser} ORDER BY id FOR UPDATE").ToArrayAsync(ct);
        var reply = action is CropConsultationAction.OWNER_REPLIED or CropConsultationAction.FOLLOW_UP ||
            action == CropConsultationAction.REFERRED && request?.DeviceIncidentId != null;
        var assign = action == CropConsultationAction.ASSIGNED;
        var role = assign ? RoleNames.FarmAdministrator : reply ? RoleNames.FarmOwner : RoleNames.FarmEngineer;
        if (!await db.UserRoles.AnyAsync(x => x.UserId == actorId && x.User.IsActive && x.Role.Name == role, ct))
            throw new AccessDeniedException("Vai trò của bạn không được thực hiện thao tác hỗ trợ cây trồng này.");
        var row = await db.CropConditionReports.FromSqlInterpolated($"SELECT * FROM crop_condition_reports WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy báo cáo tình trạng cây trồng.");
        if (reply)
        {
            if (row.ReporterId != actorId || !await db.UserFarms.FromSqlInterpolated(
                $"SELECT * FROM user_farms WHERE user_id = {actorId} AND farm_id = {row.FarmId} FOR UPDATE").AnyAsync(ct))
                throw new AccessDeniedException("Chỉ người lập báo cáo còn quyền truy cập nông trại mới được phản hồi.");
        }
        else if (!assign && action != CropConsultationAction.CLAIMED && row.EngineerId != actorId)
            throw new AccessDeniedException("Chỉ kỹ sư được phân công mới được xử lý báo cáo này.");
        if (action != CropConsultationAction.CLAIMED && (request is null || request.ExpectedRevision != row.Revision))
            throw new ConflictException("Báo cáo đã thay đổi. Vui lòng tải lại phiên bản mới nhất.");
        switch (action)
        {
            case CropConsultationAction.ASSIGNED when row.Status == CropConditionStatus.NEW && row.EngineerId is null:
                if (!await db.UserRoles.AnyAsync(x => x.UserId == request!.EngineerId && x.User.IsActive && x.Role.Name == RoleNames.FarmEngineer, ct))
                    throw new BusinessRuleException("Chọn kỹ sư nông nghiệp đang hoạt động.");
                row.EngineerId = request!.EngineerId; row.Status = CropConditionStatus.IN_REVIEW;
                break;
            case CropConsultationAction.CLAIMED when row.Status == CropConditionStatus.NEW && row.EngineerId is null:
                row.EngineerId = actorId; row.Status = CropConditionStatus.IN_REVIEW;
                break;
            case CropConsultationAction.INFORMATION_REQUESTED when row.Status == CropConditionStatus.IN_REVIEW:
                row.Status = CropConditionStatus.AWAITING_INFORMATION;
                break;
            case CropConsultationAction.OWNER_REPLIED when row.Status == CropConditionStatus.AWAITING_INFORMATION:
                row.Status = CropConditionStatus.IN_REVIEW;
                break;
            case CropConsultationAction.RECOMMENDED when row.Status == CropConditionStatus.IN_REVIEW:
                break;
            case CropConsultationAction.RESOLVED when row.Status == CropConditionStatus.IN_REVIEW:
                row.Status = CropConditionStatus.RESOLVED;
                break;
            case CropConsultationAction.FOLLOW_UP when row.Status != CropConditionStatus.NEW:
                if (row.Status == CropConditionStatus.RESOLVED)
                {
                    if (request!.FollowUpType != "NOT_IMPROVED") throw new ConflictException("Với báo cáo đã đóng, có thể yêu cầu xem xét khi tình trạng chưa cải thiện. Chỉ kỹ sư phụ trách mới được mở lại.");
                    action = CropConsultationAction.REVIEW_REQUESTED;
                }
                else if (!await db.CropConsultationUpdates.AnyAsync(x => x.ReportId == id && x.Action == CropConsultationAction.RECOMMENDED, ct))
                    throw new ConflictException("Có thể theo dõi sau khi đã có khuyến nghị.");
                if (request!.CultivationActivityId is int activityId && !await LinkedActivities(row)
                    .AnyAsync(x => x.Id == activityId, ct))
                    throw new BusinessRuleException("Hoạt động phải thuộc mùa vụ liên kết do người lập báo cáo sở hữu.");
                break;
            case CropConsultationAction.REOPENED when row.Status == CropConditionStatus.RESOLVED:
                row.Status = CropConditionStatus.IN_REVIEW;
                break;
            case CropConsultationAction.REFERRED when row.Status is CropConditionStatus.IN_REVIEW or CropConditionStatus.AWAITING_INFORMATION:
                if (request!.DeviceIncidentId is int incidentId)
                {
                    if (!await db.CropConsultationUpdates.AnyAsync(x => x.ReportId == id && x.ReferralType == "DEVICE_INCIDENT", ct))
                        throw new ConflictException("Kỹ sư phải yêu cầu chuyển hỗ trợ thiết bị trước.");
                    var incident = await incidents.GetAsync(incidentId, actorId, ct);
                    if (incident.FarmId != row.FarmId) throw new BusinessRuleException("Sự cố phải thuộc nông trại của báo cáo.");
                    var node = await db.DeviceIncidents.Where(x => x.Id == incidentId)
                        .Select(x => x.InstallationSetupId != null ? x.InstallationSetup!.SensorNodeId :
                            x.RentalDeviceAssignment == null ? null : x.RentalDeviceAssignment.SensorNodeId).SingleAsync(ct);
                    if (incident.InstalledDevice?.ZoneId is int installedZoneId && row.ZoneId is int reportZoneId && installedZoneId != reportZoneId)
                        throw new BusinessRuleException("Thiết bị gặp sự cố phải thuộc khu vực của báo cáo.");
                    if (node is int nodeId && !await db.SensorNodes.AnyAsync(x => x.Id == nodeId &&
                        x.Zone.FarmId == row.FarmId && (row.ZoneId == null || x.ZoneId == row.ZoneId) &&
                        (!db.Set<CropConditionSensor>().Any(s => s.ReportId == id) || db.SensorChannels.Any(c => c.SensorNodeId == nodeId &&
                            db.Set<CropConditionSensor>().Any(s => s.ReportId == id && s.SensorChannelId == c.Id) &&
                            (incident.InstalledDevice == null || db.Set<InstallationChannelBinding>().Any(b => b.SensorChannelId == c.Id &&
                                db.DeviceIncidents.Any(i => i.Id == incidentId && i.InstallationSetupId == b.SetupId))))), ct))
                        throw new BusinessRuleException("Thiết bị gặp sự cố phải khớp với khu vực và các kênh đính kèm báo cáo.");
                }
                break;
            default:
                throw new ConflictException("Không được thực hiện thao tác này ở trạng thái báo cáo hiện tại.");
        }
        if (row.Revision == int.MaxValue) throw new ConflictException("Báo cáo đã đạt giới hạn số phiên bản.");
        row.Revision++;
        db.CropConsultationUpdates.Add(new() { ReportId = id, UserId = actorId, Action = action,
            Content = request?.Content.Trim() ?? "Kỹ sư đã tiếp nhận báo cáo.", RecommendSiteSurvey = request?.RecommendSiteSurvey ?? false,
            FollowUpType = request?.FollowUpType, CultivationActivityId = request?.CultivationActivityId,
            AssignedEngineerId = assign ? row.EngineerId : action == CropConsultationAction.CLAIMED ? actorId : null,
            ReferralType = request?.ReferralType, DeviceIncidentId = request?.DeviceIncidentId,
            CreatedAt = now, Images = images });
        var recipient = reply ? row.EngineerId : row.ReporterId;
        if (recipient is int userId && (reply
            ? await db.UserRoles.AnyAsync(x => x.UserId == userId && x.Role.Name == RoleNames.FarmEngineer, ct)
            : await FarmAccessQuery.AssignedFarmIds(db, userId).ContainsAsync(row.FarmId, ct)))
            await WorkflowNotifications.AddForUserAsync(db, userId, "Đã cập nhật hỗ trợ cây trồng",
                $"Báo cáo cây trồng #{id}: {action}. Mở báo cáo để xem cập nhật.", now, ct);
        if (assign && row.EngineerId is int assignedId)
            await WorkflowNotifications.AddForUserAsync(db, assignedId, "Đã phân công hỗ trợ cây trồng",
                $"Người dùng #{actorId} đã giao báo cáo cây trồng #{id} cho bạn.", now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
    private async Task<IQueryable<CropConditionReport>> ScopeAsync(int actor, CancellationToken ct)
    {
        var roles = await db.UserRoles.Where(x => x.UserId == actor && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
        var admin = roles.Contains(RoleNames.FarmAdministrator);
        var owner = roles.Contains(RoleNames.FarmOwner);
        var engineer = roles.Contains(RoleNames.FarmEngineer);
        if (!admin && !owner && !engineer) throw new AccessDeniedException("Bạn không có quyền truy cập yêu cầu hỗ trợ cây trồng này.");
        var farms = FarmAccessQuery.AssignedFarmIds(db, actor);
        return db.CropConditionReports.AsNoTracking().Where(x => admin ||
            owner && x.ReporterId == actor && farms.Contains(x.FarmId) ||
            engineer && (x.EngineerId == actor || x.EngineerId == null && x.Status == CropConditionStatus.NEW));
    }
    public async Task<PagedResult<CropConditionSummary>> ListAsync(int actorId, PageQuery query, CancellationToken ct)
    {
        var rows = await ScopeAsync(actorId, ct);
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new CropConditionSummary(x.Id, x.FarmId, x.ZoneId, x.Crop, x.Description, x.ReportedAt,
                x.Status.ToString(), x.ReporterId, x.EngineerId, x.Revision, x.CropSeasonId, x.ObservedAt)).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }
    public async Task<CropConditionDetail> GetAsync(int id, int actorId, CancellationToken ct)
    {
        var rows = await ScopeAsync(actorId, ct);
        var row = await rows.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null)
        {
            if (await db.CropConditionReports.AnyAsync(x => x.Id == id, ct)) throw AccessDeniedException.OutsideScope();
            throw new NotFoundException("Không tìm thấy báo cáo tình trạng cây trồng.");
        }
        var roles = await db.UserRoles.Where(x => x.UserId == actorId && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
        var evidence = roles.Contains(RoleNames.FarmAdministrator) || row.EngineerId == actorId && roles.Contains(RoleNames.FarmEngineer)
            || row.ReporterId == actorId && roles.Contains(RoleNames.FarmOwner);
        if (!evidence) return new(row.Id, row.FarmId, row.ZoneId, row.Crop, row.Description, row.ReportedAt,
            row.Status.ToString(), row.ReporterId, row.EngineerId, row.Revision, [], [], [], row.CropSeasonId, row.ObservedAt,
            AllowedActions: ["claim"]);
        row = await rows.Include(x => x.Images).Include(x => x.Sensors)
            .Include(x => x.Updates.OrderByDescending(u => u.Id).Take(20)).ThenInclude(x => x.Images)
            .AsSplitQuery().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null)
        {
            if (await db.CropConditionReports.AnyAsync(x => x.Id == id, ct)) throw AccessDeniedException.OutsideScope();
            throw new NotFoundException("Không tìm thấy báo cáo tình trạng cây trồng.");
        }
        var linked = await LinkedSeasons(row).Select(s => new SupportingCropSeason(s.Id, s.Name, s.Crop, s.StartDate, s.EndDate, s.Status.ToString())).SingleOrDefaultAsync(ct);
        var historyCount = await db.CropConsultationUpdates.CountAsync(x => x.ReportId == id, ct);
        return new(row.Id, row.FarmId, row.ZoneId, row.Crop, row.Description, row.ReportedAt, row.Status.ToString(),
            row.ReporterId, row.EngineerId, row.Revision, row.Sensors.Select(x => x.SensorChannelId).Order().ToArray(),
            EvidenceImages.Encode(row.Images), row.Updates.OrderBy(x => x.Id).Select(UpdateDetail).ToArray(),
            row.CropSeasonId, row.ObservedAt, linked, true, await AllowedActionsAsync(row, actorId, roles, ct), historyCount);
    }
    public async Task<int> CreateAsync(int actorId, CreateCropConditionRequest request, List<EvidenceImage> images, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actorId} FOR UPDATE").ToArrayAsync(ct);
        if (!await db.UserRoles.AnyAsync(x => x.UserId == actorId && x.User.IsActive && x.Role.Name == RoleNames.FarmOwner, ct))
            throw new AccessDeniedException("Cần quyền chủ nông trại.");
        if (!await FarmAccessQuery.AssignedFarmIds(db, actorId).ContainsAsync(request.FarmId, ct))
            throw AccessDeniedException.OutsideScope();
        if (!await db.UserFarms.FromSqlInterpolated($"SELECT * FROM user_farms WHERE user_id = {actorId} AND farm_id = {request.FarmId} FOR UPDATE").AnyAsync(ct))
            throw AccessDeniedException.OutsideScope();
        var crop = request.Crop.Trim();
        if (request.CropSeasonId is int seasonId)
        {
            var season = await db.CropSeasons.FromSqlInterpolated($"SELECT * FROM crop_seasons WHERE id = {seasonId} FOR UPDATE")
                .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy mùa vụ.");
            if (season.OwnerId != actorId) throw AccessDeniedException.OutsideScope();
            if (season.FarmId != request.FarmId || season.ZoneId != request.ZoneId || season.Crop != crop)
                throw new BusinessRuleException("Nông trại, khu vực và cây trồng phải khớp với mùa vụ đã chọn.");
            crop = season.Crop;
        }
        if (await FarmAccessQuery.AwaitingActivation(db, actorId, now).ContainsAsync(request.FarmId, ct))
            throw new BusinessRuleException("Hợp đồng chưa kích hoạt. Bạn có thể gửi yêu cầu sau khi kích hoạt.");
        if (!await db.Farms.AnyAsync(x => x.Id == request.FarmId && x.IsActive, ct))
            throw new BusinessRuleException("Cần một nông trại đang hoạt động.");
        if (request.ZoneId is int zone && !await db.Zones.AnyAsync(x => x.Id == zone && x.FarmId == request.FarmId, ct))
            throw new BusinessRuleException("Khu vực đã chọn phải thuộc nông trại này.");
        var sensorIds = request.SensorChannelIds ?? [];
        if (await db.SensorChannels.CountAsync(x => sensorIds.Contains(x.Id) && x.SensorNode.Zone.FarmId == request.FarmId &&
            (request.ZoneId == null || x.SensorNode.ZoneId == request.ZoneId), ct) != sensorIds.Length)
            throw new BusinessRuleException("Các kênh cảm biến phải thuộc nông trại và khu vực đã chọn.");
        var row = new CropConditionReport { FarmId = request.FarmId, ZoneId = request.ZoneId, ReporterId = actorId,
            Crop = crop, CropSeasonId = request.CropSeasonId, ObservedAt = CropObservationTime.Parse(request.ObservedAt),
            Description = request.Description.Trim(), ReportedAt = now, Images = images,
            Sensors = sensorIds.Select(id => new CropConditionSensor { SensorChannelId = id }).ToList(),
            Updates = [new CropConsultationUpdate { UserId = actorId, Action = CropConsultationAction.SUBMITTED,
                Content = request.Description.Trim(), CreatedAt = now }] };
        db.CropConditionReports.Add(row);
        await db.SaveChangesAsync(ct);
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmEngineer, "Đã báo cáo tình trạng cây trồng",
            $"Báo cáo tình trạng cây trồng #{row.Id} tại nông trại #{row.FarmId} đang chờ xem xét.", now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return row.Id;
    }
}
