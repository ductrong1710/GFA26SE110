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
        if (pi is null)
        {
            if (failed.EquipmentScope == "FARM" && failed.GatewayId is int receiverId)
                foreach (var row in await Configurations.Where(c => c.JobId == jobId && c.SupersededAt == null &&
                    c.Registration.UavGatewayId == receiverId).ToArrayAsync(ct)) row.SupersededAt = now;
            return;
        }
        await RequireFreeMountAsync(pi.Id, pi.UavId!.Value, now, ct);
        if (EquipmentService.ApplyUavAssignment(pi, null, actor, now) is { } history) db.Add(history);
        foreach (var config in await Configurations.Where(c => c.JobId == jobId && c.SupersededAt == null &&
            c.Registration.UavGatewayId == pi.Id).ToArrayAsync(ct)) config.SupersededAt = now;
    }

    private async Task RequireFreeMountAsync(int piId, int? uavId, DateTimeOffset now, CancellationToken ct)
    {
        if (await FlightReservation.Active(db, now).AnyAsync(x => x.GatewayId == piId || uavId != null && x.UavId == uavId, ct) ||
            await db.Missions.AnyAsync(x => (x.GatewayId == piId || uavId != null && x.UavId == uavId) &&
                (x.Status == MissionStatus.SCHEDULED || x.Status == MissionStatus.RUNNING), ct))
            throw new ConflictException("UAV hoặc bộ thu đang được giữ cho lượt bay.");
    }

    // Caller holds the catalog, flight and job locks. Pi confirmation never creates or modifies an aircraft.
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
        if (input.ConfirmPiOnly && (!input.ConfirmFarm || input.UavSerialId != null || input.Latitude.HasValue ||
            input.Longitude.HasValue || input.Notes != null) || !input.ConfirmPiOnly && input.UavSerialId is not > 0)
            throw new ValidationException("Xác nhận riêng Raspberry Pi hoặc chọn đủ cặp thiết bị để ghép.");
        var receiver = SelectMain(input.UavGatewaySerialId, "UAV_GATEWAY");
        var piSerial = receiver.Device.DeviceCode;
        var piCode = $"MF01-PI-{receiver.InventoryDeviceId}";
        var pis = await db.Gateways.Where(g => g.SerialNumber == piSerial || g.Code == piCode).ToArrayAsync(ct);
        if (pis.Length > 1 || pis.Any(g => !g.IsActive || g.SerialNumber != piSerial || g.GatewayType != GatewayTypes.Uav) ||
            await db.Uavs.AnyAsync(u => u.SerialNumber == piSerial, ct))
            throw new ConflictException("Danh tính Raspberry Pi bị trùng, sai loại hoặc đã ngừng hoạt động.");
        var pi = pis.SingleOrDefault() ?? new Gateway { Code = piCode, SerialNumber = piSerial,
            Name = piSerial, Status = "OFFLINE", CreatedAt = now, GatewayType = GatewayTypes.Uav };
        if (pi.Id == 0) db.Gateways.Add(pi);

        Uav? uav = null;
        if (input.UavSerialId is int aircraftId)
        {
            var aircraft = SelectMain(aircraftId, "UAV");
            var serial = aircraft.Device.DeviceCode;
            var code = $"MF01-UAV-{aircraft.InventoryDeviceId}";
            var matches = await db.Uavs.Where(u => u.SerialNumber == serial || u.Code == code).ToArrayAsync(ct);
            if (serial == piSerial || matches.Length > 1 || matches.Any(u => !u.IsActive || u.SerialNumber != serial) ||
                await db.Gateways.AnyAsync(g => g.SerialNumber == serial, ct))
                throw new ConflictException("Danh tính UAV bị trùng, sai loại hoặc đã ngừng hoạt động.");
            uav = matches.SingleOrDefault() ?? new Uav { Code = code, SerialNumber = serial,
                Name = serial, Status = "OFFLINE", CreatedAt = now };
            if (uav.Id == 0) db.Uavs.Add(uav);
        }
        await db.SaveChangesAsync(ct);

        var current = await Setups.Where(s => s.ReleasedAt == null && s.StockSerial.Report.JobId == jobId &&
            s.EquipmentScope == "FARM").ToArrayAsync(ct);
        if (pi.Id != 0 && !current.Any(s => s.GatewayId == pi.Id) &&
            await Setups.AnyAsync(s => s.GatewayId == pi.Id && s.ReleasedAt != null &&
                s.StockSerial.InventoryDeviceId == receiver.InventoryDeviceId && s.StockSerial.Report.JobId != jobId, ct))
        {
            var last = await Setups.Where(s => s.GatewayId == pi.Id && s.ReleasedAt != null)
                .OrderByDescending(s => s.Id).Select(s => s.Id).FirstAsync(ct);
            if (!await db.Set<RentalRetrievalItem>().AnyAsync(item => item.SetupId == last &&
                    item.RedeploymentApprovedAt != null && item.Setup.StockSerial.InventoryDeviceId == receiver.InventoryDeviceId, ct) ||
                !await db.GatewayCredentials.AnyAsync(k => k.GatewayId == pi.Id && k.IsActive && k.RevokedAt == null, ct))
                throw new ConflictException("Raspberry Pi chưa được kho duyệt tái cấp phát hoặc khóa đã bị thu hồi.");
        }
        if (current.Any(s => s.StockSerialId != input.UavSerialId && s.StockSerialId != receiver.Id))
            throw new ConflictException("Đã xác nhận cặp khác. Hãy xử lý thay thế thiết bị trước.");
        var aircraftKey = uav?.Id;
        if (pi.UavId.HasValue && pi.UavId != aircraftKey ||
            aircraftKey.HasValue && await db.Gateways.AnyAsync(g => g.UavId == aircraftKey && g.Id != pi.Id && g.IsActive, ct) ||
            await Setups.AnyAsync(s => s.ReleasedAt == null && (aircraftKey != null && s.UavId == aircraftKey || s.GatewayId == pi.Id) &&
                (s.StockSerial.Report.JobId != jobId || s.FarmId != scope.Request.FarmId), ct) ||
            await db.RentalDeviceAssignments.AnyAsync(a => a.ReturnedAt == null &&
                (a.GatewayId == pi.Id || aircraftKey != null && a.UavId == aircraftKey), ct) ||
            await db.InstallationDeviceAllocations.AnyAsync(a => a.ReleasedAt == null &&
                (aircraftKey != null && a.UavId == aircraftKey || a.GatewayId == pi.Id), ct))
            throw new ConflictException("Thiết bị đang được gắn hoặc cấp cho một cặp khác.");
        await RequireFreeMountAsync(pi.Id, aircraftKey, now, ct);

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
        var receiverSetup = Setup(receiver.Id, null, pi.Id);
        receiverSetup.ConfirmedByUserId = actor;
        if (uav is not null)
        {
            if (pi.UavId is null)
            {
                var active = await Configurations.Where(c => c.JobId == jobId && c.SupersededAt == null &&
                    c.Registration.UavGatewayId == pi.Id).ToArrayAsync(ct);
                foreach (var row in active) row.SupersededAt = now;
            }
            var point = Setup(input.UavSerialId!.Value, uav.Id, null);
            if (EquipmentService.ApplyUavAssignment(pi, uav.Id, actor, now) is { } history) db.Add(history);
            if (input.Latitude.HasValue)
            {
                point.Latitude = Coordinate(input.Latitude);
                point.Longitude = Coordinate(input.Longitude);
            }
            if (input.Notes is not null) point.Notes = input.Notes.Trim();
            point.ConfirmedByUserId = actor;
            point.ConfiguredAt = now;
        }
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
