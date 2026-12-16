using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class CropConversionRepository
{
    private async Task<CropConversionResultSnapshot> BuildFieldSettlementAsync(CropConversion row,
        CropConversionEstimate estimate, ElectronicRentalZone term, CropConversionPlanSnapshot plan, int version, string note, CancellationToken ct)
    {
        await CropConversionInstallation.RequireZoneEquipmentAsync(db, row.ZoneId,
            CropConversionInstallation.AffectedSetups(plan.Items), clock.GetUtcNow(), ct);
        var basis = await (from job in db.InstallationJobs
                           join acceptance in db.Set<InstallationAcceptance>() on job.Id equals acceptance.JobId
                           join report in db.InstallationReports on acceptance.ReportId equals report.Id
                           join trip in db.Set<InstallationTrip>() on report.FieldTripId equals (int?)trip.Id
                           where job.InstallationRequest.CropConversionEstimateId == estimate.Id && trip.JobId == job.Id &&
                               job.Status == InstallationJobStatus.AWAITING_RENTAL_BALANCE &&
                               acceptance.Outcome == InstallationAcceptanceOutcome.Accepted && acceptance.DecidedById == row.OwnerId &&
                               report.JobId == job.Id && report.Revision == acceptance.ReportRevision &&
                               report.FieldComplete == true && report.Approved == true && report.CompletedAt != null && trip.ReturnedAt != null &&
                               !db.InstallationReports.Any(x => x.JobId == job.Id && x.Revision > report.Revision)
                           select new { job.Id, AcceptanceId = acceptance.Id, ReportId = report.Id, report.CompletedAt, report.FieldSnapshotJson })
            .AsNoTracking().SingleOrDefaultAsync(ct) ??
            throw new ConflictException("Cần báo cáo đã duyệt, nghiệm thu của chủ thuê và xác nhận KTV đã về trụ sở.");
        var field = JsonSerializer.Deserialize<InstallationFieldRepository.ReportSnapshot>(basis.FieldSnapshotJson!, Json)!;
        var actual = field.Devices.Where(x => x.LineId.HasValue).ToArray();
        var work = new CropConversionInstallation.Work(estimate, plan);
        if (actual.Any(x => !x.Passed || x.ZoneId != row.ZoneId || !work.NewEquipment.Any(line => line.Key == x.LineId)) ||
            work.NewEquipment.Any(line => actual.Count(x => x.LineId == line.Key && x.TypeId == line.Item.NewDevice!.TypeId) != line.Item.Quantity))
            throw new ConflictException("Báo cáo phải đối chiếu đủ SKU, số lượng và serial của phương án.");
        await RequireFieldAssetsAsync(db, row, work, basis.Id, actual.Select(x => x.SerialId).ToArray(), field.CropActions ?? [], ct);
        var configurations = await SettlementConfigurations(db, basis.Id).ToArrayAsync(ct);
        var lines = plan.Items.Select((item, index) => new CropConversionPriceLine(item.Before?.SetupId, item.Before?.MonthlyRentVnd,
            item.Action, item.NewDevice?.MonthlyRentVnd, actual.Count(x => x.LineId == -(index + 1)))).ToArray();
        var date = SupplementRent.VietnamDate(basis.CompletedAt!.Value);
        var balance = await BalanceAsync(term, ct, row.Id);
        var price = CropConversionPricing.Calculate(date, plan.Price.EndsOn, lines, plan.TechnicalPolicy.Rates,
            plan.Price.RoadFeeVnd, plan.Input.ConfigureZone, plan.Enrollment, balance.AvailableVnd);
        var held = await HeldAllocationAsync(row.Id, ct);
        if (held is not null && held.QuoteVersion != estimate.Version)
            throw new ConflictException("Khoản giữ CropFlex không thuộc báo giá đã duyệt.");
        if (price.Cost.SupportAmount > (held?.AmountVnd ?? 0))
        {
            if (held is null)
                db.Add(new CropFlexAllocation
                {
                    ConversionId = row.Id, QuoteVersion = estimate.Version, AmountVnd = price.Cost.SupportAmount, CreatedAt = clock.GetUtcNow()
                });
            else held.AmountVnd = price.Cost.SupportAmount;
        }
        return new(estimate.Version, estimate.Sha256, row.PreviousCrop, row.RequestedCrop, note, price.Cost.CustomerPayable,
            price.Cost.SupportAmount, version, price, basis.AcceptanceId, basis.ReportId, basis.Id,
            actual.Select(x => new CropSettlementDevice(x.SerialId, x.LineId!.Value, x.Serial, x.Name, x.Sku)).ToArray(),
            field.CropActions ?? [], Math.Max(0, price.OldRentalVnd - price.NewRentalVnd), configurations);
    }

    private static IQueryable<CropSettlementConfiguration> SettlementConfigurations(AppDbContext db, int jobId) =>
        db.Set<InstallationGatewayConfiguration>().AsNoTracking().Where(x => x.JobId == jobId &&
                x.SupersededAt == null && x.HardwareInvalidatedAt == null && x.Registration.RevokedAt == null &&
                x.UavGatewayAcknowledgedAt != null && x.SensorGatewayAcknowledgedAt != null)
            .OrderBy(x => x.Id).Select(x => new CropSettlementConfiguration(x.Id, x.Version, x.PayloadHash));

    private static async Task<InstallationDeviceSetup[]> RequireFieldAssetsAsync(AppDbContext store, CropConversion row,
        CropConversionInstallation.Work work, int jobId, int[] serials, CropFieldAction[] actions, CancellationToken ct)
    {
        var installed = await store.Set<InstallationDeviceSetup>().Include(x => x.Channels)
            .Include(x => x.StockSerial).ThenInclude(x => x.Device)
            .Where(x => serials.Contains(x.StockSerialId) && x.ReleasedAt == null &&
                x.ZoneId == row.ZoneId && x.StockSerial.Report.JobId == jobId &&
                x.StockSerial.Report.Status == InstallationStockReportStatus.Approved &&
                x.StockSerial.ReleasedAt == null && x.StockSerial.CropConversionLineNo != null &&
                x.StockSerial.Device.Status == InventoryDeviceStatus.Issued).ToArrayAsync(ct);
        if (installed.Length != serials.Length || installed.Any(x => !x.FunctionalCheck &&
                (x.SensorNodeId is null || x.Channels.All(c => c.ReleasedAt.HasValue))) ||
            !await CropConversionInstallation.ConfigurationReadyAsync(store, work, serials, actions, ct))
            throw new ConflictException("Serial hoặc xác nhận cấu hình đã thay đổi sau nghiệm thu.");
        return installed;
    }

    private static async Task ApplyFieldSettlementAsync(AppDbContext store, CropConversion row, CropConversionResultView result,
        DateTimeOffset now, CancellationToken ct)
    {
        var final = result.Snapshot;
        var estimate = await store.Set<CropConversionEstimate>().Include(x => x.Hold).ThenInclude(x => x!.Lines)
            .SingleAsync(x => x.ConversionId == row.Id && x.Version == final.EstimateVersion, ct);
        var plan = ReadEstimate(estimate).Plan;
        await CropConversionInstallation.RequireZoneEquipmentAsync(store, row.ZoneId,
            CropConversionInstallation.AffectedSetups(plan.Items), now, ct);
        var job = await store.InstallationJobs.SingleAsync(x => x.Id == final.JobId &&
            x.InstallationRequest.CropConversionEstimateId == estimate.Id, ct);
        var accepted = await store.Set<InstallationAcceptance>().AnyAsync(x => x.Id == final.AcceptanceId && x.ReportId == final.ReportId &&
            x.JobId == job.Id && x.Outcome == InstallationAcceptanceOutcome.Accepted && x.DecidedById == row.OwnerId, ct);
        var hold = estimate.Hold;
        if (hold is null || hold.Status != RentalStockHoldStatus.Confirmed || hold.CropConversionId != row.Id || !accepted ||
            estimate.Status != CropConversionEstimateStatus.Accepted || estimate.Sha256 != final.EstimateHash ||
            job.Status != InstallationJobStatus.AWAITING_RENTAL_BALANCE)
            throw new ConflictException("Hồ sơ đã thay đổi và cần đối chiếu trước khi hoàn tất.");

        if (final.Configurations is { } configs)
        {
            var active = await SettlementConfigurations(store, job.Id).ToArrayAsync(ct);
            if (!configs.SequenceEqual(active))
                throw new ConflictException("Cấu hình hoặc ACK đã thay đổi so với bản quyết toán.");
        }
        var installed = await RequireFieldAssetsAsync(store, row, new(estimate, plan), job.Id,
            final.Devices!.Select(x => x.StockSerialId).ToArray(), final.Actions ?? [], ct);
        var actions = final.Actions!.ToDictionary(x => x.SetupId);
        var priorItems = plan.Items.Where(x => x.Action is CropConversionAction.Remove or CropConversionAction.Replace or CropConversionAction.Relocate)
            .ToDictionary(x => x.Before!.SetupId);
        var current = await store.Set<RentalInstalledSerial>().Include(x => x.Setup).ThenInclude(x => x.Channels)
            .Include(x => x.Setup).ThenInclude(x => x.StockSerial).ThenInclude(x => x.Device)
            .Include(x => x.Setup).ThenInclude(x => x.StockSerial).ThenInclude(x => x.Report)
            .Where(x => x.RentalZoneId == row.RentalZoneId && actions.Keys.Contains(x.SetupId) &&
                x.Setup.ReleasedAt == null && x.Setup.ZoneId == row.ZoneId).ToArrayAsync(ct);
        if (!actions.Keys.ToHashSet().SetEquals(priorItems.Keys) || current.Length != actions.Count ||
            current.Any(x => x.Setup.StockSerial.Device.DeviceCode != priorItems[x.SetupId].Before!.Serial ||
                x.Setup.StockSerial.ReleasedAt != null || x.Setup.StockSerial.Device.Status != InventoryDeviceStatus.Issued))
            throw new ConflictException("Thiết bị hiện hữu không còn khớp với bản quyết toán.");

        await RentalStock.LockTypesAsync(store, hold.Lines.Select(x => x.InventoryDeviceTypeId)
            .Concat(current.Select(x => x.Setup.StockSerial.Device.ProductId)).Distinct().ToArray(), ct);
        var removed = current.Where(x => priorItems[x.SetupId].Action != CropConversionAction.Relocate).ToArray();
        var releasedBindings = removed.SelectMany(x => x.Setup.Channels).Where(x => x.ReleasedAt == null).ToArray();
        foreach (var link in removed)
        {
            link.Setup.ReleasedAt = now;
            foreach (var binding in link.Setup.Channels.Where(x => x.ReleasedAt == null)) binding.ReleasedAt = now;
        }
        foreach (var link in current.Where(x => priorItems[x.SetupId].Action == CropConversionAction.Relocate))
        {
            var action = actions[link.SetupId];
            link.Setup.Latitude = action.Latitude;
            link.Setup.Longitude = action.Longitude;
            if (link.Setup.GatewayId is int gatewayId)
                await store.SensorNodes.Where(x => x.ZoneId == row.ZoneId &&
                        store.GatewaySensorRegistrations.Any(r => r.SensorGatewayId == gatewayId && r.RevokedAt == null && r.SensorNodeId == x.Id))
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.Latitude, action.Latitude)
                        .SetProperty(x => x.Longitude, action.Longitude), ct);
            else if (link.Setup.SensorNodeId is int nodeId &&
                !await store.GatewaySensorRegistrations.AnyAsync(x => x.SensorNodeId == nodeId && x.RevokedAt == null, ct) &&
                !await store.Set<InstallationDeviceSetup>().AnyAsync(x => x.SensorNodeId == nodeId && x.Id != link.SetupId && x.ReleasedAt == null, ct))
                await store.SensorNodes.Where(x => x.Id == nodeId && x.ZoneId == row.ZoneId)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.Latitude, action.Latitude)
                        .SetProperty(x => x.Longitude, action.Longitude), ct);
        }
        await store.SaveChangesAsync(ct);
        var activeRegistrations = await store.Set<InstallationGatewayConfiguration>().Where(x =>
                x.JobId == job.Id && x.SupersededAt == null && x.HardwareInvalidatedAt == null && x.Registration.RevokedAt == null &&
                x.SensorGatewayAcknowledgedAt != null && x.UavGatewayAcknowledgedAt != null)
            .Select(x => x.RegistrationId).ToArrayAsync(ct);
        if (activeRegistrations.Length > 0)
            await store.Set<InstallationGatewayConfiguration>().Where(x =>
                    x.JobId != job.Id && activeRegistrations.Contains(x.RegistrationId) && x.SupersededAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.SupersededAt, now), ct);
        await CloseRemovedHardwareAsync(store, row, removed, releasedBindings, now, ct);
        foreach (var setup in installed)
        {
            setup.FunctionalCheck = true;
            store.Add(new RentalInstalledSerial { RentalZoneId = row.RentalZoneId, SetupId = setup.Id, EffectiveAt = now });
        }
        var nodes = installed.Where(x => x.SensorNodeId.HasValue).Select(x => x.SensorNodeId!.Value).ToArray();
        var gateways = installed.Where(x => x.GatewayId.HasValue).Select(x => x.GatewayId!.Value).ToArray();
        var channels = installed.SelectMany(x => x.Channels).Where(x => x.ReleasedAt == null).Select(x => x.SensorChannelId).ToArray();
        await store.SensorNodes.Where(x => x.PendingCropConversionId == row.Id && (nodes.Contains(x.Id) ||
            store.GatewaySensorRegistrations.Any(r => r.SensorNodeId == x.Id && r.RevokedAt == null && gateways.Contains(r.SensorGatewayId))))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.PendingCropConversionId, (int?)null), ct);
        await store.SensorChannels.Where(x => x.PendingCropConversionId == row.Id && channels.Contains(x.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.PendingCropConversionId, (int?)null), ct);
        hold.Status = RentalStockHoldStatus.Released;
        hold.ReleasedAt = now;
        hold.ReleaseReason = "Đã đối chiếu cấp phát công tác chuyển đổi.";
        job.Status = InstallationJobStatus.APPROVED;
        job.Revision++;
    }

    private static async Task CloseRemovedHardwareAsync(AppDbContext store, CropConversion row, RentalInstalledSerial[] removed,
        InstallationChannelBinding[] bindings, DateTimeOffset now, CancellationToken ct)
    {
        var setupIds = removed.Select(x => x.SetupId).ToHashSet();
        if (setupIds.Count == 0) return;
        var channels = bindings.Select(x => x.SensorChannelId).ToArray();
        var gateways = removed.Where(x => x.Setup.GatewayId.HasValue).Select(x => x.Setup.GatewayId!.Value).ToArray();
        var nodes = removed.Where(x => x.Setup.SensorNodeId.HasValue).Select(x => x.Setup.SensorNodeId!.Value).ToArray();
        var configurations = await store.Set<InstallationGatewayConfiguration>().Include(x => x.Registration)
            .Where(x => x.Registration.SensorNode.ZoneId == row.ZoneId && x.SupersededAt == null && x.HardwareInvalidatedAt == null)
            .ToArrayAsync(ct);
        foreach (var config in configurations)
        {
            var snapshot = JsonSerializer.Deserialize<FieldClusterConfiguration>(config.PayloadJson, Json)!;
            if (setupIds.Contains(config.SensorGatewaySetupId) || setupIds.Contains(config.UavGatewaySetupId) ||
                snapshot.Sensors.Any(x => setupIds.Contains(x.SetupId)))
                config.HardwareInvalidatedAt = now;
        }
        await store.SensorChannels.Where(x => channels.Contains(x.Id) &&
            !store.Set<InstallationChannelBinding>().Any(b => b.SensorChannelId == x.Id && b.ReleasedAt == null))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.IsActive, false), ct);
        await store.GatewaySensorRegistrations.Where(x => x.RevokedAt == null && x.SensorNode.ZoneId == row.ZoneId &&
                (gateways.Contains(x.SensorGatewayId) || gateways.Contains(x.UavGatewayId) ||
                 nodes.Contains(x.SensorNodeId) && !store.Set<InstallationDeviceSetup>().Any(s => s.SensorNodeId == x.SensorNodeId && s.ReleasedAt == null)))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedAt, now).SetProperty(x => x.RevokedByUserId, row.ResultPublishedById), ct);
        foreach (var link in removed)
        {
            var setup = link.Setup;
            if (setup.StockSerial.Report is not { } installationReport) continue;
            await store.InstallationDeviceAllocations.Where(x => x.JobId == installationReport.JobId && x.ReleasedAt == null &&
                    (setup.GatewayId.HasValue && x.GatewayId == setup.GatewayId ||
                     setup.UavId.HasValue && x.UavId == setup.UavId ||
                     setup.SensorNodeId.HasValue && x.SensorNodeId == setup.SensorNodeId &&
                        !store.Set<InstallationDeviceSetup>().Any(other => other.SensorNodeId == x.SensorNodeId && other.ReleasedAt == null)))
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.ReleasedAt, now), ct);
        }
        await store.SensorNodes.Where(x => nodes.Contains(x.Id) && x.ZoneId == row.ZoneId &&
                !store.GatewaySensorRegistrations.Any(r => r.SensorNodeId == x.Id && r.RevokedAt == null) &&
                !store.Set<InstallationDeviceSetup>().Any(active => active.SensorNodeId == x.Id && active.ReleasedAt == null))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.IsActive, false), ct);
    }

    private static async Task SaveSettlementPdfAsync(AppDbContext store, CropConversion row, CropConversionSettlement settlement,
        CropConversionResultSnapshot result, DateTimeOffset now, CancellationToken ct)
    {
        var term = await store.Set<ElectronicRentalZone>().Include(x => x.Rental).ThenInclude(x => x.RentalContract)
            .SingleAsync(x => x.Id == row.RentalZoneId, ct);
        var contract = term.Rental.RentalContract!;
        var site = await store.Zones.Where(x => x.Id == row.ZoneId).Select(x => new { Zone = x.Name, Farm = x.Farm.Name }).SingleAsync(ct);
        var body = new StringBuilder().AppendLine($"Yêu cầu #{row.Id}, bản quyết toán v{settlement.Version}, hợp đồng HĐ-{term.ElectronicRentalId}")
            .AppendLine($"{site.Farm} · {site.Zone} · {row.PreviousCrop} → {row.RequestedCrop}")
            .AppendLine($"Hiệu lực ngày {now.AddHours(7):dd/MM/yyyy HH:mm} · Đến {EndOfTerm(term).AddHours(7):dd/MM/yyyy HH:mm}")
            .AppendLine($"Phải trả {result.CustomerPayableVnd:N0} VNĐ");
        if (result.SupportUsedVnd > 0) body.AppendLine($"CropFlex đã dùng {result.SupportUsedVnd:N0} VNĐ");
        body.AppendLine($"Chênh lệch thuê giảm cần đối chiếu {result.RentalDecreaseVnd:N0} VNĐ")
            .AppendLine($"Chủ thuê #{row.OwnerId}, xác nhận {settlement.AcceptedAt?.AddHours(7):dd/MM/yyyy HH:mm}")
            .AppendLine(settlement.Consent).AppendLine($"SHA-256 {settlement.Sha256}").AppendLine(result.Note);
        foreach (var device in result.Devices ?? [])
            body.AppendLine($"{device.Name} · SKU {device.Sku} · Serial {device.Serial}");
        foreach (var action in result.Actions ?? [])
            body.AppendLine($"Thiết bị #{action.SetupId} · {action.Note}");
        foreach (var configuration in result.Configurations ?? [])
            body.AppendLine($"Cấu hình #{configuration.Id} v{configuration.Version} · SHA-256 {configuration.Sha256}");
        settlement.ConfirmationPdf = ElectronicRentalPdf.Generate("XÁC NHẬN QUYẾT TOÁN CHUYỂN ĐỔI CÂY TRỒNG", body.ToString());
        settlement.PdfSha256 = Convert.ToHexString(SHA256.HashData(settlement.ConfirmationPdf)).ToLowerInvariant();
        store.Add(new RentalHistory
        {
            ContractId = contract.Id, Action = "CROP_CONVERSION_COMPLETED", UserId = row.OwnerId,
            StartAt = now, EndAt = EndOfTerm(term), CreatedAt = now,
            Note = $"Chuyển đổi #{row.Id}, quyết toán v{settlement.Version}, SHA-256 {settlement.Sha256}."
        });
        if (result.RentalDecreaseVnd > 0)
            await NotifyDeadlineAsync(store, row, "Quyết toán có chênh lệch giảm cần đối chiếu", now, ct);
    }

    public async Task<byte[]> SettlementPdfAsync(int actor, int id, int version, CancellationToken ct)
    {
        await RequirePaymentAccessAsync(actor, id, ct);
        return await db.Set<CropConversionSettlement>().Where(x => x.ConversionId == id && x.Version == version)
            .Select(x => x.ConfirmationPdf).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Chưa có chứng từ quyết toán cho phiên bản này.");
    }
}
