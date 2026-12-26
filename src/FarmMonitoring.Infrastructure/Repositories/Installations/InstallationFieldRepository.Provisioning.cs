using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    private static readonly string[] ProvisioningErrors = ["INVALID_PAYLOAD", "HASH_MISMATCH", "WRONG_TARGET",
        "STALE_CONFIGURATION", "UNSUPPORTED_DRIVER", "UNSUPPORTED_CONFIGURATION", "PAYLOAD_TOO_LARGE",
        "STORAGE_FAILURE", "APPLY_FAILED", "CAPABILITY_MISMATCH"];

    private IQueryable<SensorConfigurationRevision> ProvisioningRows(int gatewayId) => db.Set<SensorConfigurationRevision>()
        .Where(row => !db.Set<SensorConfigurationRevision>().Any(newer => newer.JobId == row.JobId &&
            newer.SensorGatewaySetupId == row.SensorGatewaySetupId && newer.Version > row.Version) &&
            db.InstallationJobs.Any(job => job.Id == row.JobId && job.Status == InstallationJobStatus.IN_PROGRESS) &&
            Trips.Any(trip => trip.JobId == row.JobId && trip.InstallationStartedAt != null && trip.InstallationCompletedAt == null &&
                !Trips.Any(newer => newer.JobId == trip.JobId && newer.Number > trip.Number)) &&
            Setups.Any(setup => setup.Id == row.SensorGatewaySetupId && setup.ReleasedAt == null &&
                db.GatewaySensorRegistrations.Any(reg => reg.SensorGatewayId == setup.GatewayId &&
                    reg.UavGatewayId == gatewayId && reg.SensorNodeId == row.SensorNodeId && reg.RevokedAt == null &&
                    reg.UavGateway.IsActive && reg.SensorGateway.IsActive && reg.SensorNode.IsActive)));

    // Only constructed after ConfigurationCurrentAsync within the read-only readiness snapshot.
    private sealed record GroundPreview(Scope Scope, InstallationGatewayConfiguration Cluster);

    private async Task<bool> ProvisioningCurrentAsync(SensorConfigurationRevision row, int gatewayId, DateTimeOffset now,
        CancellationToken ct, GroundPreview? preview = null)
    {
        var contextRow = await (from jobRow in db.InstallationJobs.AsNoTracking()
            join requestRow in db.InstallationRequests on jobRow.InstallationRequestId equals requestRow.Id
            from setupRow in Setups
            from clusterRow in Configurations.Where(c => c.JobId == jobRow.Id &&
                c.SensorGatewaySetupId == setupRow.Id && c.SupersededAt == null).DefaultIfEmpty()
            where jobRow.Id == row.JobId && setupRow.Id == row.SensorGatewaySetupId
            select new
            {
                jobRow.Id, jobRow.TechnicianId, requestRow.FarmId, requestRow.OwnerId, setupRow.StockSerialId,
                Cluster = clusterRow == null ? null : new
                {
                    clusterRow.Id, clusterRow.PayloadJson, clusterRow.SavedByUserId, clusterRow.SavedAt
                },
                ActiveFarm = db.Farms.Any(f => f.Id == requestRow.FarmId && f.IsActive),
                Stale = Configurations.Any(c => c.JobId == row.JobId && c.SensorGatewaySetupId == row.SensorGatewaySetupId &&
                    c.SupersededAt != null && c.SupersededAt > row.SavedAt)
            }).AsNoTracking().SingleAsync(ct);
        if (contextRow.Stale) return false;
        var job = new InstallationJob { Id = contextRow.Id, TechnicianId = contextRow.TechnicianId };
        var request = new InstallationRequest { FarmId = contextRow.FarmId, OwnerId = contextRow.OwnerId };
        var cluster = contextRow.Cluster;
        if (preview != null && (cluster?.Id != preview.Cluster.Id || preview.Scope.Job.Id != job.Id ||
            preview.Scope.Job.TechnicianId != job.TechnicianId || preview.Cluster.Registration.UavGatewayId != gatewayId ||
            preview.Cluster.SensorGatewaySetupId != row.SensorGatewaySetupId)) return false;
        var configuration = cluster is null ? null : Read<FieldClusterConfiguration>(cluster.PayloadJson);
        if (cluster is not null && configuration?.SetupSensors is not null &&
            (cluster.SavedByUserId != job.TechnicianId || row.SavedAt < cluster.SavedAt)) return false;
        if (!contextRow.ActiveFarm)
        {
            if (cluster is null || row.SavedByUserId != job.TechnicianId) return false;
            var serial = contextRow.StockSerialId;
            try
            {
                var scope = preview?.Scope ?? await ScopeAsync(job.Id, job.TechnicianId, false, ct, includeLayout: false);
                if (!scope.Technician || scope.Request.Farm.IsActive) return false;
                var target = await BootstrapTargetAsync(scope, serial, now, ct, preview);
                if (target.GatewayId != gatewayId || target.SensorNodeId != row.SensorNodeId) return false;
            }
            catch (Exception e) when (e is ConflictException or AccessDeniedException or NotFoundException) { return false; }
        }
        // On an inactive farm BootstrapTargetAsync already checked this Pi setup and any
        // reuse entitlement in this same snapshot. Writers must still recheck live state.
        if (preview is null || contextRow.ActiveFarm)
        {
            var uavSetup = await ConnectionSetups(request.FarmId).AsNoTracking()
                .Where(x => x.GatewayId == gatewayId).Select(x => new { x.StockSerial.Report.JobId }).SingleOrDefaultAsync(ct);
            if (uavSetup is null || uavSetup.JobId != row.JobId && !await CanReuseGatewayAsync(request, gatewayId, now, ct)) return false;
        }
        if (cluster is not null && configuration?.MountedUavId is null ||
            !await db.Gateways.AnyAsync(x => x.Id == gatewayId && x.UavId != null &&
                db.Uavs.Any(uav => uav.Id == x.UavId && uav.IsActive), ct))
        {
            if (cluster is null) return false;
            if (preview is null)
            {
                var ground = await DeviceConfigurationRows(gatewayId).AsNoTracking().SingleOrDefaultAsync(x =>
                    x.Id == cluster.Id && x.Registration.UavGatewayId == gatewayId, ct);
                if (ground is null || !await ConfigurationCurrentAsync(ground, now, ct)) return false;
            }
        }
        DynamicContext context;
        try { context = await DynamicContextAsync(new(job, request, false, false), contextRow.StockSerialId, now, ct); }
        catch (Exception e) when (e is ConflictException or NotFoundException) { return false; }
        var payload = Read<DynamicSensorPayload>(row.PayloadJson);
        return context.BlockedReason is null && context.Registration!.UavGatewayId == gatewayId &&
            context.Registration.SensorNodeId == payload.SensorNodeId && context.Registration.NodeCode == payload.SensorNodeCode &&
            context.Registration.SensorGatewayId == payload.SensorGatewayId && context.Registration.GatewayCode == payload.SensorGatewayCode &&
            context.GatewaySetup.ZoneId == payload.ZoneId && request.FarmId == payload.FarmId &&
            context.Report!.FirmwareVersion == payload.FirmwareVersion && context.Report.ManifestHash == payload.ManifestHash &&
            payload.Sensors.All(sensor => context.Options.Any(option => option.Available && option.SetupId == sensor.SetupId &&
                option.SerialId == sensor.SerialId && option.Serial == sensor.Serial && option.DriverId == sensor.DriverId &&
                option.DriverCode == sensor.DriverCode && option.DriverVersion == sensor.DriverVersion));
    }

    private async Task<SensorProvisioningOffer> ProvisioningViewAsync(SensorConfigurationRevision row, int gatewayId, CancellationToken ct)
    {
        // JSONB does not preserve lexical whitespace. Recreate exactly the saved canonical byte sequence.
        var json = DynamicSensorRules.Canonical(JsonSerializer.Deserialize<JsonElement>(row.PayloadJson));
        if (DynamicSensorRules.Hash(json) != row.PayloadHash) throw new ConflictException("Kiểm tra tính toàn vẹn của cấu hình không thành công.");
        var receipt = await db.Set<SensorProvisioningReceipt>().AsNoTracking()
            .Where(x => x.ConfigurationId == row.Id && x.GatewayId == gatewayId).OrderByDescending(x => x.Id)
            .Select(x => new { x.Status, x.ErrorCode, x.AcknowledgedAt }).FirstOrDefaultAsync(ct);
        return new(row.Id, row.JobId, row.Version, row.PayloadHash, json, receipt?.Status ?? "SAVED",
            receipt?.ErrorCode ?? "", receipt?.AcknowledgedAt);
    }

    public async Task<SensorProvisioningOffer[]> SensorProvisioningAsync(int gatewayId, int afterId, DateTimeOffset now, CancellationToken ct)
    {
        if (afterId < 0) throw new ValidationException("Mã bản ghi bắt đầu (afterId) phải lớn hơn hoặc bằng 0.");
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var rows = await ProvisioningRows(gatewayId).AsNoTracking().Where(x => x.Id > afterId).OrderBy(x => x.Id).ToArrayAsync(ct);
        foreach (var row in rows)
            if (await ProvisioningCurrentAsync(row, gatewayId, now, ct)) return [await ProvisioningViewAsync(row, gatewayId, ct)];
        return [];
    }

    public async Task<SensorProvisioningOffer> AcknowledgeSensorProvisioningAsync(int gatewayId, int configurationId,
        SensorProvisioningAck input, DateTimeOffset now, CancellationToken ct)
    {
        var error = input.ErrorCode ?? "";
        if (input.Version <= 0 || input.PayloadHash is null ||
            (input.Status != "APPLIED" && input.Status != "ERROR") ||
            (input.Status == "APPLIED" ? error != "" : !ProvisioningErrors.Contains(error)))
            throw new ValidationException("Xác nhận cấp cấu hình không hợp lệ.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7040501)", ct);
        await FlightReservation.LockAsync(db, ct);
        var row = await ProvisioningRows(gatewayId).SingleOrDefaultAsync(x => x.Id == configurationId, ct)
            ?? throw new NotFoundException("Chưa có cấu hình khả dụng cho bộ thu này.");
        await db.InstallationJobs.FromSqlInterpolated($"SELECT * FROM installation_jobs WHERE id = {row.JobId} FOR UPDATE").LoadAsync(ct);
        // Revocation uses a row update, so serialize it with the final identity check and receipt insert.
        await db.GatewaySensorRegistrations.FromSqlInterpolated($"SELECT * FROM gateway_sensor_registrations WHERE \"UavGatewayId\" = {gatewayId} AND \"SensorNodeId\" = {row.SensorNodeId} AND \"RevokedAt\" IS NULL FOR UPDATE").LoadAsync(ct);
        if (!await ProvisioningRows(gatewayId).AnyAsync(x => x.Id == configurationId, ct) ||
            !await ProvisioningCurrentAsync(row, gatewayId, now, ct)) throw new ConflictException("Cấu hình không còn hiện hành.");
        var payload = Read<DynamicSensorPayload>(row.PayloadJson);
        if (input.Version != row.Version || input.PayloadHash != row.PayloadHash ||
            input.SensorGatewayId != payload.SensorGatewayId || input.SensorNodeId != row.SensorNodeId)
            throw new ConflictException("Thiết bị xác nhận không khớp với thiết bị được cấp cấu hình.");
        var receipts = db.Set<SensorProvisioningReceipt>().Where(x => x.ConfigurationId == row.Id && x.GatewayId == gatewayId);
        var view = await ProvisioningViewAsync(row, gatewayId, ct);
        if (view.Status == "APPLIED" && input.Status != "APPLIED") throw new ConflictException("Không thể hạ phiên bản cấu hình đã áp dụng.");
        var duplicate = await receipts.AsNoTracking().SingleOrDefaultAsync(x => x.Status == input.Status && x.ErrorCode == error, ct);
        if (duplicate is not null)
        {
            await tx.CommitAsync(ct);
            return view with { Status = duplicate.Status, ErrorCode = duplicate.ErrorCode, AcknowledgedAt = duplicate.AcknowledgedAt };
        }
        else
        {
            db.Add(new SensorProvisioningReceipt { ConfigurationId = row.Id, GatewayId = gatewayId,
                SensorGatewayId = payload.SensorGatewayId, SensorNodeId = row.SensorNodeId, Version = row.Version,
                PayloadHash = row.PayloadHash, Status = input.Status, ErrorCode = error, AcknowledgedAt = now });
            await db.SaveChangesAsync(ct);
        }
        view = await ProvisioningViewAsync(row, gatewayId, ct);
        await tx.CommitAsync(ct);
        return view;
    }
}
