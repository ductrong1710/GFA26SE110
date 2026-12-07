using System.Globalization;
using System.Security.Cryptography;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class CropConversionRepository
{
    internal const string PaymentType = "CROP_CONVERSION";

    private static IQueryable<PayOsTransaction> Payments(AppDbContext store, int id) =>
        store.Set<PayOsTransaction>().Where(x => x.CropConversionId == id && x.PaymentType == PaymentType);

    private static IQueryable<PayOsTransaction> OpenPayments(AppDbContext store, int id) =>
        Payments(store, id).Where(x => x.Status == "CREATING" || x.Status == "PENDING" ||
            x.Status == "RECONCILIATION_REQUIRED" || x.Status == "SUCCEEDED");

    private static object PaymentView(PayOsTransaction row, DateTimeOffset now) => new
    {
        orderCode = row.OrderCode.ToString(CultureInfo.InvariantCulture), row.PaymentType, row.AmountVnd,
        status = PayOsService.DisplayStatus(row, now), row.PaymentLinkId, row.CheckoutUrl, row.QrCode, row.ExpiresAt, row.PaidAt, row.VerifiedAt
    };

    private async Task RequirePaymentAccessAsync(int actor, int id, CancellationToken ct)
    {
        if (!await OwnerCanAccessAsync(actor, id, ct) && !await HasRoleAsync(actor, RoleNames.FarmAdministrator, ct))
            throw AccessDeniedException.OutsideScope();
        if (!await db.Set<CropConversion>().AnyAsync(x => x.Id == id, ct))
            throw new NotFoundException("Không tìm thấy yêu cầu chuyển đổi cây trồng.");
    }

    public async Task<object[]> PaymentsAsync(int actor, int id, CancellationToken ct)
    {
        await RequirePaymentAccessAsync(actor, id, ct);
        var rows = await Payments(db, id).AsNoTracking().OrderByDescending(x => x.Id).ToArrayAsync(ct);
        return rows.Select(x => PaymentView(x, clock.GetUtcNow())).ToArray();
    }

    public async Task<object> CheckoutAsync(int actor, int id, CancellationToken ct)
    {
        if (!await OwnerCanAccessAsync(actor, id, ct)) throw AccessDeniedException.OutsideScope();
        if (!provider.IsConfigured) throw new ConflictException("PayOS chưa được cấu hình.");
        var now = clock.GetUtcNow();
        PayOsTransaction attempt;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            await FlightReservation.LockAsync(db, ct);
            var row = await LockAsync(id, ct);
            await RequireTermAsync(row, now, ct);
            var result = ResultView(row);
            if (row.Status != CropConversionStatus.AwaitingPayment || row.ResultAcceptedAt is null ||
                result is null || result.Snapshot.CustomerPayableVnd <= 0 ||
                row.ExecutionDeadlineAt is not { } deadline || deadline <= now ||
                ZoneExpansionRepository.Hash(row.ResultSnapshotJson!) != result.Sha256)
                throw new ConflictException("Cần xác nhận bản quyết toán còn hiệu lực trước khi thanh toán.");
            if (result.Snapshot.JobId.HasValue)
            {
                var estimate = RequireEstimateVersion(await LatestEstimateAsync(id, ct),
                    result.Snapshot.EstimateVersion, result.Snapshot.EstimateHash);
                await CropConversionInstallation.RequireZoneEquipmentAsync(db, row.ZoneId,
                    CropConversionInstallation.AffectedSetups(ReadEstimate(estimate).Plan.Items), now, ct);
            }
            var current = await OpenPayments(db, id).SingleOrDefaultAsync(ct);
            if (current is { Status: "PENDING" } && current.ExpiresAt > now && current.CropConversionResultHash == result.Sha256)
                return PaymentView(current, now);
            if (current is not null) throw new ConflictException("Cần đối soát giao dịch đang tồn tại.");
            attempt = new PayOsTransaction
            {
                CropConversionId = id, CropConversionResultHash = result.Sha256, PaymentType = PaymentType,
                CreatedBy = actor, AmountVnd = result.Snapshot.CustomerPayableVnd,
                OrderCode = now.ToUnixTimeMilliseconds() * 1000 + RandomNumberGenerator.GetInt32(1000),
                PublicStatusToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(),
                CreatedAt = now, ExpiresAt = deadline
            };
            db.Add(attempt);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        try
        {
            var link = await provider.CreatePaymentLinkAsync(attempt.OrderCode, attempt.AmountVnd, $"CROP-{attempt.OrderCode}",
                attempt.PublicStatusToken!, attempt.ExpiresAt, ct);
            await db.Set<PayOsTransaction>().Where(x => x.Id == attempt.Id && x.Status == "CREATING")
                .ExecuteUpdateAsync(x => x.SetProperty(r => r.PaymentLinkId, link.PaymentLinkId)
                    .SetProperty(r => r.CheckoutUrl, link.CheckoutUrl).SetProperty(r => r.QrCode, link.QrCode)
                    .SetProperty(r => r.ExpiresAt, link.ExpiresAt.HasValue && link.ExpiresAt.Value < attempt.ExpiresAt ? link.ExpiresAt.Value : attempt.ExpiresAt)
                    .SetProperty(r => r.Status, link.ExpiresAt > attempt.ExpiresAt ? "RECONCILIATION_REQUIRED" : "PENDING"), ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            await db.Set<PayOsTransaction>().Where(x => x.Id == attempt.Id && x.Status == "CREATING")
                .ExecuteUpdateAsync(x => x.SetProperty(r => r.Status, "RECONCILIATION_REQUIRED"), ct);
            throw new ConflictException("Chưa xác minh được link PayOS. Cần đối soát trước khi tạo lại.");
        }
        await db.Entry(attempt).ReloadAsync(ct);
        return PaymentView(attempt, clock.GetUtcNow());
    }

    public async Task ReconcileAsync(int actor, int id, long orderCode, CancellationToken ct)
    {
        await RequirePaymentAccessAsync(actor, id, ct);
        var attempt = await Payments(db, id).AsNoTracking().SingleOrDefaultAsync(x => x.OrderCode == orderCode, ct)
            ?? throw new NotFoundException("Không tìm thấy giao dịch của yêu cầu chuyển đổi.");
        if (attempt.Status == "SUCCEEDED") return;
        var now = clock.GetUtcNow();
        PayOsProviderStatus proof;
        try
        {
            proof = await PayOsService.VerifyRentalLinkAsync(provider, orderCode, attempt.PaymentLinkId,
                attempt.AmountVnd, cancel: attempt.ExpiresAt <= now, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            throw new ConflictException("PayOS chưa xác nhận trạng thái giao dịch. Hãy thử đối soát lại.");
        }
        await ApplyPaymentAsync(db, id, ElectronicRentalRepository.ProviderCallback(orderCode, proof), proof, now, ct);
    }

    private async Task ReconcileDuePaymentsAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!provider.IsConfigured) return;
        var recheckBefore = now.AddMinutes(-5);
        var orders = await db.Set<PayOsTransaction>().AsNoTracking().Where(x => x.PaymentType == PaymentType &&
                (x.VerifiedAt == null || x.VerifiedAt <= recheckBefore) &&
                ((x.Status == "PENDING" || x.Status == "CREATING") && x.ExpiresAt <= now ||
                 x.Status == "RECONCILIATION_REQUIRED"))
            .OrderBy(x => x.VerifiedAt).ThenBy(x => x.Id).Take(50).ToArrayAsync(ct);
        foreach (var order in orders)
        {
            PayOsProviderStatus? proof = null;
            try
            {
                proof = await PayOsService.VerifyRentalLinkAsync(provider, order.OrderCode, order.PaymentLinkId,
                    order.AmountVnd, cancel: order.ExpiresAt <= now, ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                await db.Set<PayOsTransaction>().Where(x => x.Id == order.Id && x.Status == order.Status)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "RECONCILIATION_REQUIRED")
                        .SetProperty(x => x.VerifiedAt, now), ct);
            }
            if (proof is not null)
                await ApplyPaymentAsync(db, order.CropConversionId!.Value,
                    ElectronicRentalRepository.ProviderCallback(order.OrderCode, proof), proof, now, ct);
        }
    }

    internal static async Task<bool> ApplyPaymentAsync(AppDbContext store, int id, PayOsVerifiedWebhook callback,
        PayOsProviderStatus? providerStatus, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await store.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(store, ct);
        var row = await LockAsync(store, id, ct);
        var payment = await Payments(store, id).SingleAsync(x => x.OrderCode == callback.OrderCode, ct);
        await store.Entry(payment).ReloadAsync(ct);
        if (payment.Status == "SUCCEEDED") return true;
        if (providerStatus is not null && payment.ProviderCode != "00" &&
            PayOsService.IsInactiveUnpaid(providerStatus, payment.OrderCode, payment.PaymentLinkId, payment.AmountVnd))
        {
            payment.Status = "FAILED";
            payment.VerifiedAt = now;
        }
        else if (providerStatus is { Status: "Pending", AmountPaid: 0 } &&
            providerStatus.OrderCode == payment.OrderCode && providerStatus.AmountVnd == payment.AmountVnd &&
            (payment.PaymentLinkId is null || payment.PaymentLinkId == providerStatus.PaymentLinkId) &&
            !string.IsNullOrWhiteSpace(providerStatus.PaymentLinkId) && Uri.TryCreate(providerStatus.CheckoutUrl, UriKind.Absolute, out var url) &&
            url.Scheme == Uri.UriSchemeHttps && payment.ProviderCode != "00" && payment.ExpiresAt > now)
        {
            payment.PaymentLinkId = providerStatus.PaymentLinkId;
            payment.CheckoutUrl = providerStatus.CheckoutUrl!;
            payment.Status = "PENDING";
            payment.VerifiedAt = now;
        }
        else if (callback.Success && callback.Code == "00")
        {
            var result = ResultView(row);
            var termIsActive = await store.Set<ElectronicRentalZone>().AnyAsync(x => x.Id == row.RentalZoneId &&
                x.ZoneId == row.ZoneId && x.StartsAt <= now && x.EndsAt > now && x.Rental.ActivatedAt != null &&
                x.Rental.Request!.Farm.IsActive && x.Rental.RentalContract!.Status == RentalStatus.ACTIVE &&
                x.Rental.RentalContract.EndAt > now && x.Rental.RentalContract.OwnerId == row.OwnerId &&
                FarmAccessQuery.AssignedFarmIds(store, row.OwnerId).Contains(x.Rental.RentalContract.FarmId), ct);
            var providerMatches = providerStatus is not null && providerStatus.Status == "Paid" &&
                providerStatus.OrderCode == payment.OrderCode && providerStatus.AmountVnd == payment.AmountVnd &&
                providerStatus.AmountPaid == payment.AmountVnd && providerStatus.PaymentLinkId == callback.PaymentLinkId;
            var dateMatches = ConsultationRepository.TryParseProviderDateTime(callback.TransactionDateTime, out var paidAt) &&
                paidAt >= payment.CreatedAt.AddSeconds(-1) && paidAt <= now.AddMinutes(5) &&
                paidAt <= payment.ExpiresAt;
            var settled = result is not null &&
                (row.Status == CropConversionStatus.AwaitingPayment || row.Status == CropConversionStatus.Exception) &&
                termIsActive && row.ResultAcceptedAt is not null && payment.CreatedBy == row.OwnerId &&
                row.ExecutionDeadlineAt is { } deadline && paidAt <= deadline &&
                ZoneExpansionRepository.Hash(row.ResultSnapshotJson!) == result.Sha256 && result.Sha256 == payment.CropConversionResultHash &&
                result.Snapshot.CustomerPayableVnd == payment.AmountVnd &&
                callback.Amount == payment.AmountVnd && dateMatches && providerMatches &&
                !string.IsNullOrWhiteSpace(callback.PaymentLinkId) &&
                (payment.PaymentLinkId is null || payment.PaymentLinkId == callback.PaymentLinkId);

            payment.VerifiedAt = now;
            payment.ProviderCode = callback.Code;
            payment.ProviderAmountVnd = callback.Amount;
            payment.ProviderReference = callback.Reference;
            payment.ProviderPaymentLinkId = callback.PaymentLinkId;
            payment.ProviderTransactionDateTime = callback.TransactionDateTime;
            payment.Status = settled ? "SUCCEEDED" : "RECONCILIATION_REQUIRED";
            if (settled)
            {
                await tx.CreateSavepointAsync("crop_result", ct);
                try
                {
                    payment.PaymentLinkId = callback.PaymentLinkId;
                    payment.PaidAt = paidAt;
                    await CompleteResultAsync(store, row, result!, now, ct);
                    await store.SaveChangesAsync(ct);
                }
                catch (Exception ex) when (ex is ConflictException or DbUpdateException or IOException or InvalidOperationException)
                {
                    // Keep provider evidence while rolling back the operational changes as one unit.
                    await tx.RollbackToSavepointAsync("crop_result", ct);
                    store.ChangeTracker.Clear();
                    row = await LockAsync(store, id, ct);
                    payment = await Payments(store, id).SingleAsync(x => x.OrderCode == callback.OrderCode, ct);
                    payment.Status = "RECONCILIATION_REQUIRED";
                    payment.PaymentLinkId = callback.PaymentLinkId;
                    payment.ProviderCode = callback.Code;
                    payment.ProviderAmountVnd = callback.Amount;
                    payment.ProviderReference = callback.Reference;
                    payment.ProviderPaymentLinkId = callback.PaymentLinkId;
                    payment.ProviderTransactionDateTime = callback.TransactionDateTime;
                    payment.VerifiedAt = now;
                    row.Status = CropConversionStatus.Exception;
                    row.ExecutionIssue = "PayOS đã xác nhận giao dịch nhưng hồ sơ hoặc thiết bị cần Admin đối chiếu.";
                    await NotifyDeadlineAsync(store, row, "Thanh toán chuyển cây cần xử lý", now, ct);
                }
            }
        }
        else if (payment.ExpiresAt <= now && payment.Status is "CREATING" or "PENDING" or "RECONCILIATION_REQUIRED")
        {
            payment.Status = "RECONCILIATION_REQUIRED";
            payment.VerifiedAt = now;
        }
        await store.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return payment.Status == "SUCCEEDED";
    }
}
