using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    public async Task<SensorGatewayOption[]> SensorGatewayOptionsAsync(int jobId, int serialId, int actor, CancellationToken ct)
    {
        var scope = await ScopeAsync(jobId, actor, false, ct);
        if (!scope.Technician) throw AccessDeniedException.OutsideScope();
        if (!await CanConfigureRemotelyAsync(scope.Job, serialId, ct)) await RequireInstallationAsync(jobId, ct);
        var layout = await LayoutAsync(scope, ct);
        var serial = await ApprovedSerials(jobId).AsNoTracking().Include(x => x.Device).SingleOrDefaultAsync(x => x.Id == serialId &&
            x.ReleasedAt == null && x.FieldUnavailableAt == null && x.Device.Status == InventoryDeviceStatus.Issued, ct);
        if (serial is null || !layout.Lines.Any(line => line.Id == serial.LineKey && line.ZoneId.HasValue &&
            line.DeploymentRole == "SENSOR_GATEWAY") || await Faults.AnyAsync(x => x.StockSerialId == serialId, ct))
            throw new NotFoundException("Không có Sensor Gateway đã cấp hợp lệ cho số sê-ri này.");

        var stockSerial = serial.Device.DeviceCode.Trim().ToUpperInvariant();
        var currentGatewayId = await Setups.Where(setup => setup.StockSerialId == serialId && setup.ReleasedAt == null)
            .Select(setup => setup.GatewayId).SingleOrDefaultAsync(ct);
        return await db.Gateways.AsNoTracking()
            .Where(gateway => gateway.IsActive && gateway.GatewayType == GatewayTypes.Sensor &&
                (gateway.Id == currentGatewayId || gateway.SerialNumber != null &&
                    gateway.SerialNumber.Trim().ToUpper() == stockSerial) &&
                !Setups.Any(setup => setup.GatewayId == gateway.Id && setup.ReleasedAt == null && setup.StockSerialId != serialId) &&
                !db.InstallationDeviceAllocations.Any(allocation => allocation.GatewayId == gateway.Id && allocation.ReleasedAt == null &&
                    !Setups.Any(setup => setup.GatewayId == gateway.Id && setup.ReleasedAt == null &&
                        setup.StockSerialId == serialId && allocation.JobId == jobId)))
            .OrderBy(gateway => gateway.Name).ThenBy(gateway => gateway.Code)
            .Select(gateway => new SensorGatewayOption(gateway.Code, gateway.Name)).ToArrayAsync(ct);
    }

    public async Task<StockPreparationPhoto> DevicePhotoAsync(int jobId, int serialId, int actor, CancellationToken ct)
    {
        await ScopeAsync(jobId, actor, false, ct);
        return await (from serial in ApprovedSerials(jobId)
                      join type in db.Set<InventoryDeviceType>() on serial.Device.ProductId equals type.Id
                      where serial.Id == serialId && type.Image != null && type.ImageType != null
                      select new StockPreparationPhoto(type.Image!, type.ImageType!)).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Thiết bị chưa có ảnh danh mục.");
    }

    public async Task ConfigureAsync(int jobId, int serialId, int actor, FieldSetup input, DateTimeOffset now, CancellationToken ct)
    {
        var hardware = input.HardwareCode?.Trim();
        var physicalGateway = input.PhysicalSerialId.HasValue && input.Kind == "gateway";
        var placementOnly = input.Kind == "sensor" && string.IsNullOrEmpty(hardware) &&
            (input.Channels?.Length ?? 0) == 0 && !input.FunctionalCheck &&
            input.UavGatewayId is null && input.SensorGatewayId is null;
        if ((!placementOnly && !physicalGateway && hardware is not { Length: > 0 and <= 100 }) ||
            input.PhysicalSerialId.HasValue && !physicalGateway ||
            input.Latitude.HasValue != input.Longitude.HasValue || input.Latitude is < -90 or > 90 ||
            input.Longitude is < -180 or > 180 || input.Notes?.Length > 2000 ||
            input.Kind is not ("sensor" or "gateway" or "uav"))
            throw new ValidationException("Kiểm tra mã phần cứng, loại thiết bị, tọa độ và ghi chú.");
        var positionReason = input.PositionAdjustmentReason?.Trim();
        if (input.RawGpsLatitude.HasValue != input.RawGpsLongitude.HasValue ||
            input.RawGpsLatitude is < -90 or > 90 || input.RawGpsLongitude is < -180 or > 180 || positionReason?.Length > 1000)
            throw new ValidationException("Tọa độ GPS gốc hoặc lý do điều chỉnh không hợp lệ.");
        if ((input.UavGatewayId.HasValue != input.SensorGatewayId.HasValue) ||
            input.Kind != "sensor" && (input.UavGatewayId.HasValue || input.SensorGatewayId.HasValue))
            throw new ValidationException("Liên kết Sensor Gateway chỉ được gửi cùng cấu hình SensorNode và cần đủ cả UAV Gateway lẫn Sensor Gateway.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (input.Kind is "gateway" or "uav")
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7040501)", ct);
        await FlightReservation.LockAsync(db, ct);
        var scope = await ScopeAsync(jobId, actor, true, ct);
        Require(scope, false, input.ExpectedRevision);
        await RequireNoTestInProgressAsync(jobId, ct);
        if (!await CanConfigureRemotelyAsync(scope.Job, serialId, ct)) await RequireInstallationAsync(jobId, ct);
        var layout = await LayoutAsync(scope, ct);
        var trip = await LatestTripAsync(jobId, ct);
        if (layout.Survey is not null)
        {
            var actual = Draft(trip.ReportDraftJson)?.Geometry ?? (await LatestSnapshotAsync(jobId, ct))?.ActualGeometry;
            layout = WithActualGeometry(layout, actual);
        }
        var serial = await ApprovedSerials(jobId).Include(x => x.Device)
            .SingleOrDefaultAsync(x => x.Id == serialId && x.ReleasedAt == null && x.FieldUnavailableAt == null && (x.ProposalLineId != null || x.RentalSupplementLineId != null || x.CropConversionLineNo != null) &&
                x.Device.Status == InventoryDeviceStatus.Issued, ct)
            ?? throw new ConflictException("Serial chính chưa được xuất kho cho nhiệm vụ này.");
        if (await Faults.AnyAsync(x => x.StockSerialId == serialId, ct))
            throw new ConflictException("Serial đã được báo lỗi.");
        var line = layout.Lines.Single(x => x.Id == serial.LineKey);
        if (line.TypeId != serial.Device.ProductId) throw new ConflictException("Serial sai SKU của dòng phương án.");
        if (physicalGateway)
        {
            if (line.DeploymentRole != "SENSOR_GATEWAY" || !line.ZoneId.HasValue)
                throw new ValidationException("Chỉ chọn serial vật lý cho Sensor Gateway của Zone.");
            if (input.PhysicalSerialId != serialId)
            {
                if (serial.RentalSupplementLineId != null || serial.CropConversionLineNo != null ||
                    await Setups.AnyAsync(x => x.StockSerialId == serialId && x.ReleasedAt == null, ct) ||
                    await Faults.AnyAsync(x => x.ReplacementStockSerialId == serialId, ct))
                    throw new ConflictException("Không thể đổi serial đã lắp hoặc đang dùng cho quy trình thay thế.");
                var spare = await ApprovedSerials(jobId).Include(x => x.Device).SingleOrDefaultAsync(x =>
                    x.Id == input.PhysicalSerialId && x.ReleasedAt == null && x.FieldUnavailableAt == null &&
                    x.ProposalLineId == null && x.RentalSupplementLineId == null && x.CropConversionLineNo == null &&
                    x.Device.ProductId == line.TypeId && x.Device.Status == InventoryDeviceStatus.Issued, ct);
                if (spare is null || await Faults.AnyAsync(x => x.StockSerialId == spare.Id || x.ReplacementStockSerialId == spare.Id, ct) ||
                    await Setups.AnyAsync(x => x.StockSerialId == spare.Id && x.ReleasedAt == null, ct))
                    throw new ConflictException("Serial đã chọn không còn là thiết bị dự phòng khả dụng cùng SKU.");
                spare.ProposalLineId = serial.ProposalLineId;
                serial.ProposalLineId = null;
                serial = spare;
                serialId = spare.Id;
            }
            var stockCode = serial.Device.DeviceCode.Trim().ToUpperInvariant();
            var boundGateway = await Setups.Where(x => x.StockSerialId == serialId && x.ReleasedAt == null)
                .Select(x => x.GatewayId).SingleOrDefaultAsync(ct);
            var codes = await db.Gateways.Where(x => x.IsActive && x.GatewayType == GatewayTypes.Sensor &&
                (boundGateway.HasValue ? x.Id == boundGateway : x.SerialNumber != null && x.SerialNumber.Trim().ToUpper() == stockCode) &&
                !Setups.Any(setup => setup.GatewayId == x.Id && setup.StockSerialId != serialId && setup.ReleasedAt == null))
                .OrderBy(x => x.Id).Select(x => x.Code).Take(2).ToArrayAsync(ct);
            hardware = codes.Length == 1 ? codes[0] : null;
        }
        var hasDriver = input.Kind == "sensor" && await db.Set<InventoryDeviceType>().AnyAsync(
            x => x.Id == line.TypeId && x.DriverCode != null, ct);
        if (hasDriver && !placementOnly)
            throw new ValidationException("Cấu hình driver và chân tín hiệu trong mục kết nối Sensor Gateway.");
        if (placementOnly && !hasDriver && line.Measurements.Length == 0)
            throw new ValidationException("Thiết bị này cần mã phần cứng đã đăng ký.");
        var farm = !line.ZoneId.HasValue;
        if (farm && !CanConfigureFarm(scope) && !await HasFarmFaultReplacementAsync(scope, serialId, ct))
            throw new ConflictException("Chưa hỗ trợ xác nhận cấu hình và liên kết serial thiết bị cấp Farm.");
        var mountedGateway = farm && line.DeploymentRole == "UAV_GATEWAY";
        if (farm && scope.Pair is { } pair && (mountedGateway
            ? serial.Device.DeviceCode != pair.PiSerial || hardware != pair.PiCode
            : serial.Device.DeviceCode != pair.UavSerial || hardware != pair.UavCode))
            throw new ConflictException("Thiết bị không khớp cặp UAV và Raspberry Pi đã đăng ký cho serial cấp phát.");
        if (farm && (line.DeploymentRole, input.Kind) is not (("UAV", "uav") or ("UAV_GATEWAY", "gateway")) ||
            line.DeploymentRole == "SENSOR_GATEWAY" && input.Kind != "gateway" ||
            line.DeploymentRole == "SENSOR" && input.Kind != "sensor")
            throw new ValidationException("Loại phần cứng không khớp SKU đã duyệt.");
        var latitude = Coordinate(input.Latitude);
        var longitude = Coordinate(input.Longitude);
        var rawLatitude = Coordinate(input.RawGpsLatitude);
        var rawLongitude = Coordinate(input.RawGpsLongitude);
        if (mountedGateway)
        {
            if (latitude.HasValue || rawLatitude.HasValue)
                throw new ValidationException("UAV Gateway gắn trên UAV không có tọa độ lắp đặt riêng.");
        }
        else
        {
            var boundary = farm ? layout.Farm : layout.Zones.Single(x => x.Id == line.ZoneId).Boundary;
            if (boundary is null)
                throw new ConflictException(farm ? "Hãy lưu ranh giới thực tế đã xác nhận của Farm trước khi xác nhận điểm UAV."
                    : "Hãy lưu ranh giới thực tế của Zone trước khi cấu hình thiết bị.");
            if (latitude is not decimal lat || longitude is not decimal lng || !BoundaryGeometry.Covers(boundary, lat, lng))
                throw new ValidationException(farm ? "Điểm cất/hạ cánh phải nằm trong ranh giới thực tế của Farm."
                    : "Vị trí lắp đặt phải nằm trong Zone được phân bổ.");
            var zoneDevice = !farm && line.DeploymentRole is "SENSOR" or "SENSOR_GATEWAY";
            if (!zoneDevice && rawLatitude.HasValue && (rawLatitude != latitude || rawLongitude != longitude) &&
                string.IsNullOrWhiteSpace(positionReason))
                throw new ValidationException("Nhập lý do điều chỉnh điểm lắp từ tọa độ GPS gốc.");
        }
        var previous = await Setups.Include(x => x.Channels).SingleOrDefaultAsync(x => x.StockSerialId == serialId && x.ReleasedAt == null, ct);
        if (previous is not null) await ReleaseSetupAsync(previous, jobId, now, ct);
        var setup = new InstallationDeviceSetup
        {
            StockSerialId = serialId, TripId = trip.Id, ZoneId = line.ZoneId, FarmId = farm ? scope.Request.FarmId : null,
            EquipmentScope = farm ? "FARM" : "ZONE", Latitude = latitude, Longitude = longitude,
            RawGpsLatitude = rawLatitude, RawGpsLongitude = rawLongitude, PositionAdjustmentReason = positionReason,
            Notes = input.Notes?.Trim() ?? "", FunctionalCheck = input.FunctionalCheck,
            ConfirmedByUserId = actor, ConfiguredAt = now
        };
        try
        {
            if (previous is not null) await db.SaveChangesAsync(ct);
            if (input.Kind == "sensor")
            {
                if (!placementOnly)
                {
                    await BindSensorAsync(setup, line, hardware!, input.Channels ?? [], now, scope.Request.RentalSupplementId, ct,
                        conversion: scope.Crop?.Conversion.Id);
                    if (input.UavGatewayId is int uavGatewayId && input.SensorGatewayId is int sensorGatewayId)
                        await RecordGatewaySensorRegistrationAsync(scope, jobId, line.ZoneId!.Value, sensorGatewayId, uavGatewayId,
                            setup.SensorNodeId!.Value, actor, now, ct);
                }
            }
            else if (hardware is not null)
            {
                await BindEquipmentAsync(setup, line, input.Kind, hardware!, ct);
                if (!farm && scope.Request.RentalSupplementId is null && scope.Crop is null) db.InstallationDeviceAllocations.Add(new InstallationDeviceAllocation
                {
                    JobId = jobId, ProposalLineId = line.Id, GatewayId = setup.GatewayId, UavId = setup.UavId,
                    Code = hardware!, Name = line.Name, AllocatedByUserId = actor, AllocatedAt = now
                });
            }
            Setups.Add(setup);
            scope.Job.Revision++;
            await db.SaveChangesAsync(ct);
            if (input.Kind is "gateway" or "uav" && scope.Technician && scope.Crop is null && layout.Survey is not null &&
                scope.Job.Status == InstallationJobStatus.IN_PROGRESS && Draft(trip.ReportDraftJson) is { Report.Wiring.Length: > 0 } draft &&
                (farm || draft.Report.Wiring.Any(w => w.GatewaySerialId == serialId)))
            {
                var issues = await PrepareWiringAsync(jobId, actor, scope.Job.Revision, draft.Report.Wiring, now, ct);
                var current = await Trips.SingleAsync(t => t.Id == trip.Id, ct);
                current.ReportDraftJson = Write(draft with { SetupIssues = issues });
                await db.SaveChangesAsync(ct);
            }
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConflictException("Mã phần cứng, kênh hoặc serial đã được liên kết. Hãy tải lại.");
        }
    }

    private static decimal? Coordinate(decimal? value) =>
        value is decimal coordinate ? decimal.Round(coordinate, 7, MidpointRounding.AwayFromZero) : null;

    private async Task<GatewaySensorRegistration> RecordGatewaySensorRegistrationAsync(Scope scope, int jobId, int zoneId,
        int sensorGatewayId, int uavGatewayId, int sensorNodeId, int actor, DateTimeOffset now, CancellationToken ct)
    {
        // This write is available only through an assigned technician's installation work.
        // It records physical configuration before activation; it does not grant collection rights.
        if (!scope.Technician)
            throw new AccessDeniedException("Chỉ kỹ thuật viên được phân công lắp đặt mới được đăng ký bộ thu khi cấu hình.");
        if (sensorGatewayId == uavGatewayId)
            throw new ValidationException("Bộ thu UAV và bộ thu cảm biến phải là hai thiết bị khác nhau.");

        var gateways = await db.Gateways.AsNoTracking().Where(x => x.Id == sensorGatewayId || x.Id == uavGatewayId)
            .Select(x => new { x.Id, x.GatewayType, x.IsActive }).ToArrayAsync(ct);
        var sensorGateway = gateways.SingleOrDefault(x => x.Id == sensorGatewayId);
        var uavGateway = gateways.SingleOrDefault(x => x.Id == uavGatewayId);
        if (sensorGateway is not { GatewayType: GatewayTypes.Sensor, IsActive: true } ||
            uavGateway is not { GatewayType: GatewayTypes.Uav, IsActive: true })
            throw new ConflictException("Vai trò phải khớp với một bộ thu UAV và một bộ thu cảm biến đang hoạt động.");

        var node = await db.SensorNodes.AsNoTracking().Where(x => x.Id == sensorNodeId)
            .Select(x => new { x.ZoneId, FarmId = x.Zone.FarmId, x.IsActive }).SingleOrDefaultAsync(ct);
        if (node is not { IsActive: true } || node.ZoneId != zoneId || node.FarmId != scope.Request.FarmId)
            throw new ConflictException("Cảm biến phải thuộc khu vực được cấu hình và nông trại đang lắp đặt.");

        var installedSensorGateway = await Setups.AnyAsync(x => x.GatewayId == sensorGatewayId && x.ReleasedAt == null &&
            x.ZoneId == zoneId && x.StockSerial.Report.JobId == jobId &&
            db.Set<InstallationTrip>().Any(t => t.Id == x.TripId && t.JobId == jobId) &&
            x.StockSerial.Report.Status == InstallationStockReportStatus.Approved &&
            x.StockSerial.ReleasedAt == null && x.StockSerial.Device.Status == InventoryDeviceStatus.Issued, ct);
        if (!installedSensorGateway)
            throw new ConflictException("Bộ thu cảm biến phải có số sê-ri lắp đặt đã duyệt và đã cấp tại khu vực của cảm biến.");

        var farm = ConnectionSetups(scope.Request.FarmId);
        var allowFarm = CanConfigureFarm(scope) || await GroundPiSetups().AnyAsync(s =>
            s.StockSerial.Report.JobId == jobId && s.GatewayId == uavGatewayId, ct);
        var installedUavGatewayInJob = await farm.AnyAsync(x => x.GatewayId == uavGatewayId &&
            x.StockSerial.Report.JobId == jobId && (x.ZoneId != null || allowFarm), ct);
        var installedExistingUavGateway = false;
        if (!installedUavGatewayInJob && (scope.Expansion is not null || scope.Request.RentalSupplementId is not null || scope.Crop is not null))
        {
            var farmEntitlement = await entitlements.AuthorizeAsync(new(scope.Request.FarmId, scope.Request.OwnerId,
                RentalEntitlementResource.UavGateway, uavGatewayId, null, now), ct);
            if (farmEntitlement.Allowed)
                installedExistingUavGateway = await farm.AnyAsync(x => x.GatewayId == uavGatewayId &&
                    x.StockSerial.Report.JobId != jobId, ct);
        }
        if (!installedUavGatewayInJob && !installedExistingUavGateway)
            throw new ConflictException("Bộ thu UAV phải có số sê-ri lắp đặt đã duyệt và đã cấp trong cùng nông trại.");

        var active = await db.GatewaySensorRegistrations.SingleOrDefaultAsync(x => x.RevokedAt == null &&
            (x.SensorGatewayId == sensorGatewayId || x.SensorNodeId == sensorNodeId), ct);
        if (active is not null)
        {
            if (active.UavGatewayId == uavGatewayId && active.SensorGatewayId == sensorGatewayId && active.SensorNodeId == sensorNodeId)
                return active;
            throw new ConflictException("Bộ thu cảm biến hoặc cảm biến đã có đăng ký hiệu lực với bộ thu UAV khác.");
        }

        var registration = new GatewaySensorRegistration
        {
            UavGatewayId = uavGatewayId, SensorGatewayId = sensorGatewayId, SensorNodeId = sensorNodeId,
            RegisteredAt = now, RegisteredByUserId = actor
        };
        db.GatewaySensorRegistrations.Add(registration);
        return registration;
    }

    private async Task BindSensorAsync(InstallationDeviceSetup setup, Line line, string hardware, FieldChannel[] picks,
        DateTimeOffset now, int? supplement, CancellationToken ct, SensorNode? assignedNode = null, int? conversion = null,
        bool allowRentedNode = false)
    {
        if (setup.ZoneId is not int zoneId || setup.EquipmentScope != "ZONE")
            throw new ValidationException("Thiết bị cảm biến phải được lắp đặt trong Zone.");
        if (line.Measurements.Length == 0 || picks.Length != line.Measurements.Length ||
            picks.Any(x => x is null || x.ChannelCode?.Trim() is not { Length: > 0 and <= 100 }) ||
            !line.Measurements.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(picks.Select(x => x.MeasurementCode)) ||
            picks.Select(x => x.ChannelCode.Trim()).Distinct(StringComparer.Ordinal).Count() != picks.Length)
            throw new ValidationException("Chọn một mã kênh riêng cho từng chức năng đo đã duyệt.");
        var types = await db.Set<SensorType>().ToArrayAsync(ct);
        var node = assignedNode ?? await db.SensorNodes.SingleOrDefaultAsync(x => x.DeviceCode == hardware, ct);
        if (node is null)
        {
            node = new SensorNode
            {
                DeviceCode = hardware, Name = hardware, ZoneId = zoneId, IsActive = true, Status = "OFFLINE",
                // Keep the official map position unchanged until Admin approves the field report.
                Latitude = null, Longitude = null, CreatedAt = now,
                PendingRentalSupplementId = supplement, PendingCropConversionId = conversion
            };
            db.SensorNodes.Add(node);
            await db.SaveChangesAsync(ct);
        }
        if (!node.IsActive || node.ZoneId != setup.ZoneId || node.PendingRentalSupplementId != null && node.PendingRentalSupplementId != supplement ||
            (conversion.HasValue || node.PendingCropConversionId.HasValue) && node.PendingCropConversionId != conversion &&
                !(allowRentedNode && node.PendingCropConversionId is null) ||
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
                channel = new SensorChannel { SensorNodeId = node.Id, SensorTypeId = type.Id, ChannelCode = code,
                    IsActive = true, CreatedAt = now, PendingRentalSupplementId = supplement, PendingCropConversionId = conversion };
                db.Add(channel);
                await db.SaveChangesAsync(ct);
            }
            if (!channel.IsActive || channel.SensorTypeId != type.Id || supplement.HasValue && channel.PendingRentalSupplementId != supplement ||
                (conversion.HasValue || channel.PendingCropConversionId.HasValue) && channel.PendingCropConversionId != conversion ||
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
        if (line.Measurements.Length > 0 && line.DeploymentRole is not ("UAV" or "UAV_GATEWAY" or "SENSOR_GATEWAY"))
            throw new ValidationException("SKU này phải cấu hình theo node và kênh đo.");
        if (kind == "gateway")
        {
            var requiredType = line.DeploymentRole switch { "UAV_GATEWAY" => GatewayTypes.Uav, "SENSOR_GATEWAY" => GatewayTypes.Sensor, _ => null };
            setup.GatewayId = await db.Gateways.Where(x => x.Code == hardware && x.IsActive &&
                (requiredType == null || x.GatewayType == requiredType)).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);
        }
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

    private IQueryable<InstallationStockSerial> IssuedFieldSerials(int jobId) => ApprovedSerials(jobId)
        .Where(x => x.ReleasedAt == null && x.FieldUnavailableAt == null && x.Device.Status == InventoryDeviceStatus.Issued &&
            !Faults.Any(f => f.StockSerialId == x.Id));

    private async Task<FieldDevice[]> DevicesAsync(Scope scope, Layout layout, CancellationToken ct)
    {
        var jobId = scope.Job.Id;
        var serials = await IssuedFieldSerials(jobId).AsNoTracking().Include(x => x.Device).Include(x => x.Report)
            .OrderBy(x => x.Id).ToArrayAsync(ct);
        var ids = serials.Select(x => x.Id).ToArray();
        var current = Setups.AsNoTracking().Where(x => ids.Contains(x.StockSerialId) && x.ReleasedAt == null);
        var setups = await current.Select(s => new
        {
            Setup = s,
            Node = db.SensorNodes.Where(n => n.Id == s.SensorNodeId)
                .Select(n => new { n.DeviceCode, n.IsActive, n.ZoneId }).FirstOrDefault(),
            Gateway = db.Gateways.Where(g => g.Id == s.GatewayId)
                .Select(g => new { g.Code, g.GatewayType, g.IsActive, g.LastSeenAt }).FirstOrDefault(),
            Uav = db.Uavs.Where(u => u.Id == s.UavId).Select(u => new
            {
                u.Code,
                Connected = u.IsActive && db.Set<TelemetryRecord>().Any(t => t.UavId == u.Id && t.RecordedAt >= s.ConfiguredAt)
            }).FirstOrDefault()
        }).ToDictionaryAsync(x => x.Setup.StockSerialId, ct);
        var nodeIds = setups.Values.Select(x => x.Setup.SensorNodeId).OfType<int>().Distinct().ToArray();
        var registrations = nodeIds.Length == 0 ? [] : await db.GatewaySensorRegistrations.AsNoTracking()
            .Where(x => nodeIds.Contains(x.SensorNodeId) && x.RevokedAt == null && x.SensorGateway.IsActive && x.UavGateway.IsActive)
            .ToDictionaryAsync(x => x.SensorNodeId, ct);
        // One bounded latest reading per binding, retaining both cutoffs of that particular setup.
        var samples = nodeIds.Length == 0 ? [] : await (
            from setup in current
            where setup.SensorNodeId != null
            from link in setup.Channels
            join channel in db.Set<SensorChannel>() on link.SensorChannelId equals channel.Id
            where link.ReleasedAt == null && channel.IsActive
            from reading in db.Set<SensorReading>().Where(x =>
                x.SensorChannelId == channel.Id && x.IsValid && x.GatewayId != null &&
                (x.Purpose == SensorReadingPurpose.Operational ||
                    x.Purpose == SensorReadingPurpose.InstallationTest && x.InstallationJobId == jobId) &&
                x.MeasuredAt >= setup.ConfiguredAt && x.ReceivedAt >= setup.ConfiguredAt)
                .OrderByDescending(x => x.MeasuredAt).ThenByDescending(x => x.Id)
                .Select(x => new { Value = (decimal?)x.Value, MeasuredAt = (DateTimeOffset?)x.MeasuredAt })
                .Take(1).DefaultIfEmpty()
            select new { setup.Id, channel.ChannelCode, channel.SensorType, Reading = reading }
        ).AsNoTracking().ToArrayAsync(ct);
        var bySetup = samples.ToLookup(x => x.Id);
        var typeIds = serials.Select(x => x.Device.ProductId).Distinct().ToArray();
        var followupTrip = await Trips.Where(x => x.JobId == jobId).OrderByDescending(x => x.Number)
            .Select(x => x.SupplementSourceReportId == null ? null : (int?)x.Id).FirstOrDefaultAsync(ct);
        var types = await HardwareProducts.Where(x => typeIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var result = new List<FieldDevice>(serials.Length);
        foreach (var serial in serials)
        {
            var type = types[serial.Device.ProductId];
            var line = layout.Lines.SingleOrDefault(x => x.Id == serial.LineKey);
            var state = setups.GetValueOrDefault(serial.Id);
            var setup = state?.Setup;
            string? hardware = null;
            FieldReading[] readings = [];
            var connected = false;
            string? gatewayType = null;
            GatewaySensorRegistration? registration = null;
            if (setup?.SensorNodeId is int nodeId)
            {
                var node = state!.Node!;
                hardware = node.DeviceCode;
                foreach (var channel in bySetup[setup.Id])
                {
                    var reading = channel.Reading;
                    var measurement = line?.Measurements.FirstOrDefault(label => MatchesMeasurement(channel.SensorType, label)) ?? channel.SensorType.Code;
                    readings = [.. readings, new(measurement, channel.SensorType.Name, channel.SensorType.Unit,
                        channel.ChannelCode, reading?.Value, reading?.MeasuredAt)];
                }
                if (line?.DeploymentRole == "SENSOR")
                    registration = registrations.GetValueOrDefault(nodeId);
                connected = node.IsActive && line is not null && node.ZoneId == line.ZoneId && line.Measurements.Length > 0 &&
                    line.Measurements.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(
                        readings.Where(x => x.MeasuredAt != null).Select(x => x.MeasurementCode));
            }
            if (setup?.GatewayId is not null)
            {
                var gateway = state!.Gateway!;
                hardware = gateway.Code;
                gatewayType = gateway.GatewayType;
                connected = gateway.IsActive && gateway.LastSeenAt >= setup.ConfiguredAt;
            }
            if (setup?.UavId is not null)
            {
                var uav = state!.Uav!;
                hardware = uav.Code;
                connected = uav.Connected;
            }
            var boundary = line?.ZoneId is int zoneId ? layout.Zones.Single(x => x.Id == zoneId).Boundary : null;
            var positionConfirmed = setup is not null && line is not null;
            if (!positionConfirmed && line is { ZoneId: null } && scope.Pair is { } pair)
            {
                if (line.DeploymentRole == "UAV" && serial.Device.DeviceCode == pair.UavSerial) hardware = pair.UavCode;
                if (line.DeploymentRole == "UAV_GATEWAY" && serial.Device.DeviceCode == pair.PiSerial) hardware = pair.PiCode;
            }
            var passed = positionConfirmed && setup is { FunctionalCheck: true, Latitude: decimal lat, Longitude: decimal lng } &&
                connected && boundary != null && BoundaryGeometry.Covers(boundary, lat, lng);
            result.Add(new(serial.Id, serial.LineKey, line?.ZoneId, type.Id, type.Sku, type.Title,
                serial.Device.DeviceCode, line?.Measurements ?? [], hardware, setup?.Latitude, setup?.Longitude, passed, readings, setup?.Notes, setup?.SensorNodeId,
                setup?.RawGpsLatitude, setup?.RawGpsLongitude, setup?.PositionAdjustmentReason, line?.DeploymentRole,
                setup?.GatewayId, gatewayType, registration?.UavGatewayId, registration?.SensorGatewayId, null,
                line is { ZoneId: null } ? "FARM" : "ZONE", setup?.ConfirmedByUserId, setup?.ConfiguredAt, positionConfirmed,
                type.ImageType != null, followupTrip.HasValue && !positionConfirmed && serial.Report.TripId == followupTrip, setup?.Id,
                LatestReadings: readings, DriverCode: type.DriverCode, SensorBoardCode: BoardCode(type)));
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
        await RequireNoTestInProgressAsync(jobId, ct);
        await ApplyFaultAsync(scope, serialId, actor, input.ReplacementSerialId, input.Reason.Trim(), images, now, ct);
        scope.Job.Revision++;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<string?> ApplyFaultAsync(Scope scope, int serialId, int actor, int? replacementSerialId,
        string reason, EvidenceImageData[] images, DateTimeOffset now, CancellationToken ct)
    {
        var jobId = scope.Job.Id;
        var trip = await LatestTripAsync(jobId, ct);
        var issued = ApprovedSerials(jobId).Include(x => x.Device).Where(x => x.ReleasedAt == null && x.FieldUnavailableAt == null &&
            x.Device.Status == InventoryDeviceStatus.Issued);
        var serial = await issued.SingleOrDefaultAsync(x => x.Id == serialId && (x.ProposalLineId != null || x.RentalSupplementLineId != null || x.CropConversionLineNo != null), ct)
            ?? throw new ConflictException("Serial chính không còn thuộc nhiệm vụ.");
        if (await Faults.AnyAsync(x => x.StockSerialId == serialId, ct))
            throw new ConflictException("Serial đã được báo lỗi.");
        await RentalStock.LockTypesAsync(db, [serial.Device.ProductId], ct);
        string? replacementSerial = null;
        if (replacementSerialId is int replacementId)
        {
            var spare = await issued.SingleOrDefaultAsync(x => x.Id == replacementId && x.Id != serial.Id &&
                ((x.ProposalLineId == null && x.RentalSupplementLineId == null && x.CropConversionLineNo == null) ||
                 trip.SupplementSourceReportId != null && x.Report.TripId == trip.Id && serial.ProposalLineId != null &&
                 x.ProposalLineId == serial.ProposalLineId) &&
                x.Device.ProductId == serial.Device.ProductId &&
                !Setups.Any(setup => setup.StockSerialId == x.Id && setup.ReleasedAt == null) &&
                !Faults.Any(fault => fault.StockSerialId == x.Id || fault.ReplacementStockSerialId == x.Id), ct)
                ?? throw new ConflictException("Serial thay thế phải là thiết bị dự phòng đã xuất đúng SKU của nhiệm vụ.");
            spare.ProposalLineId = serial.ProposalLineId;
            spare.RentalSupplementLineId = serial.RentalSupplementLineId;
            spare.CropConversionLineNo = serial.CropConversionLineNo;
            replacementSerial = spare.Device.DeviceCode;
        }
        var setup = await Setups.Include(x => x.Channels).SingleOrDefaultAsync(x => x.StockSerialId == serialId && x.ReleasedAt == null, ct);
        if (setup?.EquipmentScope == "FARM" && scope.Pair is not null)
            await UnmountFailedEquipmentAsync(jobId, setup, actor, now, ct);
        if (setup is { ZoneId: not null, GatewayId: int failedGateway })
        {
            var registration = await db.GatewaySensorRegistrations.SingleOrDefaultAsync(r =>
                r.SensorGatewayId == failedGateway && r.RevokedAt == null &&
                Configurations.Any(c => c.JobId == jobId && c.SensorGatewaySetupId == setup.Id && c.RegistrationId == r.Id), ct);
            if (registration is not null)
            {
                registration.RevokedAt = now;
                registration.RevokedByUserId = actor;
            }
        }
        if (setup is not null) await ReleaseSetupAsync(setup, jobId, now, ct);
        if (Draft(trip.ReportDraftJson) is { Report.Wiring: { } wiring } draft &&
            wiring.Any(w => w.SensorSerialId == serialId || w.GatewaySerialId == serialId))
        {
            // The spare must have its own confirmed position before it can enter the new configuration.
            var remaining = wiring.Where(w => w.SensorSerialId != serialId && w.GatewaySerialId != serialId).ToArray();
            trip.ReportDraftJson = Write(draft with { Report = draft.Report with { Wiring = remaining }, SetupIssues = null });
            foreach (var row in await Configurations.Where(x => x.JobId == jobId && x.SupersededAt == null).ToArrayAsync(ct))
            {
                var cluster = ConfigurationView(row).Configuration;
                if (cluster.SensorGatewaySerialId == serialId || cluster.Sensors.Any(s => s.SerialId == serialId))
                    row.SupersededAt = now;
            }
        }
        Faults.Add(new InstallationDeviceFault
        {
            TripId = trip.Id, StockSerialId = serial.Id, ReplacementStockSerialId = replacementSerialId,
            ProposalLineId = serial.ProposalLineId, RentalSupplementLineId = serial.RentalSupplementLineId,
            CropConversionLineNo = serial.CropConversionLineNo, Reason = reason, CreatedAt = now, ReportedByUserId = actor, ImagesJson = Write(images)
        });
        // The device stays out of available stock until the warehouse receives it.
        Move(serial, actor, InventoryDeviceStatus.Damaged, "Thiết bị lỗi tại công trình, chờ bàn giao kiểm tra.", now);
        return replacementSerial;
    }

    private void Move(InstallationStockSerial serial, int actor, InventoryDeviceStatus status, string reason, DateTimeOffset now)
    {
        db.Add(new StockMovement { Device = serial.Device, InstallationStockReportId = serial.ReportId,
            ActorId = actor, PreviousStatus = serial.Device.Status, Status = status, Reason = reason, CreatedAt = now });
        serial.Device.Status = status;
    }

    private IQueryable<InstallationStockSerial> StockReturnQuery(int jobId, InstallationTrip trip) =>
        ApprovedSerials(jobId).Where(serial => serial.ReleasedAt == null &&
            (!Setups.Any(setup => setup.StockSerialId == serial.Id && setup.ReleasedAt == null)) &&
            (Faults.Any(fault => fault.StockSerialId == serial.Id && fault.TripId == trip.Id) ||
             (serial.Report.TripId == trip.Id || serial.Report.TripId == null && trip.Number == 1) &&
             serial.Device.Status == InventoryDeviceStatus.Issued));

    private async Task FinishStockReturnAsync(int jobId, InstallationTrip trip, FieldStockReturn[]? returns,
        int actor, DateTimeOffset now, CancellationToken ct)
    {
        var candidates = await StockReturnQuery(jobId, trip).Include(row => row.Report).Include(row => row.Device).ToArrayAsync(ct);
        // Older clients only record the trip milestone. They never release warehouse stock.
        returns ??= candidates.Select(row => new FieldStockReturn(row.Id, "missing")).ToArray();
        var byId = candidates.ToDictionary(row => row.Id);
        var incompleteReport = await db.InstallationReports.Where(x => x.FieldTripId == trip.Id && x.JobId == jobId &&
            x.FieldComplete == false && x.Approved != false).OrderByDescending(x => x.Revision)
            .Select(x => x.FieldSnapshotJson).FirstOrDefaultAsync(ct);
        var managedReturn = Snapshot(incompleteReport)?.Shortages is not null;
        if (returns.Length != candidates.Length || returns.Any(row => row is null) || returns.Select(row => row.SerialId).Distinct().Count() != returns.Length ||
            returns.Any(row => !byId.ContainsKey(row.SerialId) || row.Condition is not ("good" or "damaged" or "missing")))
            throw new ValidationException("Xác nhận tình trạng từng serial trong danh sách thiết bị mang về.");
        if (candidates.Length == 0) return;
        await RentalStock.LockTypesAsync(db, candidates.Select(row => row.Device.ProductId).Distinct().ToArray(), ct);
        var available = new HashSet<int>();
        var managedReports = candidates.Select(s => s.Report).Distinct()
            .Where(r => InstallationStockRepository.DeclaredReturns(r) != null).ToHashSet();
        foreach (var entry in returns)
        {
            var serial = byId[entry.SerialId];
            var reason = entry.Reason?.Trim();
            if (reason?.Length > 900 || entry.Condition == "damaged" &&
                serial.Device.Status != InventoryDeviceStatus.Damaged && string.IsNullOrEmpty(reason))
                throw new ValidationException("Nhập nguyên nhân cho thiết bị mới phát hiện hỏng, tối đa 900 ký tự.");
            if (entry.Condition == "good" && (serial.LineKey != null && !managedReturn || serial.Device.Status != InventoryDeviceStatus.Issued))
                throw new ConflictException("Chỉ thiết bị chưa sử dụng, còn tốt và đủ điều kiện bàn giao mới được hoàn khả dụng.");
            if (managedReports.Contains(serial.Report))
            {
                if (entry.Condition == "missing" && string.IsNullOrWhiteSpace(reason))
                    throw new ValidationException("Ghi rõ nguyên nhân chưa hoàn trả hoặc thất lạc.");
                serial.FieldUnavailableAt = now;
                continue;
            }
            if (entry.Condition == "missing")
            {
                if (managedReturn && serial.LineKey != null) serial.FieldUnavailableAt = now;
                Move(serial, actor, serial.Device.Status, "Chưa hoàn trả khi xác nhận về trụ sở.", now);
                continue;
            }
            serial.ReleasedAt = now;
            var good = entry.Condition == "good";
            Move(serial, actor, good ? InventoryDeviceStatus.Available : InventoryDeviceStatus.Damaged,
                good ? "KTV đã hoàn trả thiết bị chưa sử dụng còn tốt." : "KTV đã hoàn trả thiết bị hỏng, chờ kiểm tra." +
                    (string.IsNullOrEmpty(reason) ? "" : " " + reason), now);
            if (good) available.Add(serial.Device.ProductId);
        }
        foreach (var group in returns.GroupBy(item => byId[item.SerialId].Report).Where(g => managedReports.Contains(g.Key)))
            InstallationStockRepository.DeclareReturns(group.Key, group.Select(item => item with { Reason = item.Reason?.Trim() }));
        await db.SaveChangesAsync(ct);
        if (available.Count > 0) await RentalStock.GrantInstallationSupplementsAsync(db, available.ToArray(), now, ct);
    }

    private async Task<(InstallationStockSerial Serial, FieldStockReturn Item)[]> PendingReturnsAsync(int jobId, CancellationToken ct)
    {
        var serials = await ApprovedSerials(jobId).Include(x => x.Report).Include(x => x.Device)
            .Where(x => x.ReleasedAt == null && !Setups.Any(s => s.StockSerialId == x.Id && s.ReleasedAt == null) &&
                Trips.Any(t => t.JobId == jobId && t.ReturnedAt != null &&
                    (x.Report.TripId == t.Id || x.Report.TripId == null && t.Number == 1)))
            .ToArrayAsync(ct);
        return serials.GroupBy(s => s.Report).SelectMany(group =>
            group.Join(InstallationStockRepository.DeclaredReturns(group.Key) ?? [],
                s => s.Id, item => item.SerialId, (s, item) => (s, item))).ToArray();
    }

    private async Task<FieldStockReturnCandidate[]> WarehousePendingAsync(int jobId, CancellationToken ct)
    {
        var rows = await PendingReturnsAsync(jobId, ct);
        if (rows.Length == 0) return [];
        var ids = rows.Select(x => x.Serial.Device.ProductId).Distinct().ToArray();
        var types = await db.Set<InventoryDeviceType>().Where(t => ids.Contains(t.Id))
            .Select(t => new { t.Id, t.Title, t.Sku }).ToDictionaryAsync(t => t.Id, ct);
        return rows.Select(x => new FieldStockReturnCandidate(x.Serial.Id, x.Serial.Device.DeviceCode,
            types[x.Serial.Device.ProductId].Title, types[x.Serial.Device.ProductId].Sku, x.Item.Condition,
            x.Item.Condition == "good", x.Item.Reason)).ToArray();
    }

    public async Task ReceiveBatchAsync(int jobId, int actor, FieldVersion input, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var scope = await ScopeAsync(jobId, actor, true, ct, returning: true);
        Require(scope, true, input.ExpectedRevision);
        if (input.StockReturns is not { Length: > 0 and <= 1000 } items ||
            items.Any(x => x is null) || items.Select(x => x.SerialId).Distinct().Count() != items.Length)
            throw new ValidationException("Chọn các thiết bị cần đối soát, mỗi mã một lần.");
        var pending = (await PendingReturnsAsync(jobId, ct)).ToDictionary(x => x.Serial.Id);
        var available = new HashSet<int>();
        await RentalStock.LockTypesAsync(db, pending.Values.Select(x => x.Serial.Device.ProductId).Distinct().ToArray(), ct);
        foreach (var item in items)
        {
            if (!pending.TryGetValue(item.SerialId, out var row) || row.Item.Condition != item.Condition ||
                item.Condition is not ("good" or "damaged" or "missing") ||
                row.Serial.Device.Status is not (InventoryDeviceStatus.Issued or InventoryDeviceStatus.Damaged) ||
                item.Condition == "good" && row.Serial.Device.Status != InventoryDeviceStatus.Issued)
                throw new ConflictException("Thiết bị không thuộc danh sách chờ đối soát hoặc tình trạng đã thay đổi.");
            var status = item.Condition switch
            {
                "good" => InventoryDeviceStatus.Available,
                "damaged" => InventoryDeviceStatus.Damaged,
                _ => InventoryDeviceStatus.WaitingRepair
            };
            row.Serial.ReleasedAt = now;
            Move(row.Serial, actor, status, item.Condition == "good" ? "Kho xác nhận nhận lại thiết bị tốt." :
                (item.Condition == "damaged" ? "Kho xác nhận thiết bị hỏng. " : "Thất lạc, cách ly chờ kiểm tra. ") + row.Item.Reason, now);
            if (status == InventoryDeviceStatus.Available) available.Add(row.Serial.Device.ProductId);
        }
        scope.Job.Revision++;
        await db.SaveChangesAsync(ct);
        if (available.Count > 0) await RentalStock.GrantInstallationSupplementsAsync(db, available.ToArray(), now, ct);
        await tx.CommitAsync(ct);
    }

    public async Task ReceiveStockAsync(int jobId, int serialId, int actor, FieldVersion input, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var scope = await ScopeAsync(jobId, actor, true, ct, returning: true);
        Require(scope, true, input.ExpectedRevision);
        if (scope.Crop is not null && input.StockReturns is [{ } returned] && returned.SerialId == serialId)
        {
            if (returned.Condition is not ("good" or "damaged") || returned.Reason?.Trim() is not { Length: > 0 and <= 850 } inspection)
                throw new ValidationException("Chọn tình trạng thực nhận và ghi kết quả kiểm tra serial thu hồi.");
            var recovered = await CropReturns(scope).Include(x => x.Device).SingleOrDefaultAsync(x => x.Id == serialId, ct)
                ?? throw new ConflictException("Serial không thuộc danh sách thu hồi của công tác đã hoàn tất.");
            await RentalStock.LockTypesAsync(db, [recovered.Device.ProductId], ct);
            recovered.ReleasedAt = now;
            var inspectedStatus = returned.Condition == "good" ? InventoryDeviceStatus.Available : InventoryDeviceStatus.Damaged;
            Move(recovered, actor, inspectedStatus, $"Nhận serial thu hồi từ công tác chuyển cây #{jobId}. {inspection}", now);
            scope.Job.Revision++;
            await db.SaveChangesAsync(ct);
            if (inspectedStatus == InventoryDeviceStatus.Available)
                await RentalStock.GrantInstallationSupplementsAsync(db, [recovered.Device.ProductId], now, ct);
            await transaction.CommitAsync(ct);
            return;
        }
        var serial = await ApprovedSerials(jobId).Include(x => x.Device).Include(x => x.Report).SingleOrDefaultAsync(x => x.Id == serialId &&
            x.ReleasedAt == null, ct) ?? throw new ConflictException("Serial không thuộc danh sách bàn giao còn hiệu lực.");
        if (InstallationStockRepository.DeclaredReturns(serial.Report) is not null ||
            await Setups.AnyAsync(x => x.StockSerialId == serialId && x.ReleasedAt == null, ct))
            throw new ConflictException("Thiết bị đã lắp hoặc cần đối soát trong danh sách hoàn trả.");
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

    private async Task<FieldFaultView[]> FaultViewsAsync(int jobId, CancellationToken ct, Layout? layout = null)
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
                TypeId = type.Id, type.Sku, type.Title, HasImage = type.ImageType != null, NeedsReceipt = serial.ReleasedAt == null })
            .ToArrayAsync(ct);
        return faults.Select(x => new FieldFaultView(x.fault.StockSerialId, x.fault.LineKey, x.Serial, x.Replacement,
            x.fault.Reason, x.fault.CreatedAt, x.fault.ImagesJson is { } json ? Read<EvidenceImageData[]>(json) : [],
            x.TypeId, x.Sku, x.NeedsReceipt, x.fault.SupplementRequestedAt != null, x.fault.SupplementReservedAt != null,
            ZoneId: layout?.Lines.SingleOrDefault(line => line.Id == x.fault.LineKey)?.ZoneId,
            ReportedByUserId: x.fault.ReportedByUserId, Name: x.Title, HasImage: x.HasImage)).ToArray();
    }
}
