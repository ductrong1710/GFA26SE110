using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed class DeviceIncidentRepository(AppDbContext db) : IDeviceIncidentRepository
{
    private async Task<IQueryable<DeviceIncident>> ScopeAsync(int actor, CancellationToken ct)
    {
        var roles = await db.UserRoles.Where(x => x.UserId == actor && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
        var admin = roles.Contains(RoleNames.FarmAdministrator);
        if (!admin && !roles.Contains(RoleNames.FarmOwner)) throw new AccessDeniedException("Bạn không có quyền truy cập sự cố thiết bị này.");
        var farms = FarmAccessQuery.AssignedFarmIds(db, actor);
        return db.DeviceIncidents.AsNoTracking().Where(x => admin || x.ReporterId == actor && farms.Contains(x.FarmId));
    }
    public async Task<PagedResult<DeviceIncidentSummary>> ListAsync(int actorId, PageQuery query, CancellationToken ct)
    {
        var rows = await ScopeAsync(actorId, ct);
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new DeviceIncidentSummary(x.Id, x.FarmId, x.RentalDeviceAssignmentId, x.DeviceCode, x.Description, x.ReportedAt, x.Status.ToString(), x.MissionId)).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }
    public async Task<DeviceIncidentDetail> GetAsync(int id, int actorId, CancellationToken ct)
    {
        var rows = await ScopeAsync(actorId, ct);
        var row = await rows.Include(x => x.Images).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null)
        {
            if (await db.DeviceIncidents.AnyAsync(x => x.Id == id, ct)) throw AccessDeniedException.OutsideScope();
            throw new NotFoundException("Không tìm thấy sự cố thiết bị.");
        }
        var jobId = await db.ServiceJobs.Where(x => x.IncidentId == id).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);
        var device = row.InstallationSetupId is null ? null : await ReportableRentalEquipment.IncidentDeviceAsync(db, row.Id, ct);
        return new(row.Id, row.FarmId, row.RentalDeviceAssignmentId, row.DeviceCode, row.Description, row.ReportedAt, row.Status.ToString(), row.MissionId, row.ReporterId, EvidenceImages.Encode(row.Images), jobId, device,
            row.ReportedZoneId, row.DetectedAt, row.SymptomCode, row.ReportedImpact);
    }
    public async Task<PagedResult<EligibleIncidentAssignment>> EligibleAssignmentsAsync(int id, PageQuery query, CancellationToken ct)
    {
        var incident = await db.DeviceIncidents.Where(x => x.Id == id)
            .Select(x => new
            {
                x.FarmId,
                NeedsAssignment = x.Status == DeviceIncidentStatus.OPEN && x.RentalDeviceAssignmentId == null &&
                    x.ElectronicRentalId == null && !db.ServiceJobs.Any(job => job.IncidentId == x.Id)
            })
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy sự cố thiết bị.");
        if (!incident.NeedsAssignment) return new([], 0, query.Page, query.PageSize);

        var eligible = ReportableRentalEquipment.EligibleServiceAssignments(db, incident.FarmId);
        var count = await eligible.CountAsync(ct);
        var items = await eligible.OrderBy(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new EligibleIncidentAssignment(x.Id, x.Code, x.Name)).ToArrayAsync(ct);
        return new(items, count, query.Page, query.PageSize);
    }

    public async Task<PagedResult<ReportableContract>> ReportableContractsAsync(int actorId, PageQuery query, DateTimeOffset now, CancellationToken ct)
    {
        var electronic = FarmAccessQuery.ActiveElectronicRentals(db, new FarmAccessScope(actorId, false), now);
        var legacy = ReportableRentalEquipment.LegacyContracts(db, actorId);
        var devices = ReportableRentalEquipment.UnclaimedLegacyDevices(db);
        var contracts = db.RentalContracts.AsNoTracking().Where(c => electronic.Any(x => x.RentalContractId == c.Id) ||
            legacy.Any(x => x.Id == c.Id) && devices.Any(x => x.ContractId == c.Id));
        var count = await contracts.CountAsync(ct);
        var rows = await contracts.OrderByDescending(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(x => new ReportableContract(x.Id, x.FarmId, x.InstallationJob.InstallationRequest.Farm.Name, x.Status.ToString(),
                electronic.Where(r => r.RentalContractId == x.Id).Select(r => (int?)r.Id).FirstOrDefault())).ToArrayAsync(ct);
        return new(rows, count, query.Page, query.PageSize);
    }

    public async Task<ReportableContractDevices> ReportableDevicesAsync(int actorId, int contractId, DateTimeOffset now, CancellationToken ct)
    {
        var electronic = await FarmAccessQuery.ActiveElectronicRentals(db, new FarmAccessScope(actorId, false), now)
            .Where(x => x.RentalContractId == contractId).Select(x => new { x.Id, x.RentalContract!.FarmId }).SingleOrDefaultAsync(ct);
        if (electronic is not null)
        {
            var devices = await ReportableRentalEquipment.ElectronicDevices(db, actorId, contractId, now)
                .OrderBy(x => x.ZoneId).ThenBy(x => x.StockSerialId).Select(x => x.Device).ToArrayAsync(ct);
            return new(electronic.FarmId, electronic.Id, devices);
        }

        var contract = await ReportableRentalEquipment.LegacyContracts(db, actorId).Where(x => x.Id == contractId)
            .Select(x => new { x.FarmId, FarmName = x.InstallationJob.InstallationRequest.Farm.Name }).SingleOrDefaultAsync(ct)
            ?? throw new AccessDeniedException("Bạn không có quyền báo sự cố theo hợp đồng này.");
        var legacy = await ReportableRentalEquipment.UnclaimedLegacyDevices(db).Where(x => x.ContractId == contractId)
            .OrderBy(x => x.Id).Select(x => new ReportableDevice(x.Id, x.Name, null, x.Code, "", contract.FarmId, contract.FarmName,
                null, null, "LEGACY", x.UavId, x.GatewayId, x.SensorNodeId, x.InstallationLocation)).ToArrayAsync(ct);
        return new(contract.FarmId, null, legacy);
    }

    public async Task<(int Id, bool Created)> CreateAsync(int actorId, CreateDeviceIncidentRequest request, List<EvidenceImage> images,
        string? payloadHash, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {actorId} FOR UPDATE").ToArrayAsync(ct);
        if (!await db.UserRoles.AnyAsync(x => x.UserId == actorId && x.User.IsActive && x.Role.Name == RoleNames.FarmOwner, ct))
            throw new AccessDeniedException("Cần quyền chủ nông trại.");
        var row = await ResolveReportSourceAsync(actorId, request, now, ct);
        if (request.ReportedZoneId is int observedZone &&
            !await db.Zones.AnyAsync(z => z.Id == observedZone && z.FarmId == row.FarmId, ct))
            throw new BusinessRuleException("Khu vực quan sát phải thuộc nông trại của sự cố.");

        if (request.ClientRequestId is not null)
        {
            var previous = await db.DeviceIncidents.Where(x => x.ReporterId == actorId && x.ClientRequestId == request.ClientRequestId)
                .Select(x => new { x.Id, x.FarmId, x.PayloadHash }).SingleOrDefaultAsync(ct);
            if (previous is not null)
            {
                if (previous.FarmId != row.FarmId && !await FarmAccessQuery.AssignedFarmIds(db, actorId).ContainsAsync(previous.FarmId, ct))
                    throw AccessDeniedException.OutsideScope();
                if (previous.FarmId != row.FarmId || previous.PayloadHash != payloadHash)
                    throw new ConflictException("Khóa gửi đã được dùng cho nội dung báo sự cố khác.");
                await transaction.CommitAsync(ct);
                return (previous.Id, false);
            }
        }
        row.ClientRequestId = request.ClientRequestId;
        row.PayloadHash = payloadHash;
        row.ReporterId = actorId;
        row.ReportedAt = now;
        row.Description = request.Description;
        row.MissionId = request.MissionId;
        row.Images = images;
        row.ReportedZoneId = request.ReportedZoneId;
        row.DetectedAt = request.DetectedAt;
        row.SymptomCode = request.SymptomCode;
        row.ReportedImpact = request.ReportedImpact;
        db.DeviceIncidents.Add(row);
        await db.SaveChangesAsync(ct);

        var unidentified = row.RentalDeviceAssignmentId is null && row.InstallationSetupId is null;
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator,
            unidentified ? "Đã báo sự cố dữ liệu thiết bị" : "Đã báo sự cố thiết bị",
            unidentified ? $"Sự cố #{row.Id} tại nông trại #{row.FarmId} cần xác định thiết bị."
                : $"Sự cố #{row.Id} của thiết bị {row.DeviceCode} tại nông trại #{row.FarmId}.", now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (row.Id, true);
    }

    private async Task<DeviceIncident> ResolveReportSourceAsync(int actorId, CreateDeviceIncidentRequest request,
        DateTimeOffset now, CancellationToken ct)
    {
        if (request.RentalContractId is int contractId && request.StockSerialId is int serialId)
        {
            var rentals = FarmAccessQuery.ActiveElectronicRentals(db, new FarmAccessScope(actorId, false), now);
            if (!await rentals.AnyAsync(x => x.RentalContractId == contractId, ct))
                throw new AccessDeniedException("Bạn không có quyền báo sự cố theo hợp đồng này.");
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM rental_contracts WHERE id = {contractId} FOR UPDATE", ct);
            var device = await ReportableRentalEquipment.ElectronicDevices(db, actorId, contractId, now)
                .SingleOrDefaultAsync(x => x.StockSerialId == serialId, ct);
            if (device is null || request.FarmId is int farm && farm != device.FarmId || request.ZoneId is int zone && zone != device.ZoneId)
                throw new BusinessRuleException("Thiết bị không thuộc phạm vi thuê của hợp đồng này.");
            await EnsureMissionAsync(request.MissionId, actorId, device.FarmId, device.Device.UavId, device.Device.GatewayId, device.Device.SensorNodeId, ct);
            return new DeviceIncident
            {
                FarmId = device.FarmId, ElectronicRentalId = device.ElectronicRentalId, InstallationSetupId = device.SetupId,
                InstalledZoneId = device.ZoneId, DeviceCode = device.Device.Serial
            };
        }
        if (!request.RentalDeviceAssignmentId.HasValue)
        {
            if (request.FarmId is not int farmId || !await FarmAccessQuery.AssignedFarmIds(db, actorId).ContainsAsync(farmId, ct))
                throw new AccessDeniedException("Vui lòng chọn nông trại của bạn.");
            if (await FarmAccessQuery.AwaitingActivation(db, actorId, now).ContainsAsync(farmId, ct))
                throw new BusinessRuleException("Hợp đồng chưa kích hoạt. Bạn có thể gửi yêu cầu sau khi kích hoạt.");
            if (!await db.Farms.AnyAsync(x => x.Id == farmId && x.IsActive, ct))
                throw new BusinessRuleException("Nông trại phải đang hoạt động.");
            if (request.MissionId is int missionId &&
                !await db.Missions.AnyAsync(x => x.Id == missionId && x.CreatedByUserId == actorId && x.FarmId == farmId, ct))
                throw new BusinessRuleException("Nhiệm vụ phải thuộc nông trại này.");
            return new DeviceIncident { FarmId = farmId };
        }
        var assignment = await db.RentalDeviceAssignments.AsNoTracking().Include(x => x.Contract).SingleOrDefaultAsync(x => x.Id == request.RentalDeviceAssignmentId, ct)
            ?? throw new NotFoundException("Không tìm thấy thiết bị được cấp theo hợp đồng thuê.");
        var rental = assignment.Contract;
        if (rental.OwnerId != actorId || request.FarmId is int suppliedFarm && suppliedFarm != rental.FarmId ||
            !await FarmAccessQuery.AssignedFarmIds(db, actorId).ContainsAsync(rental.FarmId, ct))
            throw AccessDeniedException.OutsideScope();
        if (!await ReportableRentalEquipment.LegacyContracts(db, actorId).AnyAsync(x => x.Id == rental.Id, ct) ||
            !await ReportableRentalEquipment.UnclaimedLegacyDevices(db).AnyAsync(x => x.Id == assignment.Id, ct))
            throw new BusinessRuleException("Thiết bị không còn đủ điều kiện báo sự cố qua hợp đồng này.");
        await EnsureMissionAsync(request.MissionId, actorId, rental.FarmId, assignment.UavId, assignment.GatewayId, assignment.SensorNodeId, ct);
        return new DeviceIncident { FarmId = rental.FarmId, RentalDeviceAssignmentId = assignment.Id, DeviceCode = assignment.Code };
    }

    private async Task EnsureMissionAsync(int? missionId, int actorId, int farmId, int? uavId, int? gatewayId, int? nodeId, CancellationToken ct)
    {
        if (missionId.HasValue && !await db.Missions.AnyAsync(x => x.Id == missionId && x.CreatedByUserId == actorId && x.FarmId == farmId &&
            (uavId != null && x.UavId == uavId || gatewayId != null && x.GatewayId == gatewayId ||
             nodeId != null && x.Targets.Any(t => t.SensorNodeId == nodeId)), ct))
            throw new BusinessRuleException("Nhiệm vụ liên kết phải thuộc cùng nông trại và có sử dụng thiết bị này.");
    }
}
