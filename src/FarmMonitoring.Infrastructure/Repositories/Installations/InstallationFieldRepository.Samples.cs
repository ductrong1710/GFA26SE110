using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationFieldRepository
{
    private static decimal SampleValue(string measurement) => measurement switch
    {
        "air_temperature" => 26.5m,
        "air_humidity" => 64m,
        "soil_moisture" => 50m,
        _ => throw new ConflictException("Chưa có dữ liệu mẫu cho loại cảm biến này.")
    };

    // Only issued proposal items. Spares, returned and faulty devices cannot stand in for a missing serial.
    private Task<InstallationSampleDevice[]> SampleInventoryAsync(int jobId, CancellationToken ct) =>
        (from serial in IssuedFieldSerials(jobId)
         join product in db.Set<InventoryDeviceType>() on serial.Device.ProductId equals product.Id
         where serial.ProposalLineId.HasValue
         orderby serial.Id
         select new InstallationSampleDevice(serial.Id, serial.ProposalLineId!.Value, product.Id,
             serial.Device.DeviceCode, product.DriverCode)).ToArrayAsync(ct);

    private static bool IsInventorySample(InstallationTestAttempt? attempt) =>
        attempt?.State == InstallationTestState.Simulated &&
        Read<InstallationTestSnapshot>(attempt.SnapshotJson).SampleDevices is { Length: > 0 };

    private static bool MatchesPlan(Layout layout, InstallationSampleDevice[] devices) =>
        devices.Length > 0 && devices.Length == layout.Lines.Sum(l => l.Quantity) &&
        layout.Lines.All(line => devices.Count(d => d.LineId == line.Id && d.TypeId == line.TypeId) == line.Quantity);

    private async Task<InstallationTestView> InventorySampleAsync(Scope scope, Layout layout, InstallationTrip trip,
        InstallationTestAttempt? last, Guid executionId, DateTimeOffset now, CancellationToken ct)
    {
        var jobId = scope.Job.Id;
        if (await OpenGround.AnyAsync(x => x.JobId == jobId && x.ExpiresAt > now, ct))
            throw new ConflictException("Chờ phiên kiểm thử mặt đất kết thúc trước khi tạo dữ liệu mẫu.");
        if (last is not null && IsFromTrip(last, trip))
        {
            if (last.State != InstallationTestState.Simulated)
                throw new ConflictException("Đã có lượt kiểm thử thật trong chuyến này.");
            if (IsInventorySample(last) && await TestPermitsCompletionAsync(last, now, ct)) return TestView(last);
        }

        var devices = await SampleInventoryAsync(jobId, ct);
        if (!MatchesPlan(layout, devices))
            throw new ConflictException("Cần cấp phát đủ thiết bị theo phương án đã duyệt trước khi tạo dữ liệu mẫu.");
        var lines = layout.Lines.ToDictionary(l => l.Id);
        var channels = new List<InstallationTestChannel>();
        var targets = new List<InstallationTestSensorTarget>();
        // Negative identifiers are local to this snapshot. No physical setup, gateway, ACK or flight is created.
        foreach (var device in devices)
        {
            var line = lines[device.LineId];
            // Legacy proposals can carry measurement codes without a deployment role.
            if (line.DeploymentRole is "SENSOR_GATEWAY" or "UAV" or "UAV_GATEWAY" ||
                line.DeploymentRole != "SENSOR" && line.Measurements.Length == 0 && device.DriverCode is null) continue;
            if (line.ZoneId is not int zone || !layout.Zones.Any(z => z.Id == zone))
                throw new ConflictException("Cảm biến chưa thuộc khu vực đã duyệt.");
            var measurements = InstallationHardwareCatalog.Driver(device.DriverCode)?.Measurements ?? line.Measurements;
            var target = new List<InstallationTestMeasurement>();
            foreach (var measurement in measurements)
            {
                var id = -(channels.Count + 1);
                channels.Add(new(id, 0, device.SerialId, $"sample_{device.SerialId}_{measurement}", measurement,
                    measurement == "air_temperature" ? "°C" : "%", line.Name));
                target.Add(new(id, measurement));
            }
            targets.Add(new(-device.SerialId, device.Serial, zone, 0, target));
        }
        if (targets.Count == 0 || layout.Zones.Any(z => !targets.Any(t => t.ZoneId == z.Id)))
            throw new ConflictException("Cần cảm biến đã cấp phát cho từng khu vực.");
        var snapshot = new InstallationTestSnapshot(0, scope.Request.Farm.Name, layout.Zones, [], [.. channels],
            SampleDevices: devices);
        var attempt = new InstallationTestAttempt
        {
            InstallationJobId = jobId, FarmId = scope.Request.FarmId, TechnicianId = scope.Job.TechnicianId,
            Number = (last?.Number ?? 0) + 1, ExecutionId = executionId, PreparedAt = now,
            State = InstallationTestState.Simulated, SnapshotJson = Write(snapshot),
            ResultsJson = Write(new TestEvidence([], TripId: trip.Id))
        };
        db.Add(attempt);
        await db.SaveChangesAsync(ct);
        var observations = channels.Select(c => new InstallationTestObservation(attempt.Id, c.Id,
            $"sample-{attempt.Id}-{c.SerialId}", SampleValue(c.Measurement), now, true));
        var results = InstallationTestEvaluation.Evaluate(attempt.Id, now, now, true, targets, observations);
        if (results.Any(r => r.Status != InstallationTestSensorStatus.Passed))
            throw new ConflictException("Dữ liệu mẫu không đủ kênh cho cảm biến đã cấp phát.");
        attempt.ResultsJson = Write(new TestEvidence([], results, TripId: trip.Id));
        await db.SaveChangesAsync(ct);
        return TestView(attempt);
    }
}
