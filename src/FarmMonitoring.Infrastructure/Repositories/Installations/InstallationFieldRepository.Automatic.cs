using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    private async Task<Dictionary<int, string>> PrepareWiringAsync(int jobId, int actor, int revision,
        FieldWiring[] wiring, DateTimeOffset now, CancellationToken ct)
    {
        await RequireNoTestInProgressAsync(jobId, ct);
        var issues = new Dictionary<int, string>();
        var tx = db.Database.CurrentTransaction!;
        var active = await Configurations.Where(x => x.JobId == jobId && x.SupersededAt == null).ToArrayAsync(ct);
        // Retire both sides of a move before binding either side. Never reuse an old ACK after a failed rebuild.
        foreach (var row in active)
        {
            var cluster = ConfigurationView(row).Configuration;
            if (AutomaticWiring.Matches(cluster, wiring)) continue;
            row.SupersededAt = now;
            var removed = cluster.Sensors.Where(s => !wiring.Any(w => w.SensorSerialId == s.SerialId &&
                w.GatewaySerialId == cluster.SensorGatewaySerialId)).Select(s => s.SetupId).ToArray();
            foreach (var setup in await Setups.Include(s => s.Channels).Where(s => removed.Contains(s.Id) &&
                s.ReleasedAt == null && s.StockSerial.Report.JobId == jobId).ToArrayAsync(ct))
            {
                foreach (var link in setup.Channels.Where(c => c.ReleasedAt == null)) link.ReleasedAt = now;
                setup.SensorNodeId = null;
                setup.FunctionalCheck = false;
            }
        }
        await db.SaveChangesAsync(ct);
        foreach (var group in wiring.GroupBy(w => w.GatewaySerialId).OrderBy(g => g.Key))
        {
            var serial = group.Key;
            await tx.CreateSavepointAsync("prepare_gateway", ct);
            try
            {
                var setup = await DeviceSetupAsync(jobId, serial, actor, now, ct);
                if (setup.BlockedReason is not null) throw new ConflictException(setup.BlockedReason);
                if (setup.Gateways.Length != 1)
                    throw new ConflictException("Cần quản trị viên xác định duy nhất một Raspberry Pi đã liên kết UAV.");
                var sensors = group.OrderBy(w => w.SensorSerialId).Select(w =>
                {
                    var option = setup.Sensors.SingleOrDefault(s => s.SerialId == w.SensorSerialId);
                    if (option?.Definition is not { } definition)
                        throw new ConflictException(option?.BlockedReason ?? "Kiểm tra serial, vị trí và driver cảm biến trong Zone.");
                    return AutomaticWiring.Sensor(w, definition);
                }).ToArray();
                var input = new FieldClusterInput(revision, setup.Gateways.Single().SerialId,
                    group.Select(w => new FieldClusterSensorInput(w.SensorSerialId, SignalPin: w.Pin)).ToArray(), sensors);
                var cluster = await SaveClusterAsync(jobId, serial, actor, input, now, ct);
                // Keep the installation intent even when a real capability report has not arrived yet.
                await tx.ReleaseSavepointAsync("prepare_gateway", ct);
                await tx.CreateSavepointAsync("prepare_gateway", ct);
                var scope = await ScopeAsync(jobId, actor, false, ct);
                var context = await DynamicContextAsync(scope, serial, now, ct);
                if (context.BlockedReason is null)
                {
                    var head = await db.Set<SensorConfigurationRevision>().AsNoTracking()
                        .Where(r => r.JobId == jobId && r.SensorGatewaySetupId == context.GatewaySetup.Id)
                        .OrderByDescending(r => r.Version).FirstOrDefaultAsync(ct);
                    if (head is null || head.SavedAt < cluster.SavedAt)
                        await SaveDynamicSensorsCoreAsync(jobId, serial, actor,
                            new(revision, head?.Version ?? 0, cluster.Configuration.SetupSensors!, 2), now, ct, cluster.Hash);
                }
            }
            catch (Exception ex) when (ex is ConflictException or ValidationException or NotFoundException)
            {
                await tx.RollbackToSavepointAsync("prepare_gateway", ct);
                db.ChangeTracker.Clear();
                issues[serial] = ex.Message;
            }
            await tx.ReleaseSavepointAsync("prepare_gateway", ct);
        }
        return issues;
    }
}
