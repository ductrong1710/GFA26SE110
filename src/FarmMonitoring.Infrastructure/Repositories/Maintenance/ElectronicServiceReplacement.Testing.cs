using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static partial class ElectronicServiceReplacement
{
    private static readonly JsonSerializerOptions Json = ElectronicRentalFlow.Json;

    private static async Task GuardTestFlightAsync(AppDbContext db, InstallationDeviceSetup setup, CancellationToken ct)
    {
        var attempts = await db.Set<InstallationTestAttempt>().AsNoTracking().Where(a =>
            a.State == InstallationTestState.Prepared || a.State == InstallationTestState.Flying || a.State == InstallationTestState.Syncing)
            .Select(a => a.SnapshotJson).ToArrayAsync(ct);
        if (attempts.Select(json => JsonSerializer.Deserialize<InstallationTestSnapshot>(json, Json)!).Any(snapshot =>
                snapshot.GatewayId == setup.GatewayId || snapshot.Configurations.Any(c =>
                    setup.UavId.HasValue && c.Configuration.MountedUavId == setup.UavId || c.Configuration.SensorGatewaySerialId == setup.StockSerialId ||
                    c.Configuration.Sensors.Any(s => s.SetupId == setup.Id))))
            throw new ConflictException("Chờ hoàn tất lần kiểm thử đang giữ thiết bị.");
    }

    private static async Task BindSensorAsync(AppDbContext db, InstallationDeviceSetup old, InstallationDeviceSetup setup,
        ServicePlan plan, int actor, DateTimeOffset now, CancellationToken ct)
    {
        await RentalRetrievalRepository.GuardFlightAvailabilityAsync(db, null, null, old.SensorNodeId, now, ct);
        var candidates = await db.Set<InstallationGatewayConfiguration>().Include(c => c.Registration)
            .Where(c => c.HardwareInvalidatedAt == old.ReleasedAt && c.SupersededAt == null &&
                c.Registration.SensorNodeId == old.SensorNodeId).ToArrayAsync(ct);
        var source = candidates.SingleOrDefault(c => InstallationFieldRepository.ConfigurationView(c).Configuration.Sensors.Any(s => s.SetupId == old.Id));
        if (source == null)
        {
            if (await HasCatalogTestAsync(db, old, ct))
                throw new ConflictException("Chưa tìm được cấu hình MF02 đúng serial và node tại mốc tháo.");
            var history = JsonSerializer.Deserialize<NetworkSnapshot>(plan.EvidenceJson, Json)!;
            if (history.Registrations.Length > 0)
                await RestoreRegistrationsAsync(db, history, old, setup, actor, now, ct);
            await BindChannelsAsync(db, old, setup, old.SensorNodeId!.Value, ct);
            return;
        }
        var previous = InstallationFieldRepository.ConfigurationView(source);
        var payload = previous.Configuration;
        if (!payload.WiringValidated || payload.ZoneId != setup.ZoneId ||
            !await db.Set<InstallationDeviceSetup>().AnyAsync(s => s.Id == source.SensorGatewaySetupId && s.ReleasedAt == null, ct) ||
            !await db.Set<InstallationDeviceSetup>().AnyAsync(s => s.Id == source.UavGatewaySetupId && s.ReleasedAt == null, ct))
            throw new ConflictException("Cấu hình hoặc liên kết hai gateway đã thay đổi.");
        var registration = source.Registration;
        if (registration.RevokedAt != null)
        {
            if (registration.RevokedAt != old.ReleasedAt || await db.GatewaySensorRegistrations.AnyAsync(x => x.RevokedAt == null &&
                (x.SensorNodeId == registration.SensorNodeId || x.SensorGatewayId == registration.SensorGatewayId), ct))
                throw new ConflictException("Đăng ký của node hoặc gateway đã thay đổi.");
            registration = new GatewaySensorRegistration { SensorNodeId = registration.SensorNodeId,
                SensorGatewayId = registration.SensorGatewayId, UavGatewayId = registration.UavGatewayId, RegisteredAt = now, RegisteredByUserId = actor };
            db.Add(registration);
        }
        await BindChannelsAsync(db, old, setup, registration.SensorNodeId, ct);
        var updated = payload with { Sensors = payload.Sensors.Select(s => s.SetupId == old.Id
            ? s with { SetupId = setup.Id, SerialId = setup.StockSerialId, Serial = plan.SpareCode!,
                Latitude = setup.Latitude!.Value, Longitude = setup.Longitude!.Value } : s).ToArray() };
        var json = JsonSerializer.Serialize(updated, Json);
        source.SupersededAt = now;
        db.Add(new InstallationGatewayConfiguration { ServicePlanId = plan.Id, Registration = registration,
            SensorGatewaySetupId = source.SensorGatewaySetupId, UavGatewaySetupId = source.UavGatewaySetupId,
            Version = source.Version + 1, PayloadJson = json,
            PayloadHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant(), SavedByUserId = actor, SavedAt = now });
    }

    private static async Task BindChannelsAsync(AppDbContext db, InstallationDeviceSetup old, InstallationDeviceSetup setup, int nodeId, CancellationToken ct)
    {
        setup.SensorNodeId = nodeId;
        var bindings = old.Channels.Where(c => c.ReleasedAt == old.ReleasedAt).Select(c => c.SensorChannelId).ToArray();
        if (await db.Set<InstallationChannelBinding>().AnyAsync(b => bindings.Contains(b.SensorChannelId) && b.ReleasedAt == null, ct))
            throw new ConflictException("Kênh cảm biến đã được liên kết lại hoặc chưa được cấu hình.");
        setup.Channels = bindings.Select(id => new InstallationChannelBinding { SensorChannelId = id }).ToList();
        await db.SensorNodes.Where(n => n.Id == setup.SensorNodeId).ExecuteUpdateAsync(p => p.SetProperty(n => n.IsActive, true), ct);
        await db.SensorChannels.Where(c => bindings.Contains(c.Id)).ExecuteUpdateAsync(p => p.SetProperty(c => c.IsActive, true), ct);
        db.Add(setup);
        await db.SaveChangesAsync(ct);
    }

    private static async Task<InstallationGatewayConfiguration> CheckedConfigurationAsync(AppDbContext db, int planId, CancellationToken ct, int? configId = null)
    {
        var config = await db.Set<InstallationGatewayConfiguration>().Include(c => c.Registration).ThenInclude(r => r.UavGateway)
            .SingleOrDefaultAsync(c => c.ServicePlanId == planId && (!configId.HasValue || c.Id == configId) && c.UavGatewayAcknowledgedAt != null &&
                c.SensorGatewayAcknowledgedAt != null && c.SupersededAt == null && c.HardwareInvalidatedAt == null &&
                c.Registration.RevokedAt == null && c.Registration.SensorNode.IsActive && c.Registration.SensorGateway.IsActive &&
                c.Registration.UavGateway.IsActive && c.UavGatewaySetup.ReleasedAt == null && c.SensorGatewaySetup.ReleasedAt == null, ct)
            ?? throw new ConflictException("Chờ ACK của cả hai gateway trên cấu hình hiện hành.");
        var payload = InstallationFieldRepository.ConfigurationView(config).Configuration;
        var ids = payload.Sensors.Select(s => s.SetupId).ToArray();
        if (payload.MountedUavId is not int mountedId || config.Registration.UavGateway.UavId != mountedId ||
            await db.Set<InstallationDeviceSetup>().CountAsync(s => ids.Contains(s.Id) && s.ReleasedAt == null &&
                s.StockSerial.ReleasedAt == null && s.StockSerial.Device.Status == InventoryDeviceStatus.Issued &&
                s.SensorNodeId == config.Registration.SensorNodeId && s.ZoneId == payload.ZoneId, ct) != ids.Length)
            throw new ConflictException("Liên kết phần cứng đã thay đổi sau khi cấp cấu hình.");
        return config;
    }

    private static async Task<string> PrepareTestAsync(AppDbContext db, ServicePlan plan, InstallationDeviceSetup setup,
        DeviceIncident incident, int actor, DateTimeOffset now, CancellationToken ct)
    {
        var config = await CheckedConfigurationAsync(db, plan.Id, ct);
        var version = InstallationFieldRepository.ConfigurationView(config);
        var gateway = config.Registration.UavGatewayId;
        var active = await db.Set<InstallationTestAttempt>().Where(a => a.State == InstallationTestState.Prepared ||
            a.State == InstallationTestState.Flying || a.State == InstallationTestState.Syncing).Select(a => a.SnapshotJson).ToArrayAsync(ct);
        await RentalRetrievalRepository.GuardFlightAvailabilityAsync(db, gateway, version.Configuration.MountedUavId!.Value, setup.SensorNodeId, now, ct);
        if (active.Select(json => JsonSerializer.Deserialize<InstallationTestSnapshot>(json, Json)!).Any(snapshot =>
            snapshot.GatewayId == gateway || snapshot.Configurations.Any(c => c.Configuration.MountedUavId == version.Configuration.MountedUavId)))
            throw new ConflictException("Gateway hoặc UAV đang được sử dụng cho một lượt bay khác.");
        var channels = new List<InstallationTestChannel>();
        foreach (var sensor in version.Configuration.Sensors)
        {
            var actual = await (from binding in db.Set<InstallationChannelBinding>()
                join channel in db.SensorChannels on binding.SensorChannelId equals channel.Id
                where binding.SetupId == sensor.SetupId && binding.ReleasedAt == null && channel.IsActive
                select new { channel.Id, channel.ChannelCode, channel.SensorType.Unit }).ToDictionaryAsync(x => x.ChannelCode, ct);
            foreach (var expected in sensor.Channels)
            {
                if (!actual.TryGetValue(expected.ChannelCode, out var found))
                    throw new ConflictException("Kênh đo đã thay đổi sau khi cấp cấu hình.");
                channels.Add(new(found.Id, config.Id, sensor.SerialId, found.ChannelCode, expected.MeasurementCode, found.Unit));
            }
        }
        var zone = await db.Zones.Where(z => z.Id == setup.ZoneId && z.FarmId == incident.FarmId)
            .Select(z => new { z.Id, z.Name, Farm = z.Farm.Name }).SingleAsync(ct);
        var snapshot = new InstallationTestSnapshot(gateway, zone.Farm, [new FieldZone(zone.Id, zone.Name, null, null)], [version], [.. channels]);
        var number = await db.Set<InstallationTestAttempt>().Where(a => a.ServicePlanId == plan.Id).MaxAsync(a => (int?)a.Number, ct) ?? 0;
        db.Add(new InstallationTestAttempt { ServicePlanId = plan.Id, FarmId = incident.FarmId, TechnicianId = actor, Number = number + 1,
            ExecutionId = Guid.NewGuid(), PreparedAt = now, SnapshotJson = JsonSerializer.Serialize(snapshot, Json) });
        return $"Đã chuẩn bị lần kiểm MF02 số {number + 1} cho {plan.SpareCode}.";
    }

    private static async Task RequirePassedAsync(AppDbContext db, ServicePlan plan, InstallationDeviceSetup setup, CancellationToken ct)
    {
        var config = await CheckedConfigurationAsync(db, plan.Id, ct);
        var attempt = await db.Set<InstallationTestAttempt>().Where(a => a.ServicePlanId == plan.Id).OrderByDescending(a => a.Number).FirstOrDefaultAsync(ct);
        if (attempt?.State == InstallationTestState.Synchronized)
        {
            var view = InstallationFieldRepository.TestView(attempt);
            if (view.Snapshot.Configurations.Any(c => c.Id == config.Id && c.Hash == config.PayloadHash) &&
                view.Results?.Any(r => r.Target.SetupId == setup.Id && r.Target.Serial == plan.SpareCode && r.Status == InstallationTestSensorStatus.Passed) == true)
                return;
        }
        throw new ConflictException("MF02 chưa kiểm đạt đúng serial và cấu hình của phương án.");
    }
}
