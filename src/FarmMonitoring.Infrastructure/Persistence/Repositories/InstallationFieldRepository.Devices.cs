using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    public async Task ConfigureAsync(int jobId, int serialId, int actor, FieldSetup input, DateTimeOffset now, CancellationToken ct)
    {
        var hardware = input.HardwareCode?.Trim();
        if (hardware is not { Length: > 0 and <= 100 } || input.Latitude is < -90 or > 90 ||
            input.Longitude is < -180 or > 180 || input.Notes?.Length > 2000 ||
            input.Kind is not ("sensor" or "gateway" or "uav"))
            throw new ValidationException("Kiểm tra mã phần cứng, loại thiết bị, tọa độ và ghi chú.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        Require(scope, false, input.ExpectedRevision);
        if (!await CanConfigureRemotelyAsync(scope.Job, serialId, ct)) await RequireInstallationAsync(jobId, ct);
        var layout = await LayoutAsync(scope, ct);
        var trip = await LatestTripAsync(jobId, ct);
        if (layout.Survey is not null)
        {
            var actual = Draft(trip.ReportDraftJson)?.Geometry ?? (await LatestSnapshotAsync(jobId, ct))?.ActualGeometry;
            layout = WithActualGeometry(layout, actual);
        }
        var serial = await ApprovedSerials(jobId).Include(x => x.Device)
            .SingleOrDefaultAsync(x => x.Id == serialId && x.ReleasedAt == null && (x.ProposalLineId != null || x.RentalSupplementLineId != null) &&
                x.Device.Status == InventoryDeviceStatus.Issued, ct)
            ?? throw new ConflictException("Serial chính chưa được xuất kho cho nhiệm vụ này.");
        if (await Faults.AnyAsync(x => x.StockSerialId == serialId, ct))
            throw new ConflictException("Serial đã được báo lỗi.");
        var line = layout.Lines.Single(x => x.Id == serial.LineKey);
        if (line.TypeId != serial.Device.ProductId) throw new ConflictException("Serial sai SKU của dòng phương án.");
        var zone = layout.Zones.Single(x => x.Id == line.ZoneId);
        if (zone.Boundary is null) throw new ConflictException(layout.Survey is not null
            ? "Hãy lưu ranh giới thực tế đã xác nhận của Zone trước khi cấu hình thiết bị."
            : "Zone chưa có ranh giới vận hành để kiểm tra vị trí thiết bị.");
        if (!BoundaryGeometry.Covers(zone.Boundary, input.Latitude, input.Longitude))
            throw new ValidationException("Vị trí lắp đặt phải nằm trong Zone được phân bổ.");
        var previous = await Setups.Include(x => x.Channels).SingleOrDefaultAsync(x => x.StockSerialId == serialId && x.ReleasedAt == null, ct);
        if (previous is not null) await ReleaseSetupAsync(previous, jobId, now, ct);
        var setup = new InstallationDeviceSetup
        {
            StockSerialId = serialId, TripId = trip.Id, ZoneId = zone.Id, Latitude = input.Latitude,
            Longitude = input.Longitude, Notes = input.Notes?.Trim() ?? "", FunctionalCheck = input.FunctionalCheck, ConfiguredAt = now
        };
        try
        {
            if (previous is not null) await db.SaveChangesAsync(ct);
            if (input.Kind == "sensor") await BindSensorAsync(setup, line, hardware, input.Channels ?? [], now, scope.Request.RentalSupplementId, ct);
            else
            {
                await BindEquipmentAsync(setup, line, input.Kind, hardware, ct);
                if (scope.Request.RentalSupplementId is null) db.InstallationDeviceAllocations.Add(new InstallationDeviceAllocation
                {
                    JobId = jobId, ProposalLineId = line.Id, GatewayId = setup.GatewayId, UavId = setup.UavId,
                    Code = hardware, Name = line.Name, AllocatedByUserId = actor, AllocatedAt = now
                });
            }
            Setups.Add(setup);
            scope.Job.Revision++;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConflictException("Mã phần cứng, kênh hoặc serial đã được liên kết. Hãy tải lại.");
        }
    }

    private async Task BindSensorAsync(InstallationDeviceSetup setup, Line line, string hardware, FieldChannel[] picks,
        DateTimeOffset now, int? supplement, CancellationToken ct)
    {
        if (line.Measurements.Length == 0 || picks.Length != line.Measurements.Length ||
            picks.Any(x => x is null || x.ChannelCode?.Trim() is not { Length: > 0 and <= 100 }) ||
            !line.Measurements.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(picks.Select(x => x.MeasurementCode)) ||
            picks.Select(x => x.ChannelCode.Trim()).Distinct(StringComparer.Ordinal).Count() != picks.Length)
            throw new ValidationException("Chọn một mã kênh riêng cho từng chức năng đo đã duyệt.");
        var types = await db.Set<SensorType>().ToArrayAsync(ct);
        var node = await db.SensorNodes.SingleOrDefaultAsync(x => x.DeviceCode == hardware, ct);
        if (node is null)
        {
            node = new SensorNode
            {
                DeviceCode = hardware, Name = hardware, ZoneId = setup.ZoneId, IsActive = true, Status = "OFFLINE",
                Latitude = setup.Latitude, Longitude = setup.Longitude, CreatedAt = now, PendingRentalSupplementId = supplement
            };
            db.SensorNodes.Add(node);
            await db.SaveChangesAsync(ct);
        }
        if (!node.IsActive || node.ZoneId != setup.ZoneId || node.PendingRentalSupplementId != null && node.PendingRentalSupplementId != supplement ||
            await db.InstallationDeviceAllocations.AnyAsync(x => x.SensorNodeId == node.Id && x.ReleasedAt == null, ct))
            throw new ConflictException("Node phải đang hoạt động, thuộc đúng Zone và không bị cấp phát ở luồng lịch sử.");
        setup.SensorNodeId = node.Id;
        foreach (var pick in picks)
        {
            var type = types.SingleOrDefault(x => string.Equals(x.Code, pick.MeasurementCode, StringComparison.OrdinalIgnoreCase));
            if (type is null)
            {
                var matches = types.Where(x => MatchesMeasurement(x, pick.MeasurementCode)).ToArray();
                if (matches.Length != 1)
                    throw new ConflictException($"Cần Admin cấu hình loại cảm biến duy nhất cho chức năng đo ‘{pick.MeasurementCode}’.");
                type = matches[0];
            }
            var code = pick.ChannelCode.Trim();
            var channel = await db.Set<SensorChannel>().SingleOrDefaultAsync(x => x.SensorNodeId == node.Id && x.ChannelCode == code, ct);
            if (channel is null)
            {
                channel = new SensorChannel { SensorNodeId = node.Id, SensorTypeId = type.Id, ChannelCode = code, IsActive = true, CreatedAt = now, PendingRentalSupplementId = supplement };
                db.Add(channel);
                await db.SaveChangesAsync(ct);
            }
            if (!channel.IsActive || channel.SensorTypeId != type.Id || supplement.HasValue && channel.PendingRentalSupplementId != supplement ||
                await db.Set<InstallationChannelBinding>().AnyAsync(x => x.SensorChannelId == channel.Id && x.ReleasedAt == null, ct))
                throw new ConflictException($"Kênh {code} đã được liên kết hoặc không đúng loại đo.");
            setup.Channels.Add(new InstallationChannelBinding { SensorChannelId = channel.Id });
        }
    }

    private static bool MatchesMeasurement(SensorType type, string label) =>
        string.Equals(type.Code, label, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(type.Name, label, StringComparison.OrdinalIgnoreCase);

    private async Task BindEquipmentAsync(InstallationDeviceSetup setup, Line line, string kind, string hardware, CancellationToken ct)
    {
        if (line.Measurements.Length > 0) throw new ValidationException("SKU này phải cấu hình theo node và kênh đo.");
        if (kind == "gateway")
            setup.GatewayId = await db.Gateways.Where(x => x.Code == hardware && x.IsActive).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);
        else
            setup.UavId = await db.Uavs.Where(x => x.Code == hardware && x.IsActive).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);
        if (setup.GatewayId is null && setup.UavId is null)
            throw new ConflictException("Mã phần cứng chưa được đăng ký hoặc đã ngừng hoạt động.");
        if (await db.InstallationDeviceAllocations.AnyAsync(x => x.ReleasedAt == null &&
            (setup.GatewayId != null && x.GatewayId == setup.GatewayId || setup.UavId != null && x.UavId == setup.UavId), ct))
            throw new ConflictException("Phần cứng đã được cấp phát ở luồng lịch sử.");
    }

    private async Task ReleaseSetupAsync(InstallationDeviceSetup setup, int jobId, DateTimeOffset now, CancellationToken ct)
    {
        setup.ReleasedAt = now;
        foreach (var channel in setup.Channels) channel.ReleasedAt = now;
        if (setup.GatewayId is null && setup.UavId is null) return;
        var allocation = await db.InstallationDeviceAllocations.SingleOrDefaultAsync(x => x.JobId == jobId &&
            x.ReleasedAt == null && (setup.GatewayId != null && x.GatewayId == setup.GatewayId ||
                                      setup.UavId != null && x.UavId == setup.UavId), ct);
        if (allocation is not null) allocation.ReleasedAt = now;
    }

    private async Task<FieldDevice[]> DevicesAsync(Scope scope, Layout layout, CancellationToken ct)
    {
        var jobId = scope.Job.Id;
        var serials = await ApprovedSerials(jobId).AsNoTracking().Include(x => x.Device)
            .Where(x => x.ReleasedAt == null && x.Device.Status == InventoryDeviceStatus.Issued &&
                !Faults.Any(f => f.StockSerialId == x.Id)).OrderBy(x => x.Id).ToArrayAsync(ct);
        var ids = serials.Select(x => x.Id).ToArray();
        var setups = await Setups.AsNoTracking().Include(x => x.Channels).Where(x => ids.Contains(x.StockSerialId) &&
            x.ReleasedAt == null).ToDictionaryAsync(x => x.StockSerialId, ct);
        var typeIds = serials.Select(x => x.Device.ProductId).Distinct().ToArray();
        var types = await db.Set<InventoryDeviceType>().AsNoTracking().Where(x => typeIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var result = new List<FieldDevice>(serials.Length);
        foreach (var serial in serials)
        {
            var type = types[serial.Device.ProductId];
            var line = layout.Lines.SingleOrDefault(x => x.Id == serial.LineKey);
            setups.TryGetValue(serial.Id, out var setup);
            string? hardware = null;
            FieldReading[] readings = [];
            var connected = false;
            if (setup?.SensorNodeId is int nodeId)
            {
                var node = await db.SensorNodes.AsNoTracking().SingleAsync(x => x.Id == nodeId, ct);
                hardware = node.DeviceCode;
                var channelIds = setup.Channels.Where(x => x.ReleasedAt == null).Select(x => x.SensorChannelId).ToArray();
                var channels = await db.Set<SensorChannel>().AsNoTracking().Include(x => x.SensorType)
                    .Where(x => channelIds.Contains(x.Id) && x.IsActive).ToArrayAsync(ct);
                foreach (var channel in channels)
                {
                    var reading = await db.Set<SensorReading>().AsNoTracking().Where(x =>
                            x.SensorChannelId == channel.Id && x.IsValid && x.GatewayId != null &&
                            x.MeasuredAt >= setup.ConfiguredAt && x.ReceivedAt >= setup.ConfiguredAt)
                        .OrderByDescending(x => x.MeasuredAt).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);
                    var measurement = line?.Measurements.FirstOrDefault(label => MatchesMeasurement(channel.SensorType, label)) ?? channel.SensorType.Code;
                    readings = [.. readings, new(measurement, channel.SensorType.Name, channel.SensorType.Unit,
                        channel.ChannelCode, reading?.Value, reading?.MeasuredAt)];
                }
                connected = node.IsActive && line is not null && node.ZoneId == line.ZoneId && line.Measurements.Length > 0 &&
                    line.Measurements.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(
                        readings.Where(x => x.MeasuredAt != null).Select(x => x.MeasurementCode));
            }
            if (setup?.GatewayId is int gatewayId)
            {
                var gateway = await db.Gateways.AsNoTracking().SingleAsync(x => x.Id == gatewayId, ct);
                hardware = gateway.Code;
                connected = gateway.IsActive && gateway.LastSeenAt >= setup.ConfiguredAt;
            }
            if (setup?.UavId is int uavId)
            {
                var uav = await db.Uavs.AsNoTracking().SingleAsync(x => x.Id == uavId, ct);
                hardware = uav.Code;
                connected = uav.IsActive && await db.Set<TelemetryRecord>().AnyAsync(x => x.UavId == uavId && x.RecordedAt >= setup.ConfiguredAt, ct);
            }
            var boundary = line is null ? null : layout.Zones.Single(x => x.Id == line.ZoneId).Boundary;
            var passed = setup is { FunctionalCheck: true } && connected && boundary != null &&
                BoundaryGeometry.Covers(boundary, setup.Latitude, setup.Longitude);
            result.Add(new(serial.Id, serial.LineKey, line?.ZoneId, type.Id, type.Sku, type.Title,
                serial.Device.DeviceCode, line?.Measurements ?? [], hardware, setup?.Latitude, setup?.Longitude, passed, readings, setup?.Notes, setup?.SensorNodeId));
        }
        return [.. result];
    }

    public async Task FaultAsync(int jobId, int serialId, int actor, FieldFault input, DateTimeOffset now, CancellationToken ct)
    {
        if (input.Reason?.Trim() is not { Length: > 0 and <= 2000 })
            throw new ValidationException("Nhập mô tả lỗi từ 1 đến 2.000 ký tự.");
        var images = Images(input.Images);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        Require(scope, false, input.ExpectedRevision);
        await RequireInstallationAsync(jobId, ct);
        var trip = await LatestTripAsync(jobId, ct);
        var issued = ApprovedSerials(jobId).Include(x => x.Device).Where(x => x.ReleasedAt == null &&
            x.Device.Status == InventoryDeviceStatus.Issued);
        var serial = await issued.SingleOrDefaultAsync(x => x.Id == serialId && (x.ProposalLineId != null || x.RentalSupplementLineId != null), ct)
            ?? throw new ConflictException("Serial chính không còn thuộc nhiệm vụ.");
        if (await Faults.AnyAsync(x => x.StockSerialId == serialId, ct))
            throw new ConflictException("Serial đã được báo lỗi.");
        await RentalStock.LockTypesAsync(db, [serial.Device.ProductId], ct);
        if (input.ReplacementSerialId is int replacementId)
        {
            var spare = await issued.SingleOrDefaultAsync(x => x.Id == replacementId && x.ProposalLineId == null && x.RentalSupplementLineId == null &&
                x.Device.ProductId == serial.Device.ProductId && !Faults.Any(f => f.StockSerialId == x.Id), ct)
                ?? throw new ConflictException("Serial thay thế phải là thiết bị dự phòng đã xuất đúng SKU của nhiệm vụ.");
            spare.ProposalLineId = serial.ProposalLineId;
            spare.RentalSupplementLineId = serial.RentalSupplementLineId;
        }
        var setup = await Setups.Include(x => x.Channels).SingleOrDefaultAsync(x => x.StockSerialId == serialId && x.ReleasedAt == null, ct);
        if (setup is not null) await ReleaseSetupAsync(setup, jobId, now, ct);
        Faults.Add(new InstallationDeviceFault
        {
            TripId = trip.Id, StockSerialId = serial.Id, ReplacementStockSerialId = input.ReplacementSerialId,
            ProposalLineId = serial.ProposalLineId, RentalSupplementLineId = serial.RentalSupplementLineId, Reason = input.Reason.Trim(), CreatedAt = now, ImagesJson = Write(images)
        });
        // The device stays out of available stock until the warehouse receives it.
        Move(serial, actor, InventoryDeviceStatus.Damaged, "Thiết bị lỗi tại công trình, chờ bàn giao kiểm tra.", now);
        scope.Job.Revision++;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private void Move(InstallationStockSerial serial, int actor, InventoryDeviceStatus status, string reason, DateTimeOffset now)
    {
        db.Add(new StockMovement { Device = serial.Device, InstallationStockReportId = serial.ReportId,
            ActorId = actor, PreviousStatus = serial.Device.Status, Status = status, Reason = reason, CreatedAt = now });
        serial.Device.Status = status;
    }

    public async Task ReceiveStockAsync(int jobId, int serialId, int actor, FieldVersion input, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        Require(scope, true, input.ExpectedRevision);
        var serial = await ApprovedSerials(jobId).Include(x => x.Device).Include(x => x.Report).SingleOrDefaultAsync(x => x.Id == serialId &&
            x.ReleasedAt == null, ct) ?? throw new ConflictException("Serial không thuộc danh sách bàn giao còn hiệu lực.");
        await RentalStock.LockTypesAsync(db, [serial.Device.ProductId], ct);
        var fault = await Faults.SingleOrDefaultAsync(x => x.StockSerialId == serial.Id, ct);
        var tripId = fault?.TripId ?? serial.Report.TripId;
        if (!await Trips.AnyAsync(x => x.JobId == jobId && x.ReturnedAt != null &&
            (tripId.HasValue ? x.Id == tripId : x.Number == 1), ct))
            throw new ConflictException("Kỹ thuật viên chưa xác nhận về trụ sở sau chuyến mang thiết bị này.");
        if (fault is null && (serial.LineKey != null || serial.Device.Status != InventoryDeviceStatus.Issued))
            throw new ConflictException("Chỉ nhận thiết bị dự phòng còn dư hoặc thiết bị đã báo lỗi.");
        serial.ReleasedAt = now;
        Move(serial, actor, fault is null ? InventoryDeviceStatus.Available : InventoryDeviceStatus.Damaged,
            fault is null ? "Đã nhận thiết bị dự phòng còn tốt." : "Đã nhận thiết bị lỗi để kiểm tra hoặc sửa chữa.", now);
        scope.Job.Revision++;
        await db.SaveChangesAsync(ct);
        if (fault is null) await RentalStock.GrantInstallationSupplementsAsync(db, [serial.Device.ProductId], now, ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<FieldFaultView[]> FaultViewsAsync(int jobId, CancellationToken ct)
    {
        var faults = await (from fault in Faults.AsNoTracking()
            join trip in Trips on fault.TripId equals trip.Id
            join serial in db.Set<InstallationStockSerial>() on fault.StockSerialId equals serial.Id
            join replacement in db.Set<InstallationStockSerial>() on fault.ReplacementStockSerialId equals replacement.Id into replacements
            from replacement in replacements.DefaultIfEmpty()
            join type in db.Set<InventoryDeviceType>() on serial.Device.ProductId equals type.Id
            where trip.JobId == jobId
            orderby fault.Id
            select new { fault, Serial = serial.Device.DeviceCode, Replacement = replacement == null ? null : replacement.Device.DeviceCode,
                TypeId = type.Id, type.Sku, NeedsReceipt = serial.ReleasedAt == null })
            .ToArrayAsync(ct);
        return faults.Select(x => new FieldFaultView(x.fault.StockSerialId, x.fault.LineKey, x.Serial, x.Replacement,
            x.fault.Reason, x.fault.CreatedAt, x.fault.ImagesJson is { } json ? Read<EvidenceImageData[]>(json) : [],
            x.TypeId, x.Sku, x.NeedsReceipt, x.fault.SupplementRequestedAt != null, x.fault.SupplementReservedAt != null)).ToArray();
    }
}
