using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    private async Task<Dictionary<int, string>> PrepareWiringAsync(int jobId, int actor, int revision,
        FieldWiring[] wiring, DateTimeOffset now, CancellationToken ct, bool validatedLocalEspBoards = false)
    {
        await RequireNoTestInProgressAsync(jobId, ct);
        var issues = new Dictionary<int, string>();
        var tx = db.Database.CurrentTransaction!;
        var active = await Configurations.Where(x => x.JobId == jobId && x.SupersededAt == null).ToArrayAsync(ct);
        // A first installation cannot reuse a Pi from another job. Keep the validated draft
        // without building each setup or rolling back savepoints. LinkFarmAsync will prepare it.
        if (validatedLocalEspBoards && active.Length == 0 && wiring.Length > 0 &&
            !await Setups.AnyAsync(s => s.StockSerial.Report.JobId == jobId && s.ReleasedAt == null && s.GatewayId != null, ct))
            return wiring.Select(w => w.GatewaySerialId).Distinct().ToDictionary(id => id, _ => ConfirmPiFirst);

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
                var setup = await SetupOptionsAsync(jobId, serial, actor, now, ct);
                if (setup.BlockedReason is not null) throw new ConflictException(setup.BlockedReason);
                if (setup.Gateways.Length != 1)
                    throw new ConflictException("Hãy xác nhận một bộ thu Raspberry Pi trong phần thiết bị cấp nông trại.");
                var sensors = new List<DynamicSensorInput>();
                foreach (var w in group.OrderBy(w => w.SensorSerialId))
                {
                    var option = setup.Sensors.SingleOrDefault(s => s.SerialId == w.SensorSerialId)
                        ?? throw new ConflictException("Kiểm tra serial và vị trí cảm biến trong Zone.");
                    if (option.Definition is { } definition) sensors.Add(AutomaticWiring.Sensor(w, definition));
                }
                // Publish the validated physical mapping even when the firmware catalog isn't ready.
                // Never send partial driver settings or synthesize a capability report.
                var pendingDriver = sensors.Count != group.Count();
                if (pendingDriver) await EnsureSetupIdentityAsync(setup.Scope, serial, now, ct);
                var input = new FieldClusterInput(revision, setup.Gateways.Single().SerialId,
                    group.OrderBy(w => w.SensorSerialId).Select(w => new FieldClusterSensorInput(w.SensorSerialId, SignalPin: w.Pin)).ToArray(),
                    pendingDriver ? null : sensors.ToArray());
                var cluster = await SaveClusterAsync(jobId, serial, actor, input, now, ct);
                if (pendingDriver)
                {
                    issues[serial] = "Đã lưu đấu nối. Chờ driver firmware tương thích. Kiểm tra manifest đã phát hành và báo cáo ESP8266 rồi nhấn Thử lại.";
                    await tx.ReleaseSavepointAsync("prepare_gateway", ct);
                    continue;
                }
                // Keep the installation intent even when a real capability report has not arrived yet.
                await tx.ReleaseSavepointAsync("prepare_gateway", ct);
                await tx.CreateSavepointAsync("prepare_gateway", ct);
                // No firmware revision can be applied before the first capability report.
                // A positive match still requires the full identity, firmware and scope checks below.
                if (!await Configurations.AnyAsync(c => c.Id == cluster.Id && db.GatewayDriverReports.Any(r =>
                    r.SourceGatewayId == c.Registration.SensorGatewayId && r.GatewayId == c.Registration.UavGatewayId), ct))
                {
                    await tx.ReleaseSavepointAsync("prepare_gateway", ct);
                    continue;
                }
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
