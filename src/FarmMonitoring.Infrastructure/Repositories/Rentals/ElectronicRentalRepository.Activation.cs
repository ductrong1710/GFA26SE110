using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Farms;
using FluentValidation;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ElectronicRentalRepository
{
    private sealed record ActivationTestEvidence(InstallationTestSensorResult[]? Results, InstallationTestRemediation[]? Remediations);
    private sealed record AcceptedEquipment(FieldDevice[] Devices, InstallationGeometry? ActualGeometry = null, int GeometryVersion = 0, int? BasisTestId = null);

    // Keep the rental tracked for writes, but only read the latest non-revoked signature.
    // Filtering to signed versions before ordering would incorrectly accept an older signature.
    private sealed record RentalSignoff(ElectronicRental Rental, DateTimeOffset? AcceptedAt);

    private static IQueryable<RentalSignoff> WithSignature(IQueryable<ElectronicRental> rows) =>
        rows.Select(r => new RentalSignoff(r, r.Documents.Where(d => d.RevokedAt == null)
            .OrderByDescending(d => d.Version).Select(d => d.AcceptedAt).FirstOrDefault()));

    private static async Task<InstallationAcceptance> RequireAcceptedAsync(AppDbContext db, RentalSignoff signoff, CancellationToken ct)
    {
        var rental = signoff.Rental;
        if (signoff.AcceptedAt is null || rental.RequestId is null || rental.AcceptanceId is not int acceptanceId)
            throw new ConflictException("Cần xác nhận hợp đồng và nghiệm thu lắp đặt trước khi thanh toán.");
        var acceptance = await db.Set<InstallationAcceptance>().Include(x => x.Report).Include(x => x.Job)
            .SingleOrDefaultAsync(x => x.Id == acceptanceId && x.Job.InstallationRequestId == rental.RequestId
                && x.Outcome == InstallationAcceptanceOutcome.Accepted && x.DecidedById == rental.Request!.OwnerId
                && x.Report.FieldComplete == true && x.Report.Approved == true && x.Report.FieldTripId != null, ct)
            ?? throw new ConflictException("Cần biên bản nghiệm thu hợp lệ.");
        if (await db.InstallationReports.AnyAsync(x => x.JobId == acceptance.JobId && x.Revision > acceptance.ReportRevision, ct))
            throw new ConflictException("Báo cáo lắp đặt đã thay đổi.");
        return acceptance;
    }

    public async Task RetryActivationAsync(int user, int id, CancellationToken ct)
    {
        await AccessAsync(await ActorAsync(user, ct), id, false, ct);
        if (!await TryActivateAsync(db, id, clock.GetUtcNow(), ct))
            throw new ConflictException("Hợp đồng chưa đủ điều kiện kích hoạt. Vui lòng kiểm tra hồ sơ và trạng thái thanh toán.");
    }

    internal static async Task<bool> TryActivateAsync(AppDbContext db, int id, DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            // Match customer acceptance's lock order (owner -> job -> rental). Acceptance
            // commits before calling activation, so locking the rental first here can
            // deadlock with a second decision that already holds the job and needs rental.
            var lockTarget = await (from candidate in db.Set<ElectronicRental>().AsNoTracking()
                join request in db.InstallationRequests.AsNoTracking() on candidate.RequestId equals (int?)request.Id
                join round in db.Set<InstallationAcceptance>().AsNoTracking() on candidate.AcceptanceId equals (int?)round.Id
                where candidate.Id == id
                select new { request.OwnerId, RequestId = request.Id, round.JobId })
                .SingleOrDefaultAsync(ct);
            if (lockTarget is null) return false;
            await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {lockTarget.OwnerId} FOR UPDATE").LoadAsync(ct);
            var job = await db.InstallationJobs.FromSqlInterpolated(
                $"SELECT * FROM installation_jobs WHERE id = {lockTarget.JobId} FOR UPDATE")
                .SingleOrDefaultAsync(ct);
            if (job is null || job.InstallationRequestId != lockTarget.RequestId) return false;
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM electronic_rentals WHERE id = {id} FOR UPDATE", ct);
            var signoff = await WithSignature(db.Set<ElectronicRental>().Where(x => x.Id == id)
                .Include(x => x.Proposal).Include(x => x.Request).ThenInclude(x => x!.Farm)).SingleAsync(ct);
            var rental = signoff.Rental;
            await db.Entry(rental).ReloadAsync(ct);
            if (rental.ActivatedAt.HasValue) return true;
            if (rental.CancellationJson is not null || rental.Request is null || rental.BalanceVnd < 0 || rental.BalanceVnd > 0 && rental.BalanceVerifiedAt is null) return false;
            if (!await ElectronicRentalFlow.HasVerifiedDepositAsync(db, rental, ct) ||
                await BalanceAttempts(db, id).AnyAsync(x => x.Status != "SUCCEEDED" &&
                    (x.ProviderCode == "00" || x.Status == "RECONCILIATION_REQUIRED" || x.Status == "PENDING" || x.Status == "CREATING"), ct) ||
                rental.BalanceVnd > 0 && !await BalanceAttempts(db, id).AnyAsync(x => x.Status == "SUCCEEDED" &&
                    x.AmountVnd == rental.BalanceVnd && x.ProviderAmountVnd == x.AmountVnd && x.PaidAt != null && x.VerifiedAt != null, ct))
                return false;
            var acceptance = await RequireAcceptedAsync(db, signoff, ct);
            var snapshot = ReadSnapshot(rental);
            var zoneLinks = JsonSerializer.Deserialize<Dictionary<int, int>>(rental.Request.SurveyZoneLinksJson!, ElectronicRentalFlow.Json)!;
            var report = JsonSerializer.Deserialize<AcceptedEquipment>(acceptance.Report.FieldSnapshotJson!, ElectronicRentalFlow.Json)!;
            if (snapshot.FarmEquipment is not null && report.BasisTestId is null) return false;
            HashSet<int>? verifiedSensorSetups = null;
            InstallationTestSnapshot? farmTest = null;
            if (report.BasisTestId is int basisId)
            {
                var latest = await db.Set<InstallationTestAttempt>().AsNoTracking()
                    .Where(x => x.InstallationJobId == acceptance.JobId).OrderByDescending(x => x.Number).FirstOrDefaultAsync(ct);
                if (latest?.Id != basisId || latest.FarmId != rental.Request.FarmId ||
                    latest.State != InstallationTestState.Synchronized || latest.ResultsJson is null) return false;
                var evidence = JsonSerializer.Deserialize<ActivationTestEvidence>(latest.ResultsJson, ElectronicRentalFlow.Json);
                if (evidence?.Results is not { Length: > 0 } results || evidence.Remediations is { Length: > 0 } ||
                    results.Any(result => result.Status != InstallationTestSensorStatus.Passed)) return false;
                verifiedSensorSetups = results.Select(result => result.Target.SetupId).ToHashSet();
                if (snapshot.FarmEquipment is not null)
                    farmTest = JsonSerializer.Deserialize<InstallationTestSnapshot>(latest.SnapshotJson, ElectronicRentalFlow.Json);
            }
            var actual = report.ActualGeometry;
            if (report.GeometryVersion > 0 || actual is not null)
            {
                if (actual is null || actual.FarmId != rental.Request.FarmId ||
                    !snapshot.Zones.Select(x => x.SurveyZoneId).Order().SequenceEqual(zoneLinks.Keys.Order()) ||
                    !actual.ReadyFor(zoneLinks.Values)) return false;
                InstallationGeometryValidation.ValidateTopology(actual.Farm!.Boundary, actual.Zones);
            }
            var equipment = report.Devices.Where(x => x.LineId.HasValue && (x.ZoneId.HasValue || x.EquipmentScope == "FARM") &&
                (verifiedSensorSetups is null ? x.Passed : x.PositionConfirmed)).ToArray();
            var serialIds = equipment.Select(x => x.SerialId).ToArray();
            var setups = await db.Set<InstallationDeviceSetup>().Include(x => x.StockSerial).ThenInclude(x => x.Device)
                .Where(x => serialIds.Contains(x.StockSerialId) && x.ReleasedAt == null &&
                    (verifiedSensorSetups != null || x.FunctionalCheck) &&
                    x.StockSerial.Report.JobId == acceptance.JobId && x.StockSerial.Report.Status == InstallationStockReportStatus.Approved &&
                    x.StockSerial.ReleasedAt == null && x.StockSerial.Device.Status == InventoryDeviceStatus.Issued).ToArrayAsync(ct);
            var farmDevices = snapshot.FarmEquipment?.Devices ?? [];
            if (serialIds.Distinct().Count() != serialIds.Length ||
                equipment.Length != snapshot.Zones.Sum(x => x.Devices.Sum(d => d.Snapshot.Quantity)) + farmDevices.Sum(d => d.Snapshot.Quantity) ||
                equipment.Length != setups.Length) return false;
            if (verifiedSensorSetups is not null &&
                !verifiedSensorSetups.SetEquals(setups.Where(x => x.SensorNodeId.HasValue &&
                    equipment.Any(d => d.SerialId == x.StockSerialId && d.Passed)).Select(x => x.Id)))
                return false;
            var uavGatewayIds = await db.Gateways.Where(x => x.GatewayType == "UAV_GATEWAY").Select(x => x.Id).ToHashSetAsync(ct);
            var shared = setups.Where(x => x.EquipmentScope == "FARM").ToArray();
            var sharedTypeIds = shared.Select(x => x.StockSerial.Device.ProductId).Distinct().ToArray();
            var sharedSkus = await db.Set<InventoryDeviceType>().Where(x => sharedTypeIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Sku, ct);
            if (shared.Any(x => x.FarmId != rental.Request.FarmId || x.ZoneId != null ||
                    !equipment.Any(d => d.SerialId == x.StockSerialId && d.EquipmentScope == "FARM" && d.ZoneId == null &&
                        d.TypeId == x.StockSerial.Device.ProductId && d.Sku == sharedSkus.GetValueOrDefault(x.StockSerial.Device.ProductId))) ||
                !MatchesAssets(farmDevices, shared, sharedSkus)) return false;
            foreach (var line in farmDevices)
            {
                var assigned = shared.Where(x => x.StockSerial.Device.ProductId == line.Snapshot.InventoryDeviceTypeId).ToArray();
                if (line.Snapshot.DeploymentRole is not ("UAV" or "UAV_GATEWAY") ||
                    (line.Snapshot.DeploymentRole == "UAV" ? assigned.Any(x => x.UavId == null || x.GatewayId != null)
                        : assigned.Any(x => x.UavId != null || x.GatewayId is not int gatewayId || !uavGatewayIds.Contains(gatewayId))))
                    return false;
            }
            var stockTypeIds = setups.Select(x => x.StockSerial.Device.ProductId).Distinct().ToArray();
            var stockTypes = await db.Set<InventoryDeviceType>().Where(x => stockTypeIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => new { x.Sku, x.DeploymentRole }, ct);
            if (snapshot.FarmEquipment is not null && (farmTest is null ||
                !shared.Any(setup => setup.GatewayId == farmTest.GatewayId) ||
                !farmTest.Zones.Select(zone => zone.Id).Order().SequenceEqual(zoneLinks.Values.Order()))) return false;
            var farmAssetSetupIds = setups.Where(x => x.EquipmentScope == "FARM" || x.UavId != null ||
                    x.GatewayId is int gatewayId && uavGatewayIds.Contains(gatewayId)).Select(x => x.Id).ToHashSet();
            var boundariesToPublish = new List<(Zone Zone, BoundaryPolygon Boundary)>();
            var terms = new List<ElectronicRentalZone>();
            foreach (var zone in snapshot.Zones)
            {
                if (!zoneLinks.TryGetValue(zone.SurveyZoneId, out var zoneId) || zone.RentalMonths is not int months ||
                    await db.Zones.SingleOrDefaultAsync(x => x.Id == zoneId && x.FarmId == rental.Request.FarmId, ct) is not { } operationalZone) return false;
                var installed = setups.Where(x => x.EquipmentScope == "ZONE" && x.ZoneId == zoneId &&
                    equipment.Any(d => d.SerialId == x.StockSerialId && d.ZoneId == zoneId && d.EquipmentScope == "ZONE")).ToArray();
                if (installed.Length != zone.Devices.Sum(x => x.Snapshot.Quantity)) return false;
                if (verifiedSensorSetups is not null && installed.Any(setup =>
                    {
                        var typeId = setup.StockSerial.Device.ProductId;
                        var catalog = stockTypes[typeId];
                        var device = equipment.Single(x => x.SerialId == setup.StockSerialId);
                        return device.ZoneId != zoneId || device.TypeId != typeId || device.Sku != catalog.Sku ||
                            !zone.Devices.Any(line => line.Snapshot.InventoryDeviceTypeId == typeId &&
                                line.Snapshot.Sku == device.Sku && line.Snapshot.DeploymentRole == device.DeploymentRole) ||
                            (device.DeploymentRole == "SENSOR_GATEWAY" && (setup.GatewayId is null || uavGatewayIds.Contains(setup.GatewayId.Value))) ||
                            (device.DeploymentRole == "SENSOR" && !verifiedSensorSetups.Contains(setup.Id));
                    })) return false;
                var expectedCounts = zone.Devices.GroupBy(x => x.Snapshot.InventoryDeviceTypeId)
                    .ToDictionary(x => x.Key ?? 0, x => x.Sum(d => d.Snapshot.Quantity));
                if (expectedCounts.ContainsKey(0) || installed.GroupBy(x => x.StockSerial.Device.ProductId)
                    .Any(group => expectedCounts.GetValueOrDefault(group.Key) != group.Count())) return false;
                if (actual is not null)
                {
                    var boundary = actual.Zones.Single(x => x.ZoneId == zoneId).Shape.Boundary!;
                    if (installed.Any(setup => setup.Latitude is not decimal lat || setup.Longitude is not decimal lng ||
                        !equipment.Any(device => device.SerialId == setup.StockSerialId &&
                        device.Latitude == setup.Latitude && device.Longitude == setup.Longitude) ||
                        !BoundaryGeometry.Covers(boundary, lat, lng))) return false;
                    boundariesToPublish.Add((operationalZone, boundary));
                }
                terms.Add(new ElectronicRentalZone
                {
                    ZoneId = zoneId, SurveyZoneId = zone.SurveyZoneId, Months = months, StartsAt = now,
                    EndsAt = CalendarMonths(now, months), CropFlexLimitVnd = zone.CropFlex?.SupportLimitVnd ?? 0,
                    Serials = installed.Where(x => !farmAssetSetupIds.Contains(x.Id))
                        .Select(x => new RentalInstalledSerial { SetupId = x.Id }).ToList()
                });
            }
            var nodeLocations = setups.Where(x => x.SensorNodeId.HasValue).GroupBy(x => x.SensorNodeId!.Value)
                .ToDictionary(group => group.Key, group => group.Select(x => x.ZoneId).Distinct().ToArray());
            var nodeIds = nodeLocations.Keys.ToArray();
            var nodes = actual is null ? [] : await db.SensorNodes.Where(x => nodeIds.Contains(x.Id)).ToArrayAsync(ct);
            if (actual is not null && (nodes.Length != nodeIds.Length || nodes.Any(node =>
                nodeLocations[node.Id].Length != 1 || nodeLocations[node.Id][0] != node.ZoneId))) return false;
            var end = terms.Max(x => x.EndsAt);
            var rentalContract = new RentalContract
            {
                InstallationJobId = acceptance.JobId, FarmId = rental.Request.FarmId, OwnerId = rental.Request.OwnerId,
                StartAt = now, EndAt = end, Status = RentalStatus.ACTIVE, CreatedAt = now
            };
            rentalContract.History.Add(new RentalHistory { Action = "ACTIVATED", StartAt = now, EndAt = end, CreatedAt = now,
                Note = $"Kích hoạt hợp đồng điện tử HĐ-{id} sau nghiệm thu và xác minh thanh toán." +
                    (actual is null ? "" : $" Công bố ranh giới từ báo cáo #{acceptance.ReportId}, phiên bản {acceptance.ReportRevision}.") });
            if (actual?.Farm?.Boundary is { } farmBoundary)
            {
                var farm = rental.Request.Farm;
                farm.BoundaryGeoJson = BoundaryGeometry.Serialize(farmBoundary);
                (farm.Latitude, farm.Longitude) = BoundaryGeometry.Center(farmBoundary);
                farm.UpdatedAt = now;
                foreach (var (zone, boundary) in boundariesToPublish)
                {
                    zone.BoundaryGeoJson = BoundaryGeometry.Serialize(boundary);
                    (zone.CenterLatitude, zone.CenterLongitude) = BoundaryGeometry.Center(boundary);
                    zone.UpdatedAt = now;
                }
                await InstalledNodeLocations.PublishAsync(db, setups, nodes, now, ct);
            }
            if (verifiedSensorSetups is not null)
            {
                // The approved field report and its synchronized test are the functional check for these setups.
                foreach (var setup in setups) setup.FunctionalCheck = true;
            }
            rental.RentalContract = rentalContract;
            rental.Zones.AddRange(terms);
            rental.FarmSerials.AddRange(setups.Where(x => farmAssetSetupIds.Contains(x.Id))
                .Select(x => new ElectronicRentalFarmSerial { SetupId = x.Id }));
            rental.Request.Farm.IsActive = true;
            rental.ActivatedAt = now;
            rental.WarrantyEndsAt = now.AddDays(7);
            if (rental.TenantProfileJson is null) rental.ActivationPdf = ElectronicRentalPdf.Generate("XÁC NHẬN KÍCH HOẠT DỊCH VỤ",
                $"Mã HĐ-{id}\nKích hoạt: {LocalDate(now)}\nHết hạn: {LocalDate(end)}\nBảo hành đến: {LocalDate(rental.WarrantyEndsAt.Value)}\n" +
                string.Join("\n", terms.Select(x => $"{snapshot.Zones.Single(z => z.SurveyZoneId == x.SurveyZoneId).Name}: {LocalDate(x.StartsAt)} – {LocalDate(x.EndsAt)}")));
            await db.SaveChangesAsync(ct);
            foreach (var zone in terms.Where(x => x.Months > 3))
                AddMaintenance(db, zone, acceptance.Job.TechnicianId, rental.Request.OwnerId, now);
            var admins = await WorkflowNotifications.RecipientsForRoleAsync(db, RoleNames.FarmAdministrator, ct);
            foreach (var userId in admins.Append(rental.Request.OwnerId).Distinct())
                db.Notifications.Add(new Notification { UserId = userId, Channel = NotificationChannel.WEB, Status = NotificationStatus.UNREAD,
                    Subject = "Hợp đồng đã kích hoạt", Message = $"Hợp đồng HĐ-{id} đã bắt đầu thời hạn thuê.", CreatedAt = now });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return true;
        }
        catch (Exception e) when (e is ConflictException or DbUpdateException or InvalidOperationException or JsonException or IOException
            or Npgsql.PostgresException or ValidationException)
        {
            // The verified payment was already committed, so a failed activation can be retried without another payment.
            db.ChangeTracker.Clear();
            return false;
        }
    }

    private static bool MatchesAssets(IEnumerable<ApprovedRentalDevice> expected, InstallationDeviceSetup[] actual, IReadOnlyDictionary<int, string?> sharedSkus)
    {
        var quantities = expected.GroupBy(x => (x.Snapshot.InventoryDeviceTypeId, x.Snapshot.Sku))
            .ToDictionary(x => x.Key, x => x.Sum(d => d.Snapshot.Quantity));
        return !quantities.Keys.Any(x => x.InventoryDeviceTypeId is null) && actual.Length == quantities.Values.Sum() &&
            actual.GroupBy(x => ((int?)x.StockSerial.Device.ProductId, sharedSkus.GetValueOrDefault(x.StockSerial.Device.ProductId)))
                .All(group => quantities.GetValueOrDefault(group.Key) == group.Count());
    }

    internal static DateTimeOffset CalendarMonths(DateTimeOffset start, int months) =>
        start.ToOffset(TimeSpan.FromHours(7)).AddMonths(months).ToUniversalTime();

    private static string LocalDate(DateTimeOffset at) => at.AddHours(7).ToString("HH:mm dd/MM/yyyy") + " (UTC+7)";

    private static void AddMaintenance(AppDbContext db, ElectronicRentalZone zone, int technician, int owner, DateTimeOffset now)
    {
        db.MaintenanceSchedules.Add(new MaintenanceSchedule
        {
            ElectronicRentalZoneId = zone.Id, IntervalDays = 0, IntervalMonths = 3,
            TechnicianId = technician, CreatedById = owner, UpdatedById = owner,
            CreatedAt = now, UpdatedAt = now, NextDueAt = CalendarMonths(now, 3).AddDays(-7),
            Policy = "Nhắc bảo dưỡng định kỳ khu vực thuê thiết bị"
        });
    }

    public async Task<byte[]> ActivationDocumentAsync(int user, int id, CancellationToken ct)
    {
        var rental = await AccessAsync(await ActorAsync(user, ct), id, false, ct);
        return rental.ActivationPdf ?? throw new NotFoundException("Chưa có xác nhận kích hoạt.");
    }
}
