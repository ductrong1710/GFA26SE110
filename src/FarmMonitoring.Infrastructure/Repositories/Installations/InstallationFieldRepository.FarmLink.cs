using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    private static bool CanLinkFarm(Scope scope, Layout layout) =>
        scope.Technician && scope.Expansion is null && scope.Crop is null && scope.Request.RentalSupplementId is null &&
        scope.Request.Proposal?.ApprovedRentalFarmJson is not null && layout.Survey is not null &&
        layout.Lines.Any(l => l.ZoneId is null && l.DeploymentRole == "UAV") &&
        layout.Lines.Any(l => l.ZoneId is null && l.DeploymentRole == "UAV_GATEWAY");

    private async Task UnmountFailedEquipmentAsync(int jobId, InstallationDeviceSetup failed, int actor,
        DateTimeOffset now, CancellationToken ct)
    {
        var pi = await db.Gateways.SingleOrDefaultAsync(g => g.UavId != null &&
            (g.Id == failed.GatewayId || g.UavId == failed.UavId) &&
            Setups.Any(s => s.StockSerial.Report.JobId == jobId && s.ReleasedAt == null && s.GatewayId == g.Id), ct);
        if (pi is null) return;
        await RequireFreeMountAsync(pi.Id, pi.UavId!.Value, now, ct);
        if (EquipmentService.ApplyUavAssignment(pi, null, actor, now) is { } history) db.Add(history);
        foreach (var config in await Configurations.Where(c => c.JobId == jobId && c.SupersededAt == null &&
            c.Registration.UavGatewayId == pi.Id).ToArrayAsync(ct)) config.SupersededAt = now;
    }

    private async Task RequireFreeMountAsync(int piId, int uavId, DateTimeOffset now, CancellationToken ct)
    {
        if (await FlightReservation.Active(db, now).AnyAsync(x => x.GatewayId == piId || x.UavId == uavId, ct) ||
            await db.Missions.AnyAsync(x => (x.GatewayId == piId || x.UavId == uavId) &&
                (x.Status == MissionStatus.SCHEDULED || x.Status == MissionStatus.RUNNING), ct))
            throw new ConflictException("UAV hoặc bộ thu đang được giữ cho lượt bay.");
    }

    // Caller holds the catalog, flight and job locks. Both identities and the mount commit together.
    private async Task LinkFarmAsync(Scope scope, FieldUavAssignment input, int actor, DateTimeOffset now, CancellationToken ct)
    {
        var jobId = scope.Job.Id;
        var layout = await LayoutAsync(scope, ct);
        if (!CanLinkFarm(scope, layout)) throw new ConflictException("Công việc không có cặp thiết bị cấp nông trại.");
        var trip = await LatestTripAsync(jobId, ct);
        var draft = Draft(trip.ReportDraftJson);
        layout = WithActualGeometry(layout, draft?.Geometry ?? (await LatestSnapshotAsync(jobId, ct))?.ActualGeometry);
        if (input.Notes?.Length > 2000 || (input.Latitude.HasValue || input.Longitude.HasValue) &&
            (Coordinate(input.Latitude) is not decimal lat || Coordinate(input.Longitude) is not decimal lng ||
            lat is < -90 or > 90 || lng is < -180 or > 180 || layout.Farm is null ||
            !BoundaryGeometry.Covers(layout.Farm, lat, lng)))
            throw new ValidationException("Kiểm tra điểm cất/hạ cánh trong ranh giới nông trại và ghi chú tối đa 2.000 ký tự.");

        var issued = await ApprovedSerials(jobId).Include(s => s.Device).Where(s =>
            (s.Id == input.UavSerialId || s.Id == input.UavGatewaySerialId) && s.ProposalLineId != null &&
            s.ReleasedAt == null && s.FieldUnavailableAt == null && s.Device.Status == InventoryDeviceStatus.Issued &&
            !Faults.Any(f => f.StockSerialId == s.Id)).ToArrayAsync(ct);
        InstallationStockSerial SelectMain(int id, string role) =>
            issued.SingleOrDefault(s => s.Id == id && layout.Lines.Any(l => l.Id == s.LineKey && l.ZoneId is null &&
                l.TypeId == s.Device.ProductId && l.DeploymentRole == role))
            ?? throw new ConflictException("Chỉ chọn UAV và bộ thu chính đã cấp cho công việc này.");
        var aircraft = SelectMain(input.UavSerialId, "UAV");
        var receiver = SelectMain(input.UavGatewaySerialId, "UAV_GATEWAY");
        var uavSerial = aircraft.Device.DeviceCode;
        var piSerial = receiver.Device.DeviceCode;
        var uavCode = $"MF01-UAV-{aircraft.InventoryDeviceId}";
        var piCode = $"MF01-PI-{receiver.InventoryDeviceId}";
        var uavs = await db.Uavs.Where(u => u.SerialNumber == uavSerial || u.Code == uavCode).ToArrayAsync(ct);
        var pis = await db.Gateways.Where(g => g.SerialNumber == piSerial || g.Code == piCode).ToArrayAsync(ct);
        if (uavs.Length > 1 || pis.Length > 1 || uavs.Any(u => !u.IsActive || u.SerialNumber != uavSerial) ||
            pis.Any(g => !g.IsActive || g.SerialNumber != piSerial || g.GatewayType != GatewayTypes.Uav) ||
            await db.Uavs.AnyAsync(u => u.SerialNumber == piSerial, ct) || await db.Gateways.AnyAsync(g => g.SerialNumber == uavSerial, ct))
            throw new ConflictException("Danh tính thiết bị bị trùng, sai loại hoặc đã ngừng hoạt động. Liên hệ bộ phận kỹ thuật.");

        var uav = uavs.SingleOrDefault() ?? new Uav { Code = uavCode, SerialNumber = uavSerial,
            Name = uavSerial, Status = "OFFLINE", CreatedAt = now };
        var pi = pis.SingleOrDefault() ?? new Gateway { Code = piCode, SerialNumber = piSerial,
            Name = piSerial, Status = "OFFLINE", CreatedAt = now, GatewayType = GatewayTypes.Uav };
        if (uav.Id == 0) db.Uavs.Add(uav);
        if (pi.Id == 0) db.Gateways.Add(pi);
        await db.SaveChangesAsync(ct);

        var current = await Setups.Where(s => s.ReleasedAt == null && s.StockSerial.Report.JobId == jobId &&
            s.EquipmentScope == "FARM").ToArrayAsync(ct);
        if (current.Any(s => s.StockSerialId != aircraft.Id && s.StockSerialId != receiver.Id))
            throw new ConflictException("Đã xác nhận cặp khác. Hãy xử lý thay thế thiết bị trước.");
        if (pi.UavId.HasValue && pi.UavId != uav.Id ||
            await db.Gateways.AnyAsync(g => g.UavId == uav.Id && g.Id != pi.Id && g.IsActive, ct) ||
            await Setups.AnyAsync(s => s.ReleasedAt == null && (s.UavId == uav.Id || s.GatewayId == pi.Id) &&
                s.StockSerial.Report.JobId != jobId, ct) ||
            await db.InstallationDeviceAllocations.AnyAsync(a => a.ReleasedAt == null &&
                (a.UavId == uav.Id || a.GatewayId == pi.Id), ct))
            throw new ConflictException("Thiết bị đang được gắn hoặc cấp cho một cặp khác.");
        await RequireFreeMountAsync(pi.Id, uav.Id, now, ct);

        InstallationDeviceSetup Setup(int id, int? uavId, int? gatewayId)
        {
            var saved = current.SingleOrDefault(s => s.StockSerialId == id);
            if (saved is not null)
            {
                if (saved.UavId != uavId || saved.GatewayId != gatewayId)
                    throw new ConflictException("Liên kết đã lưu không khớp serial trong kho.");
                return saved;
            }
            var setup = new InstallationDeviceSetup { StockSerialId = id, TripId = trip.Id, EquipmentScope = "FARM",
                FarmId = scope.Request.FarmId, UavId = uavId, GatewayId = gatewayId,
                ConfirmedByUserId = actor, ConfiguredAt = now, Notes = "" };
            Setups.Add(setup);
            return setup;
        }
        var point = Setup(aircraft.Id, uav.Id, null);
        Setup(receiver.Id, null, pi.Id);
        if (EquipmentService.ApplyUavAssignment(pi, uav.Id, actor, now) is { } history) db.Add(history);
        if (input.Latitude.HasValue)
        {
            point.Latitude = Coordinate(input.Latitude);
            point.Longitude = Coordinate(input.Longitude);
        }
        if (input.Notes is not null) point.Notes = input.Notes.Trim();
        point.ConfirmedByUserId = actor;
        point.ConfiguredAt = now;
        scope.Job.Revision++;
        await db.SaveChangesAsync(ct);
        if (draft?.Report.Wiring is { Length: > 0 } wiring)
        {
            var issues = await PrepareWiringAsync(jobId, actor, scope.Job.Revision, wiring, now, ct);
            var saved = await Trips.SingleAsync(t => t.Id == trip.Id, ct);
            saved.ReportDraftJson = Write(draft with { SetupIssues = issues });
            await db.SaveChangesAsync(ct);
        }
    }
}
