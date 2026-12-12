using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ElectronicRentalRepository
{
    private const string RentalNonPaymentClause = "Nếu bên thuê không hoàn tất thanh toán đợt 2 và hợp đồng bị hủy theo thỏa thuận này, tiền cọc đã thanh toán không được hoàn lại.";
    private const string NonPaymentClause = "Nếu bên thuê không hoàn tất thanh toán đợt 2 và hợp đồng bị hủy theo thỏa thuận này, tiền cọc và phí CropFlex đã thanh toán không được hoàn lại. Quyền lợi CropFlex không được kích hoạt.";
    public sealed record CancelInput(string ContactOutcome, string Reason);
    public sealed record RetrievalSerial(int SetupId, int StockSerialId, int? ZoneId, string EquipmentScope, string Serial);
    public sealed record RentalCancellation(int RetrievalRequestId, int FarmId, int DocumentVersion, string DocumentSha256,
        string ContactOutcome, string Reason, int CancelledById, DateTimeOffset CancelledAt,
        long DepositVnd, long CropFlexVnd, bool ForfeitureApplies, bool FinancialReviewRequired, RetrievalSerial[] Serials);

    public async Task<RentalCancellation> CancelAsync(int user, int id, CancelInput input, IPayOsClient provider, CancellationToken ct)
    {
        var actor = await ActorAsync(user, ct);
        if (!actor.Admin) throw AccessDeniedException.OutsideScope();
        var reason = input.Reason?.Trim();
        if (input.ContactOutcome is not ("DECLINED" or "UNREACHABLE") || string.IsNullOrEmpty(reason) || reason.Length > 1000)
            throw new ValidationException("Chọn kết quả liên hệ và nhập lý do hủy, tối đa 1000 ký tự.");
        var rental = await AccessAsync(actor, id, false, ct);
        if (rental.CancellationJson is { } done) return ReadCancellation(done);
        var now = clock.GetUtcNow();
        var attempts = await BalanceAttempts(db, id).AsNoTracking().OrderByDescending(x => x.Id).ToArrayAsync(ct);
        if (!EligibleForCancellation(rental, attempts.FirstOrDefault(), now) || !provider.IsConfigured)
            throw new ConflictException("Hợp đồng chưa đủ điều kiện hủy sau khi hết hạn thanh toán.");
        var verified = new Dictionary<long, PayOsProviderStatus>();
        foreach (var attempt in attempts)
        {
            if (attempt.PaidAt != null || attempt.ProviderCode == "00" || attempt.Status is "SUCCEEDED" or "CREATING")
                throw new ConflictException("Có giao dịch đã thanh toán hoặc đang tạo link.");
            PayOsProviderStatus proof;
            try
            {
                proof = await PayOsService.VerifyRentalLinkAsync(provider, attempt.OrderCode, attempt.PaymentLinkId, attempt.AmountVnd, cancel: true, ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                throw new ConflictException("Chưa xác minh được giao dịch PayOS để hủy.");
            }
            if (proof.Status == "Paid")
            {
                await ApplyBalancePaymentAsync(db, id, ProviderCallback(attempt.OrderCode, proof), proof, now, ct);
                throw new ConflictException("PayOS đã ghi nhận thanh toán. Không thể hủy.");
            }
            if (!PayOsService.IsInactiveUnpaid(proof, attempt.OrderCode, attempt.PaymentLinkId, attempt.AmountVnd))
                throw new ConflictException("Giao dịch cũ còn hiệu lực hoặc chưa xác minh được.");
            verified.Add(attempt.OrderCode, proof);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM electronic_rentals WHERE id = {id} FOR UPDATE", ct);
        await db.Entry(rental).ReloadAsync(ct);
        if (rental.CancellationJson is { } concurrent) return ReadCancellation(concurrent);
        var current = await BalanceAttempts(db, id).OrderByDescending(x => x.Id).ToArrayAsync(ct);
        if (!EligibleForCancellation(rental, current.FirstOrDefault(), now) || current.Length != verified.Count ||
            current.Any(x => x.PaidAt != null || x.ProviderCode == "00" || x.Status is "SUCCEEDED" or "CREATING" ||
                !verified.TryGetValue(x.OrderCode, out var proof) ||
                !PayOsService.IsInactiveUnpaid(proof, x.OrderCode, x.PaymentLinkId, x.AmountVnd)))
            throw new ConflictException("Trạng thái thanh toán đã thay đổi trong khi đối soát.");
        var acceptance = await RequireAcceptedAsync(db, rental, ct);
        var document = Latest(rental)!;
        var terms = await db.Set<RentalTermsVersion>().AsNoTracking().SingleAsync(x => x.Id == document.TermsVersionId, ct);
        var applies = terms.NonPaymentForfeiture && (document.Content.Contains(NonPaymentClause, StringComparison.Ordinal) ||
            rental.CropFlexVnd == 0 && document.Content.Contains(RentalNonPaymentClause, StringComparison.Ordinal));
        var serials = await db.Set<InstallationDeviceSetup>().AsNoTracking()
            .Where(x => x.StockSerial.Report.JobId == acceptance.JobId && x.StockSerial.Report.Status == InstallationStockReportStatus.Approved &&
                x.ReleasedAt == null && x.StockSerial.ReleasedAt == null && x.StockSerial.Device.Status == InventoryDeviceStatus.Issued)
            .OrderBy(x => x.StockSerialId)
            .Select(x => new RetrievalSerial(x.Id, x.StockSerialId, x.ZoneId, x.EquipmentScope, x.StockSerial.Device.DeviceCode)).ToArrayAsync(ct);
        if (serials.Length == 0 || serials.Select(x => x.StockSerialId).Distinct().Count() != serials.Length)
            throw new ConflictException("Không xác định được danh sách serial cần thu hồi.");
        // One pending retrieval snapshot per rental. B9.8 owns assignment, travel and stock return.
        var cancellation = new RentalCancellation(id, rental.Request!.FarmId, document.Version, document.Sha256,
            input.ContactOutcome, reason, user, now, rental.DepositVnd, rental.CropFlexVnd, applies, !applies, serials);
        rental.CancellationJson = JsonSerializer.Serialize(cancellation, ElectronicRentalFlow.Json);
        foreach (var attempt in current)
        {
            attempt.Status = verified[attempt.OrderCode].Status == "Expired" ? "EXPIRED" : "FAILED";
            attempt.VerifiedAt = now;
        }
        await NotifyBalanceAdminsAsync(db, applies ? "Hợp đồng đã hủy, chờ thu hồi" : "Hợp đồng đã hủy, cần xử lý tài chính",
            $"HĐ-{id} · chờ thu hồi {serials.Length} thiết bị. /app/rental-contracts/electronic/{id}", now, ct);
        await WorkflowNotifications.AddForUserAsync(db, rental.Request.OwnerId, "Hợp đồng đã hủy, chờ thu hồi",
            $"HĐ-{id} đã hủy. /app/rental-contracts/electronic/{id}", now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return cancellation;
    }

    private static bool EligibleForCancellation(ElectronicRental rental, PayOsTransaction? latest, DateTimeOffset now) =>
        rental.CancellationJson is null && rental.ActivatedAt is null && rental.BalanceVerifiedAt is null &&
        rental.BalanceVnd > 0 && rental.AcceptanceId != null && ElectronicRentalFlow.IsSigned(rental) &&
        latest is { PaymentLinkId: not null } && latest.ExpiresAt <= now;

    private static RentalCancellation ReadCancellation(string json) =>
        JsonSerializer.Deserialize<RentalCancellation>(json, ElectronicRentalFlow.Json)!;
}
