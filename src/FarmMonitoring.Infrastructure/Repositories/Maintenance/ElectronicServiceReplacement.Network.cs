using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static partial class ElectronicServiceReplacement
{
    private sealed record NetworkSnapshot(int? MountedUav, int[] MountedGateways, int[] Registrations, int[] Configurations);

    private static Task<bool> HasCatalogTestAsync(AppDbContext db, InstallationDeviceSetup setup, CancellationToken ct) =>
        db.Set<InventoryDeviceType>().AnyAsync(p => p.Id == setup.StockSerial.Device.ProductId &&
            (p.DriverCode != null || p.FirmwareDriverId != null || p.MeasurementsJson != null && p.MeasurementsJson != "[]"), ct);

    private static Task<bool> HasSensorTestAsync(AppDbContext db, InstallationDeviceSetup setup, CancellationToken ct) =>
        db.Set<InstallationGatewayConfiguration>().AnyAsync(c => setup.SensorNodeId != null && c.ServicePlanId == setup.ServicePlanId, ct);

    private static async Task<string> CaptureNetworkAsync(AppDbContext db, InstallationDeviceSetup old, DeviceIncident incident, DateTimeOffset now, CancellationToken ct)
    {
        var mounted = old.GatewayId.HasValue ? await db.Gateways.Where(g => g.Id == old.GatewayId).Select(g => g.UavId).SingleAsync(ct) : null;
        var gateways = await db.Gateways.Where(g => old.UavId.HasValue && g.UavId == old.UavId).Select(g => g.Id).ToArrayAsync(ct);
        var registrations = await db.GatewaySensorRegistrations.Where(r => r.RevokedAt == null &&
            (old.GatewayId != null && (r.UavGatewayId == old.GatewayId || r.SensorGatewayId == old.GatewayId) ||
                old.SensorNodeId != null && r.SensorNodeId == old.SensorNodeId || gateways.Contains(r.UavGatewayId)))
            .Select(r => new { r.Id, FarmId = r.SensorNode.Zone.FarmId, r.UavGatewayId }).ToArrayAsync(ct);
        if (registrations.Any(r => r.FarmId != incident.FarmId))
            throw new ConflictException("Có liên kết gateway thuộc nông trại khác. Kiểm tra lại phạm vi trước khi tháo.");
        var ids = registrations.Select(r => r.Id).ToArray();
        var relayIds = registrations.Select(r => r.UavGatewayId).Concat(gateways).Distinct().ToArray();
        foreach (var relay in relayIds)
            await RentalRetrievalRepository.GuardFlightAvailabilityAsync(db, relay, null, null, now, ct);
        var rows = await db.Set<InstallationGatewayConfiguration>().Where(c => ids.Contains(c.RegistrationId) && c.SupersededAt == null &&
            c.HardwareInvalidatedAt == null).ToArrayAsync(ct);
        var affected = rows.Where(c => old.SensorNodeId == null ||
            InstallationFieldRepository.ConfigurationView(c).Configuration.Sensors.Any(s => s.SetupId == old.Id)).ToArray();
        var priorPlans = affected.Select(c => c.ServicePlanId).OfType<int>().ToArray();
        if (await db.ServicePlans.AnyAsync(p => priorPlans.Contains(p.Id) && p.Status != ServicePlanStatus.APPLIED, ct))
            throw new ConflictException("Cụm thiết bị đang chờ nghiệm thu một lần thay khác.");
        if (old.SensorNodeId.HasValue && affected.Length == 0 && await HasCatalogTestAsync(db, old, ct))
            throw new ConflictException("Chưa có cấu hình MF02 cho cảm biến. KTV đối chiếu cấu hình hiện tại trước khi tháo.");
        foreach (var config in affected) config.HardwareInvalidatedAt = now;
        return JsonSerializer.Serialize(new NetworkSnapshot(mounted, gateways, ids, affected.Select(c => c.Id).ToArray()), Json);
    }

    private static async Task<Dictionary<int, GatewaySensorRegistration>> RestoreRegistrationsAsync(AppDbContext db, NetworkSnapshot snapshot,
        InstallationDeviceSetup old, InstallationDeviceSetup setup, int actor, DateTimeOffset now, CancellationToken ct)
    {
        var links = await db.GatewaySensorRegistrations.Where(r => snapshot.Registrations.Contains(r.Id)).ToArrayAsync(ct);
        var result = new Dictionary<int, GatewaySensorRegistration>();
        foreach (var link in links)
        {
            var relay = old.GatewayId == link.UavGatewayId ? setup.GatewayId!.Value : link.UavGatewayId;
            var ground = old.GatewayId == link.SensorGatewayId ? setup.GatewayId!.Value : link.SensorGatewayId;
            if (link.RevokedAt == null && relay == link.UavGatewayId && ground == link.SensorGatewayId) { result.Add(link.Id, link); continue; }
            if (link.RevokedAt != old.ReleasedAt || await db.GatewaySensorRegistrations.AnyAsync(r => r.RevokedAt == null &&
                (r.SensorGatewayId == ground || r.SensorNodeId == link.SensorNodeId), ct))
                throw new ConflictException("Đăng ký gateway đã đổi. KTV cần đối chiếu lại liên kết tại vườn.");
            var registration = new GatewaySensorRegistration { SensorNodeId = link.SensorNodeId, UavGatewayId = relay, SensorGatewayId = ground,
                RegisteredAt = now, RegisteredByUserId = actor };
            db.Add(registration);
            result.Add(link.Id, registration);
        }
        return result;
    }

    private static async Task TransferNetworkAsync(AppDbContext db, InstallationDeviceSetup old, InstallationDeviceSetup setup,
        ServicePlan plan, int actor, DateTimeOffset now, CancellationToken ct)
    {
        var snapshot = JsonSerializer.Deserialize<NetworkSnapshot>(plan.EvidenceJson, Json)!;
        var relays = await db.GatewaySensorRegistrations.Where(r => snapshot.Registrations.Contains(r.Id))
            .Select(r => r.UavGatewayId).Distinct().ToArrayAsync(ct);
        foreach (var relay in relays)
            await RentalRetrievalRepository.GuardFlightAvailabilityAsync(db, relay, snapshot.MountedUav, null, now, ct);
        var mounts = await db.Gateways.Where(g => snapshot.MountedGateways.Contains(g.Id) || setup.GatewayId != null && g.Id == setup.GatewayId).ToArrayAsync(ct);
        foreach (var gateway in mounts)
        {
            var target = setup.UavId ?? snapshot.MountedUav;
            if (!gateway.IsActive || gateway.UavId != null && gateway.UavId != old.UavId && gateway.UavId != target)
                throw new ConflictException("Liên kết UAV và gateway đã đổi trước khi lắp.");
            if (EquipmentService.ApplyUavAssignment(gateway, target, actor, now) is { } history) db.Add(history);
        }
        var links = await RestoreRegistrationsAsync(db, snapshot, old, setup, actor, now, ct);
        var sources = await db.Set<InstallationGatewayConfiguration>().Where(c => snapshot.Configurations.Contains(c.Id)).ToArrayAsync(ct);
        foreach (var source in sources)
        {
            if (source.HardwareInvalidatedAt != old.ReleasedAt || source.SupersededAt != null)
                throw new ConflictException("Cấu hình cụm đã đổi kể từ lúc tháo serial.");
            var prior = InstallationFieldRepository.ConfigurationView(source).Configuration;
            var replacesRelay = source.UavGatewaySetupId == old.Id;
            var replacesGround = source.SensorGatewaySetupId == old.Id;
            var payload = prior with { MountedUavId = setup.UavId ?? prior.MountedUavId,
                UavGatewaySerialId = replacesRelay ? setup.StockSerialId : prior.UavGatewaySerialId,
                UavGatewaySerial = replacesRelay ? plan.SpareCode! : prior.UavGatewaySerial,
                Latitude = replacesGround ? setup.Latitude ?? prior.Latitude : prior.Latitude,
                Longitude = replacesGround ? setup.Longitude ?? prior.Longitude : prior.Longitude,
                SensorGatewaySerialId = replacesGround ? setup.StockSerialId : prior.SensorGatewaySerialId,
                SensorGatewaySerial = replacesGround ? plan.SpareCode! : prior.SensorGatewaySerial };
            var json = JsonSerializer.Serialize(payload, Json);
            source.SupersededAt = now;
            db.Add(new InstallationGatewayConfiguration { ServicePlanId = plan.Id, Registration = links[source.RegistrationId], Version = source.Version + 1,
                SensorGatewaySetupId = replacesGround ? setup.Id : source.SensorGatewaySetupId, UavGatewaySetupId = replacesRelay ? setup.Id : source.UavGatewaySetupId,
                PayloadJson = json, PayloadHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant(), SavedByUserId = actor, SavedAt = now });
        }
    }

    private static async Task CheckEvidenceAsync(AppDbContext db, ServicePlan plan, InstallationDeviceSetup setup, CancellationToken ct)
    {
        if (await HasSensorTestAsync(db, setup, ct)) { await RequirePassedAsync(db, plan, setup, ct); return; }
        var snapshot = JsonSerializer.Deserialize<NetworkSnapshot>(plan.EvidenceJson, Json)!;
        var ids = await db.Set<InstallationGatewayConfiguration>().Where(c => c.ServicePlanId == plan.Id).Select(c => c.Id).ToArrayAsync(ct);
        if (ids.Length != snapshot.Configurations.Length)
            throw new ConflictException("Chưa chuyển đủ cấu hình của các cụm thuộc công việc.");
        foreach (var id in ids) await CheckedConfigurationAsync(db, plan.Id, ct, id);
    }
}
