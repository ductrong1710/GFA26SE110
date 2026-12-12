using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class RentalSupplementRepository
{
    internal const string RentPaymentType = "SUPPLEMENT_RENT";
    private const string FinalConsent = "Tôi đồng ý với thiết bị đã nghiệm thu, kỳ hạn và tiền thuê chính thức của phiên bản này.";
    public sealed record FinalSnapshot(int AcceptanceId, int JobId, int ContractId, int ZoneId, DateOnly StartDate,
        DateTimeOffset ZoneEndsAt, long ServiceVnd, SupplementRent.Price Rent, FieldDevice[] Devices, Line[] Lines);
    public sealed record FinalView(int Version, string Sha256, DateTimeOffset ExpiresAt, DateTimeOffset? AcceptedAt,
        bool HasDocument, FinalSnapshot Price, string? PdfSha256 = null);
    private sealed record ReportSnapshot(FieldDevice[] Devices);

    private static FinalView ToFinalView(RentalSupplementFinalQuote row) =>
        new(row.Version, row.Sha256, row.ExpiresAt, row.AcceptedAt, row.ConfirmationPdf is not null, ReadFinal(row), row.PdfSha256);

    internal static FinalSnapshot ReadFinal(RentalSupplementFinalQuote row) =>
        JsonSerializer.Deserialize<FinalSnapshot>(row.SnapshotJson, Json)!;

    private static async Task<InstallationAcceptance> AcceptedReportAsync(AppDbContext db, RentalSupplement request, CancellationToken ct)
    {
        var acceptance = await db.Set<InstallationAcceptance>().Include(x => x.Report).Include(x => x.Job)
            .SingleOrDefaultAsync(x => x.Id == request.AcceptanceId && x.Job.InstallationRequest.RentalSupplementId == request.Id &&
                x.Outcome == InstallationAcceptanceOutcome.Accepted && x.DecidedById == request.OwnerId &&
                x.Report.Approved == true && x.Report.FieldComplete == true && x.Report.FieldTripId != null &&
                !db.InstallationReports.Any(r => r.JobId == x.JobId && r.Revision > x.ReportRevision), ct)
            ?? throw new ConflictException("Cần phiên bản nghiệm thu và báo cáo lắp đặt đã duyệt hiện hành.");
        return acceptance;
    }

    private static IQueryable<PayOsTransaction> FinalAttempts(AppDbContext db, int request) =>
        from attempt in db.Set<PayOsTransaction>()
        join quote in db.Set<RentalSupplementFinalQuote>() on attempt.RentalSupplementFinalQuoteId equals (int?)quote.Id
        where quote.RequestId == request && attempt.PaymentType == RentPaymentType
        select attempt;

    public async Task<FinalView> PrepareFinalAsync(int actor, int id, CancellationToken ct)
    {
        if (await IsAdminAsync(actor, ct)) throw AccessDeniedException.OutsideScope();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var request = await FindAsync(actor, false, id, true, ct);
        var now = clock.GetUtcNow();
        if (request.Status is not (RentalSupplementStatus.WaitingRentalConfirmation or RentalSupplementStatus.WaitingRentalPayment) ||
            !await ActiveZones(actor, now).AnyAsync(x => x.Id == request.RentalZoneId, ct))
            throw new ConflictException("Yêu cầu chưa nghiệm thu hoặc Zone đã hết hiệu lực.");
        var today = SupplementRent.VietnamDate(now);
        var expires = new DateTimeOffset(today.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7)).ToUniversalTime();
        if (request.RentalZone.EndsAt < expires) expires = request.RentalZone.EndsAt;
        var latest = await db.Set<RentalSupplementFinalQuote>().Where(x => x.RequestId == id).OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
        if (latest is not null && latest.RentDate == today && latest.ExpiresAt > now) return ToFinalView(latest);
        if (await FinalAttempts(db, id).AnyAsync(x => x.Status == "CREATING" || x.Status == "PENDING" ||
            x.Status == "RECONCILIATION_REQUIRED" || x.Status == "SUCCEEDED" || x.ProviderCode == "00", ct))
            throw new ConflictException("Cần đối soát link thanh toán cũ trước khi lập chi phí ngày mới.");
        var accepted = await AcceptedReportAsync(db, request, ct);
        var service = ReadQuote(request.Quotes.MaxBy(x => x.Version)!);
        var devices = JsonSerializer.Deserialize<ReportSnapshot>(accepted.Report.FieldSnapshotJson!, Json)!
            .Devices.Where(x => x.LineId < 0 && x.ZoneId == request.RentalZone.ZoneId && x.Passed).ToArray();
        if (devices.Length == 0 || devices.Length != service.Lines.Sum(x => x.Quantity) ||
            devices.Select(x => x.SerialId).Distinct().Count() != devices.Length)
            throw new ConflictException("Thiết bị đã nghiệm thu chưa khớp báo phí.");
        var amount = SupplementRent.Calculate(today, SupplementRent.VietnamDate(request.RentalZone.EndsAt),
            service.Lines.Sum(x => x.Quantity * x.MonthlyRentVnd));
        var snapshot = new FinalSnapshot(accepted.Id, accepted.JobId, request.RentalZone.ElectronicRentalId,
            request.RentalZone.ZoneId, today, request.RentalZone.EndsAt, service.ServiceVnd, amount, devices, service.Lines);
        var json = JsonSerializer.Serialize(snapshot, Json);
        var version = new RentalSupplementFinalQuote { RequestId = id, Version = (latest?.Version ?? 0) + 1,
            RentDate = today, ExpiresAt = expires, AcceptanceId = accepted.Id, AmountVnd = amount.AmountVnd,
            SnapshotJson = json, Sha256 = Digest(Encoding.UTF8.GetBytes(json)) };
        db.Add(version);
        request.Status = RentalSupplementStatus.WaitingRentalConfirmation;
        request.Revision++;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToFinalView(version);
    }

    public async Task ConfirmFinalAsync(int actor, int id, DecisionInput input, CancellationToken ct)
    {
        if (await IsAdminAsync(actor, ct)) throw AccessDeniedException.OutsideScope();
        if (!input.Accepted) throw new BusinessRuleException("Cần đồng ý với chi phí thuê chính thức.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var request = await FindAsync(actor, false, id, true, ct);
        var quote = await db.Set<RentalSupplementFinalQuote>().Where(x => x.RequestId == id)
            .OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
        var now = clock.GetUtcNow();
        if (request.Status != RentalSupplementStatus.WaitingRentalConfirmation || quote is null ||
            quote.Version != input.Version || quote.Sha256 != input.Sha256 || quote.ExpiresAt <= now ||
            !await ActiveZones(actor, now).AnyAsync(x => x.Id == request.RentalZoneId, ct))
            throw new ConflictException("Phiên bản chi phí đã thay đổi hoặc hết hiệu lực.");
        await AcceptedReportAsync(db, request, ct);
        quote.AcceptedById = actor;
        quote.AcceptedAt = now;
        quote.Consent = FinalConsent;
        request.Status = quote.AmountVnd == 0 ? RentalSupplementStatus.Finalizing : RentalSupplementStatus.WaitingRentalPayment;
        request.Revision++;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (quote.AmountVnd == 0)
        {
            await tx.DisposeAsync();
            await FinalizeAsync(db, id, clock.GetUtcNow(), ct);
        }
    }

    public async Task<PayOsTransactionView> CheckoutRentAsync(int actor, int id, IPayOsClient provider, CancellationToken ct)
    {
        if (await IsAdminAsync(actor, ct)) throw AccessDeniedException.OutsideScope();
        if (!provider.IsConfigured) throw new ConflictException("PayOS chưa được cấu hình.");
        PayOsTransaction row;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var request = await FindAsync(actor, false, id, true, ct);
            var now = clock.GetUtcNow();
            var quote = await db.Set<RentalSupplementFinalQuote>().Where(x => x.RequestId == id)
                .OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
            if (request.Status != RentalSupplementStatus.WaitingRentalPayment || quote?.AcceptedAt is null || quote.AmountVnd <= 0 ||
                quote.ExpiresAt <= now || !await ActiveZones(actor, now).AnyAsync(x => x.Id == request.RentalZoneId, ct))
                throw new ConflictException("Cần xác nhận chi phí thuê còn hiệu lực trước khi thanh toán.");
            await AcceptedReportAsync(db, request, ct);
            var current = await FinalAttempts(db, id).Where(x => x.Status == "CREATING" || x.Status == "PENDING" ||
                x.Status == "RECONCILIATION_REQUIRED" || x.Status == "SUCCEEDED" || x.ProviderCode == "00").ToArrayAsync(ct);
            if (current is [{ Status: "PENDING" } link] && link.ExpiresAt > now && link.RentalSupplementFinalQuoteId == quote.Id)
                return PaymentView(link, now);
            if (current.Length > 0) throw new ConflictException("Cần đối soát giao dịch thuê trước khi tạo lại link.");
            row = new PayOsTransaction
            {
                RentalSupplementFinalQuoteId = quote.Id, PaymentType = RentPaymentType, AmountVnd = quote.AmountVnd,
                PublicStatusToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(),
                CreatedAt = now, CreatedBy = actor, ExpiresAt = quote.ExpiresAt
            };
            db.Add(row);
            await ReserveSupplementOrderAsync(row, now, ct);
            await tx.CommitAsync(ct);
        }
        return await CreateLinkAsync(row, provider, ct);
    }

    internal static async Task<bool> ApplyRentPaymentAsync(AppDbContext db, int quoteId, PayOsVerifiedWebhook callback,
        PayOsProviderStatus? provider, DateTimeOffset now, CancellationToken ct)
    {
        var quote = await db.Set<RentalSupplementFinalQuote>().SingleAsync(x => x.Id == quoteId, ct);
        var finalize = false;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""SELECT "Id" FROM rental_supplements WHERE "Id" = {quote.RequestId} FOR UPDATE""", ct);
            var request = await db.Set<RentalSupplement>().SingleAsync(x => x.Id == quote.RequestId, ct);
            await db.Entry(request).ReloadAsync(ct);
            var row = await FinalAttempts(db, request.Id).SingleAsync(x => x.OrderCode == callback.OrderCode, ct);
            await db.Entry(row).ReloadAsync(ct);
            if (provider is null && row.WebhookReceivedAt is null) row.WebhookReceivedAt = now;
            if (row.Status == "SUCCEEDED") finalize = request.Status == RentalSupplementStatus.Finalizing;
            else if (provider is not null && PayOsService.IsInactiveUnpaid(provider, row.OrderCode, row.PaymentLinkId, row.AmountVnd))
            {
                if (row.ProviderCode != "00") row.Status = provider.Status == "Expired" ? "EXPIRED" : "FAILED";
            }
            else if (callback.Success && callback.Code == "00")
            {
                var identity = provider is not null && provider.Status == "Paid" && provider.OrderCode == row.OrderCode &&
                    provider.AmountVnd == row.AmountVnd && provider.AmountPaid == row.AmountVnd &&
                    (row.PaymentLinkId is null || provider.PaymentLinkId == row.PaymentLinkId);
                row.ProviderCode = callback.Code;
                row.ProviderReference = callback.Reference;
                row.ProviderAmountVnd = callback.Amount;
                row.ProviderPaymentLinkId = callback.PaymentLinkId;
                row.ProviderTransactionDateTime = callback.TransactionDateTime;
                var other = await FinalAttempts(db, request.Id).AnyAsync(x => x.Id != row.Id && (x.Status == "CREATING" ||
                    x.Status == "PENDING" || x.Status == "RECONCILIATION_REQUIRED" || x.Status == "SUCCEEDED"), ct);
                if (!other && quote.AcceptedAt != null && callback.Amount == quote.AmountVnd && callback.Amount == row.AmountVnd &&
                    !string.IsNullOrWhiteSpace(callback.PaymentLinkId) &&
                    (row.PaymentLinkId == callback.PaymentLinkId || row.PaymentLinkId is null && identity) &&
                    (provider is null || identity) &&
                    ConsultationRepository.TryParseProviderDateTime(callback.TransactionDateTime, out var paid) &&
                    paid >= row.CreatedAt.AddMinutes(-2) && paid <= now.AddMinutes(5))
                {
                    row.PaidAt = paid.ToUniversalTime();
                    row.PaymentLinkId ??= callback.PaymentLinkId;
                    row.Status = "SUCCEEDED";
                    finalize = request.Status == RentalSupplementStatus.WaitingRentalPayment && paid <= row.ExpiresAt &&
                        quote.ExpiresAt > now && SupplementRent.VietnamDate(now) == quote.RentDate;
                }
                else if (!other) row.Status = "RECONCILIATION_REQUIRED";
                request.Status = finalize ? RentalSupplementStatus.Finalizing : RentalSupplementStatus.Exception;
                request.ReviewReason = finalize ? null : row.PaidAt <= row.ExpiresAt && quote.ExpiresAt <= now
                    ? "PayOS ghi nhận thanh toán đúng hạn. Xác minh đến sau khi báo phí hết hiệu lực; cần Admin đối soát."
                    : "Giao dịch tiền thuê cần Admin đối soát vì thời điểm, báo phí hoặc số tiền chưa khớp.";
                if (!finalize) await NotifyExceptionAsync(db, request, now, ct);
                request.Revision++;
            }
            else if (provider is not null && row.Status is "CREATING" or "PENDING" && row.ExpiresAt <= now)
                row.Status = "RECONCILIATION_REQUIRED";
            row.VerifiedAt = now;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        if (finalize) await FinalizeAsync(db, quote.RequestId, now, ct);
        return true;
    }

    public async Task RetryAsync(int actor, int id, CancellationToken ct)
    {
        await FindAsync(actor, await IsAdminAsync(actor, ct), id, false, ct);
        if (!await FinalizeAsync(db, id, clock.GetUtcNow(), ct))
            throw new ConflictException("Yêu cầu chưa đủ điều kiện hoàn tất hoặc cần Admin xử lý ngoại lệ.");
    }

    private static async Task<bool> FinalizeAsync(AppDbContext db, int id, DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"""SELECT "Id" FROM rental_supplements WHERE "Id" = {id} FOR UPDATE""", ct);
            var request = await db.Set<RentalSupplement>().Include(x => x.RentalZone).ThenInclude(x => x.Rental)
                .ThenInclude(x => x.RentalContract).Include(x => x.Quotes).ThenInclude(x => x.Hold)
                .Include(x => x.FinalQuotes).SingleAsync(x => x.Id == id, ct);
            await db.Entry(request).ReloadAsync(ct);
            if (request.Status == RentalSupplementStatus.Activated) return true;
            var final = request.FinalQuotes.MaxBy(x => x.Version);
            var service = request.Quotes.MaxBy(x => x.Version);
            if (request.Status != RentalSupplementStatus.Finalizing || final?.AcceptedAt is null || service?.AcceptedAt is null ||
                service.Hold.Status != RentalStockHoldStatus.Confirmed) return false;
            var zone = request.RentalZone;
            if (SupplementRent.VietnamDate(now) != final.RentDate || zone.EndsAt <= now ||
                 zone.Rental.RentalContract is not { Status: RentalStatus.ACTIVE } contract ||
                 zone.EndsAt != ReadFinal(final).ZoneEndsAt)
            {
                request.Status = RentalSupplementStatus.Exception;
                request.ReviewReason = "Ngày kích hoạt hoặc kỳ hạn Zone đã thay đổi sau khi chốt tiền thuê.";
                request.Revision++;
                await NotifyExceptionAsync(db, request, now, ct);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return false;
            }
            var acceptance = await AcceptedReportAsync(db, request, ct);
            var finals = FinalAttempts(db, id);
            if (!await FarmAccessQuery.AssignedFarmIds(db, request.OwnerId).ContainsAsync(contract.FarmId, ct)) return false;
            var rentPayment = await finals.SingleOrDefaultAsync(x => x.Status == "SUCCEEDED" && x.RentalSupplementFinalQuoteId == final.Id &&
                x.AmountVnd == final.AmountVnd && x.ProviderAmountVnd == x.AmountVnd && x.PaidAt != null, ct);
            var servicePrice = ReadQuote(service);
            var servicePayment = await ServiceAttempts(db, service.Id).SingleOrDefaultAsync(x => x.Status == "SUCCEEDED" &&
                x.AmountVnd == servicePrice.ServiceVnd && x.ProviderAmountVnd == x.AmountVnd && x.PaidAt != null, ct);
            if (acceptance.Id != final.AcceptanceId || final.AmountVnd > 0 && rentPayment is null ||
                servicePrice.ServiceVnd > 0 && servicePayment is null ||
                await finals.AnyAsync(x => x.Status != "SUCCEEDED" && (x.ProviderCode == "00" || x.Status == "RECONCILIATION_REQUIRED"), ct))
                return false;

            var snapshot = ReadFinal(final);
            var ids = snapshot.Devices.Select(x => x.SerialId).ToArray();
            var setups = await db.Set<InstallationDeviceSetup>().Include(x => x.Channels).Where(x => ids.Contains(x.StockSerialId) && x.ReleasedAt == null &&
                x.FunctionalCheck && x.ZoneId == zone.ZoneId && x.StockSerial.Report.JobId == acceptance.JobId &&
                x.StockSerial.Report.Status == InstallationStockReportStatus.Approved && x.StockSerial.ReleasedAt == null &&
                x.StockSerial.RentalSupplementLineId != null && db.Set<RentalSupplementLine>().Any(line => line.Id == x.StockSerial.RentalSupplementLineId && line.RequestId == id) &&
                x.StockSerial.Device.Status == InventoryDeviceStatus.Issued).ToArrayAsync(ct);
            if (setups.Length != ids.Length) return false;
            var company = await db.Set<RentalTermsVersion>().SingleAsync(x => x.Id == service.TermsVersionId, ct);
            var location = await db.Zones.Where(x => x.Id == zone.ZoneId).Select(x => new { x.Name, Farm = x.Farm.Name }).SingleAsync(ct);
            var owner = await db.Users.Where(x => x.Id == request.OwnerId).Select(x => x.FullName).SingleAsync(ct);
            var text = new StringBuilder(await ElectronicRentalFlow.AppendixDemonstrationPrefixAsync(db, zone.ElectronicRentalId, ct))
                .AppendLine($"Yêu cầu #{id} · Hợp đồng HĐ-{zone.ElectronicRentalId}")
                .AppendLine($"{company.Company} · {company.Address}" +
                    (RentalDocumentSettings.TaxIdForDisplay(company.TaxId) is { } tax ? $" · Mã số thuế {tax}" : ""))
                .AppendLine($"{company.Representative} · {company.Contact}")
                .AppendLine($"Khách hàng: {owner} · {location.Farm} · {location.Name}")
                .AppendLine($"Thuê từ {now.AddHours(7):HH:mm dd/MM/yyyy} đến {zone.EndsAt.AddHours(7):HH:mm dd/MM/yyyy}")
                .AppendLine($"Thời gian: {snapshot.Rent.Months} tháng, {snapshot.Rent.Days} ngày")
                .AppendLine($"Tiền thuê: {Money(final.AmountVnd)} · Phí dịch vụ: {Money(servicePrice.ServiceVnd)}")
                .AppendLine($"Di chuyển {Money(servicePrice.TravelVnd)} · Lắp đặt {Money(servicePrice.InstallationVnd)} · Cấu hình {Money(servicePrice.ConfigurationVnd)}")
                .AppendLine($"Tổng giá trị thực tế: {Money(final.AmountVnd + servicePrice.ServiceVnd)}")
                .AppendLine($"Đợt 1 {servicePayment?.OrderCode.ToString() ?? "0 đồng"} · Đợt 2 {rentPayment?.OrderCode.ToString() ?? "0 đồng"}")
                .AppendLine($"Nghiệm thu #{acceptance.Id}, báo cáo #{acceptance.ReportId} phiên bản {acceptance.ReportRevision}")
                .AppendLine($"Báo phí dịch vụ v{service.Version}, #{service.AcceptedById}, {service.AcceptedAt.Value.AddHours(7):HH:mm dd/MM/yyyy}: {service.Consent}")
                .AppendLine($"Chi phí thuê v{final.Version}, #{final.AcceptedById}, {final.AcceptedAt.Value.AddHours(7):HH:mm dd/MM/yyyy}: {final.Consent}")
                .AppendLine($"SHA-256 báo phí chính thức: {final.Sha256}");
            foreach (var line in snapshot.Lines)
                text.AppendLine($"{line.Title} · {line.Sku} × {line.Quantity} · {Money(line.MonthlyRentVnd)}/tháng");
            foreach (var device in snapshot.Devices) text.AppendLine($"{device.Name} · Serial {device.Serial}");
            var pdf = ElectronicRentalPdf.Generate("PHIẾU XÁC NHẬN THUÊ BỔ SUNG THIẾT BỊ", text.ToString());
            final.ConfirmationPdf = pdf;
            final.PdfSha256 = Digest(pdf);
            db.AddRange(setups.Select(x => new RentalInstalledSerial { RentalZoneId = zone.Id, SetupId = x.Id, RentalSupplementId = id }));
            db.Add(new RentalHistory { ContractId = contract.Id, Action = "SUPPLEMENT_ACTIVATED", StartAt = now, EndAt = zone.EndsAt,
                CreatedAt = now, Note = $"Kích hoạt yêu cầu thuê bổ sung #{id}." });
            var liveNodes = setups.Where(x => x.SensorNodeId.HasValue).Select(x => x.SensorNodeId!.Value).Distinct().ToArray();
            var liveChannels = setups.SelectMany(x => x.Channels).Where(x => x.ReleasedAt == null).Select(x => x.SensorChannelId).ToArray();
            await db.SensorNodes.Where(x => liveNodes.Contains(x.Id) && x.PendingRentalSupplementId == id)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.PendingRentalSupplementId, (int?)null), ct);
            await db.SensorChannels.Where(x => liveChannels.Contains(x.Id) && x.PendingRentalSupplementId == id)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.PendingRentalSupplementId, (int?)null), ct);
            request.ActivatedAt = now;
            request.WarrantyEndsAt = now.AddDays(7);
            request.Status = RentalSupplementStatus.Activated;
            request.Revision++;

            AddWebNotice(db, request.OwnerId, "Đã kích hoạt thiết bị thuê bổ sung", $"Mở yêu cầu #{id} để xem phiếu xác nhận và thiết bị.", now);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is ConflictException or DbUpdateException or InvalidOperationException or IOException or JsonException or Npgsql.PostgresException)
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }

    private static async Task NotifyExceptionAsync(AppDbContext db, RentalSupplement request, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var admin in await WorkflowNotifications.RecipientsForRoleAsync(db, RoleNames.FarmAdministrator, ct))
            db.Notifications.Add(new Notification { UserId = admin, Channel = NotificationChannel.WEB, Status = NotificationStatus.UNREAD,
                Subject = $"Cần xử lý thuê bổ sung #{request.Id}", Message = request.ReviewReason ?? "", CreatedAt = now });
    }
}
