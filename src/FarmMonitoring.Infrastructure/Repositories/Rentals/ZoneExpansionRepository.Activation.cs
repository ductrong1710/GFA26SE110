using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ZoneExpansionRepository
{
    private sealed record AcceptedGeometry(InstallationGeometry? ActualGeometry, FieldDevice[] Devices);

    private static async Task<InstallationAcceptance> RequireAcceptedAsync(AppDbContext store, RentalZoneExpansion row, CancellationToken ct)
    {
        var acceptance = await store.Set<InstallationAcceptance>().Include(x => x.Report).Include(x => x.Job)
            .SingleOrDefaultAsync(x => x.Id == row.AcceptanceId && x.Outcome == InstallationAcceptanceOutcome.Accepted &&
                x.DecidedById == row.Consultation.OwnerId && x.Report.Approved == true && x.Report.FieldComplete == true &&
                x.Report.FieldSnapshotJson != null && x.Job.InstallationRequest.ProposalId == row.ProposalId &&
                x.ReportRevision == x.Report.Revision, ct)
            ?? throw new ConflictException("Cần nghiệm thu đúng phiên bản báo cáo Zone mới đã duyệt.");
        if (await store.InstallationReports.AnyAsync(x => x.JobId == acceptance.JobId && x.Revision > acceptance.ReportRevision, ct))
            throw new ConflictException("Đã có báo cáo lắp đặt phiên bản thay thế.");
        return acceptance;
    }

    private static async Task<bool> TryActivateAsync(AppDbContext store, int id, DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            await using var tx = await store.Database.BeginTransactionAsync(ct);
            var row = await LockAsync(store, id, ct);
            if (row.Status == ZoneExpansionStatus.Activated) return true;
            if (row.Status != ZoneExpansionStatus.Paid) return false;
            var contract = RequireContract(row, now);
            var acceptance = await RequireAcceptedAsync(store, row, ct);
            var quote = await LatestAsync(store, id, ZoneExpansionQuoteKind.Final, ct);
            if (quote is null || quote.AcceptanceId != acceptance.Id || quote.AcceptedById != contract.OwnerId ||
                quote.RentDate != SupplementRent.VietnamDate(now) || quote.ExpiresAt <= now || row.ZoneId is not int zoneId)
                throw new ConflictException("Báo giá đã thanh toán không còn phù hợp ngày kích hoạt.");
            var payment = await Attempts(store, id).SingleOrDefaultAsync(p => p.Status == "SUCCEEDED" && p.ZoneExpansionQuoteId == quote.Id &&
                p.AmountVnd == quote.AmountVnd && p.ProviderAmountVnd == p.AmountVnd && p.PaidAt != null && p.VerifiedAt != null, ct)
                ?? throw new ConflictException("Chưa xác minh đủ tiền thuê cho Zone mới.");
            var snapshot = ReadQuote(quote);
            var accepted = JsonSerializer.Deserialize<AcceptedGeometry>(acceptance.Report.FieldSnapshotJson!, Json)!;
            if (accepted.ActualGeometry is not { } geometry || geometry.FarmId != contract.FarmId || !geometry.ReadyFor([zoneId]))
                throw new ConflictException("Báo cáo không có ranh giới thực tế Zone mới đã xác nhận.");
            var shape = geometry.Zones.Single().Shape;
            await ValidateBoundaryAsync(store, row, shape.Boundary, ct);
            var zone = await store.Zones.SingleAsync(z => z.Id == zoneId && z.FarmId == contract.FarmId, ct);
            var request = await store.InstallationRequests.SingleAsync(x => x.Id == acceptance.Job.InstallationRequestId && x.ProposalId == row.ProposalId, ct);
            var mapping = JsonSerializer.Deserialize<Dictionary<int, int>>(request.SurveyZoneLinksJson!, Json)!;
            if (mapping.Count != 1 || mapping.Single().Value != zoneId) throw new ConflictException("Ánh xạ Zone đã thay đổi.");
            var selected = accepted.Devices.Where(x => x.LineId != null && x.ZoneId == zoneId && x.Passed).ToArray();
            var serialIds = selected.Select(x => x.SerialId).ToArray();
            var setups = await store.Set<InstallationDeviceSetup>().Include(x => x.StockSerial).ThenInclude(x => x.Device)
                .Where(x => serialIds.Contains(x.StockSerialId) && x.ZoneId == zoneId && x.ReleasedAt == null && x.FunctionalCheck &&
                    x.StockSerial.Report.JobId == acceptance.JobId && x.StockSerial.Report.Status == InstallationStockReportStatus.Approved &&
                    x.StockSerial.ReleasedAt == null && x.StockSerial.Device.Status == InventoryDeviceStatus.Issued).ToArrayAsync(ct);
            var expected = snapshot.Devices.GroupBy(x => x.Snapshot.InventoryDeviceTypeId).ToDictionary(g => g.Key ?? 0, g => g.Sum(d => d.Snapshot.Quantity));
            if (serialIds.Length != expected.Values.Sum() || serialIds.Distinct().Count() != setups.Length ||
                !setups.GroupBy(x => x.StockSerial.Device.ProductId).ToDictionary(g => g.Key, g => g.Count())
                    .OrderBy(x => x.Key).SequenceEqual(expected.OrderBy(x => x.Key)) ||
                setups.Any(x => x.Latitude is not decimal lat || x.Longitude is not decimal lng ||
                    !BoundaryGeometry.Covers(shape.Boundary!, lat, lng) ||
                    !selected.Any(d => d.SerialId == x.StockSerialId && d.Latitude == x.Latitude && d.Longitude == x.Longitude)))
                throw new ConflictException("Thiết bị lắp đặt không khớp phiên bản đã nghiệm thu.");
            var end = snapshot.Term.End == SupplementRent.VietnamDate(contract.EndAt) ? contract.EndAt :
                new DateTimeOffset(snapshot.Term.End.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7)).ToUniversalTime();
            if (end <= now || end > contract.EndAt) throw new ConflictException("Kỳ thuê thực tế không còn hiệu lực.");
            var recalculated = ZoneExpansionTerm.Calculate(SupplementRent.VietnamDate(now), SupplementRent.VietnamDate(contract.EndAt),
                row.RequestedMonths, row.RequestedDays, snapshot.Devices.Sum(d => d.Snapshot.MonthlyRentVnd!.Value * d.Snapshot.Quantity));
            if (recalculated != snapshot.Term) throw new ConflictException("Thời hạn hoặc tiền thuê đã thay đổi.");
            var terms = await store.Set<RentalTermsVersion>().SingleAsync(x => x.Id == quote.TermsVersionId, ct);
            var surveyZoneId = mapping.Single().Key;
            var crop = await store.Set<SurveyZone>().Where(x => x.Id == surveyZoneId).Select(x => x.Crop).SingleAsync(ct);
            zone.BoundaryGeoJson = BoundaryGeometry.Serialize(shape.Boundary);
            (zone.CenterLatitude, zone.CenterLongitude) = BoundaryGeometry.Center(shape.Boundary!);
            zone.UpdatedAt = now;
            var nodeIds = setups.Where(x => x.SensorNodeId.HasValue).Select(x => x.SensorNodeId!.Value).Distinct().ToArray();
            var nodes = await store.SensorNodes.Where(x => x.ZoneId == zoneId && nodeIds.Contains(x.Id)).ToArrayAsync(ct);
            await InstalledNodeLocations.PublishAsync(store, setups, nodes, now, ct);
            var term = new ElectronicRentalZone
            {
                ElectronicRentalId = row.ElectronicRentalId, ZoneId = zoneId, SurveyZoneId = surveyZoneId,
                StartsAt = now, EndsAt = end, Months = snapshot.Term.Price.Months,
                CropFlexLimitVnd = snapshot.CropFlex?.SupportLimitVnd ?? 0,
                Serials = setups.Select(x => new RentalInstalledSerial { SetupId = x.Id }).ToList()
            };
            store.Add(term);
            await store.SaveChangesAsync(ct);
            var firstMaintenance = ZoneExpansionTerm.MaintenanceDates(now, end).FirstOrDefault();
            if (firstMaintenance != default)
                store.MaintenanceSchedules.Add(new MaintenanceSchedule
                {
                    ElectronicRentalZoneId = term.Id, IntervalDays = 0, IntervalMonths = 3, TechnicianId = acceptance.Job.TechnicianId,
                    CreatedById = contract.OwnerId, UpdatedById = contract.OwnerId, CreatedAt = now, UpdatedAt = now,
                    NextDueAt = firstMaintenance.AddDays(-7), Policy = "Nhắc bảo dưỡng định kỳ Zone mới"
                });
            var body = new StringBuilder(await ElectronicRentalFlow.AppendixDemonstrationPrefixAsync(store, row.ElectronicRentalId, ct))
                .AppendLine($"Phụ lục số {row.Id} · Hợp đồng HĐ-{row.ElectronicRentalId}")
                .AppendLine($"{terms.Company} · {terms.Address} · {terms.Representative} · {terms.Contact}" +
                    (RentalDocumentSettings.TaxIdForDisplay(terms.TaxId) is { } tax ? $" · Mã số thuế {tax}" : ""))
                .AppendLine($"Khách hàng: {row.Consultation.CustomerName} · {row.Consultation.Email}")
                .AppendLine($"Trang trại: {row.Consultation.Farm!.Name} · Khu vực: {zone.Name} · Cây trồng: {crop}")
                .AppendLine($"Diện tích đã nghiệm thu: {shape.AreaM2:N2} m²")
                .AppendLine($"Kỳ thuê: {snapshot.Term.Start:dd/MM/yyyy} đến {snapshot.Term.End:dd/MM/yyyy}")
                .AppendLine($"Tiền thuê: {Money(snapshot.Term.Price.AmountVnd)}");
            if (snapshot.CropFlex is { PackageCode: not "NONE", EnrollmentFeeVnd: > 0 } cropFlex)
                body.AppendLine($"CropFlex {cropFlex.PackageCode}: {Money(cropFlex.EnrollmentFeeVnd)} · Hạn mức {Money(cropFlex.SupportLimitVnd)}");
            body.AppendLine($"Tổng thanh toán: {Money(quote.AmountVnd)}")
                .AppendLine($"Nghiệm thu #{acceptance.Id}, báo cáo #{acceptance.ReportId} phiên bản {acceptance.ReportRevision}")
                .AppendLine($"Xác nhận: tài khoản #{quote.AcceptedById}, {quote.AcceptedAt:O}, SHA-256 {quote.Sha256}")
                .AppendLine(quote.Consent)
                .AppendLine($"PayOS #{payment.OrderCode} · Thanh toán {payment.PaidAt:O} · Xác minh {payment.VerifiedAt:O}")
                .AppendLine($"Phát hành {now:O}");
            foreach (var device in snapshot.Devices)
            {
                body.AppendLine($"{device.Snapshot.ProductName} · SKU {device.Snapshot.Sku} · {device.Snapshot.Quantity} × {Money(device.Snapshot.MonthlyRentVnd!.Value)}/tháng");
            }
            body.AppendLine("Serial đã lắp: " + string.Join(", ", selected.Select(x => $"{x.Sku} {x.Serial}")));
            body.AppendLine(terms.Terms);
            quote.AppendixPdf = ElectronicRentalPdf.Generate("PHỤ LỤC HỢP ĐỒNG – BỔ SUNG KHU VỰC GIÁM SÁT", body.ToString());
            quote.AppendixSha256 = Convert.ToHexString(SHA256.HashData(quote.AppendixPdf));
            quote.PublishedAt = now;
            row.ActivatedAt = now;
            row.WarrantyEndsAt = now.AddDays(7);
            row.Status = ZoneExpansionStatus.Activated;
            store.Add(new RentalHistory { ContractId = contract.Id, Action = "ZONE_EXPANSION_ACTIVATED", StartAt = now, EndAt = end,
                CreatedAt = now, Note = $"Công bố Zone #{zoneId} từ báo cáo #{acceptance.ReportId}, phiên bản {acceptance.ReportRevision}." });
            await WorkflowNotifications.AddForUserAsync(store, contract.OwnerId, "Zone mới đã kích hoạt",
                $"Đã phát hành phụ lục B13-{row.Id} trong hợp đồng HĐ-{row.ElectronicRentalId}.", now, ct);
            await store.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        }
        catch (ConflictException ex)
        {
            store.ChangeTracker.Clear();
            await using var tx = await store.Database.BeginTransactionAsync(ct);
            var row = await LockAsync(store, id, ct);
            if (row.Status == ZoneExpansionStatus.Paid)
            {
                row.Status = ZoneExpansionStatus.Exception;
                row.Note = ex.Message;
                await NotifyAdminAsync(store, row, now, ct);
                await store.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
            return false;
        }
        catch (Exception ex) when (ex is DbUpdateException or IOException or InvalidOperationException or Npgsql.PostgresException or FluentValidation.ValidationException)
        {
            store.ChangeTracker.Clear();
            return false;
        }
    }

    private static string Money(decimal amount) => amount.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) + " VNĐ";
}
