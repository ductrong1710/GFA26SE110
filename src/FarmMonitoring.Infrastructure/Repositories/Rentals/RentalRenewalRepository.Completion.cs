using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class RentalRenewalRepository
{
    private static async Task<string?> TryCompleteAsync(AppDbContext store, RentalRenewal row, int zone,
        PayOsTransaction payment, DateTimeOffset now, bool manual, CancellationToken ct)
    {
        var term = await LoadTermAsync(store, row.ElectronicRentalId, zone, ct);
        var contract = term.Rental.RentalContract!;
        var quote = ReadQuote(row);
        FarmPricing farm;
        Asset[] actual;
        try
        {
            await RequireTermAsync(store, term, ct);
            await RentalRetrievalRepository.RequireRenewableAsync(store, row.ElectronicRentalId, contract.FarmId, zone, false, ct);
            farm = await FarmPricingAsync(store, term, ct);
            actual = await AssetsAsync(store, term, ct);
        }
        catch (ConflictException ex)
        {
            return ex.Message;
        }
        if (contract.OwnerId != row.OwnerId || term.EndsAt != row.OldEndsAt ||
            term.StartsAt != quote.OldStartsAt || Hash(quote) != row.QuoteHash || !actual.SequenceEqual(quote.Assets) ||
            !term.Rental.Documents.Any(x => x.Version == quote.DocumentVersion && x.Sha256 == quote.DocumentHash &&
                x.AcceptedAt != null && x.RevokedAt == null) || !row.Assisted && row.OwnerConfirmedAt is null ||
            payment.AmountVnd != row.AmountVnd || payment.PaidAt is null)
            return "Kỳ thuê, thiết bị hoặc báo giá đã thay đổi. Cần xử lý tài chính.";

        if (manual && term.EndsAt > now) return "Chỉ xác nhận ngoại lệ cho Zone đã hết hạn.";
        var start = row.Assisted || manual ? now : term.EndsAt;
        var end = End(start, row.Months, row.Days);
        if (end <= now || farm.MonthlyVnd != quote.FarmMonthlyVnd || !farm.Assets.SequenceEqual(quote.FarmAssets) ||
            FarmAmount(contract.StartAt, contract.EndAt, start, end, farm.MonthlyVnd) != quote.FarmVnd)
            return "Kỳ thực tế hoặc phần tài sản dùng chung khác báo giá. Cần xử lý tài chính.";

        var location = await store.Zones.Where(x => x.Id == zone).Select(x => new { x.Name, Farm = x.Farm.Name }).SingleAsync(ct);
        var appendix = ElectronicRentalPdf.Generate("PHỤ LỤC GIA HẠN THUÊ THIẾT BỊ",
            ElectronicRentalPdf.DemonstrationPrefix(term.Rental.Documents.Single(x => x.Version == quote.DocumentVersion).Content) +
            $"Hợp đồng HĐ-{row.ElectronicRentalId} · tài liệu v{quote.DocumentVersion} · {quote.DocumentHash}\n" +
            $"{location.Farm} · {location.Name} · gia hạn #{row.Id} v{row.QuoteVersion}\n" +
            $"Kỳ cũ: {VietnamTime(term.StartsAt)} đến {VietnamTime(term.EndsAt)}\n" +
            $"Kỳ gia hạn: {VietnamTime(start)} đến {VietnamTime(end)}\n" +
            $"Gián đoạn: {(start > term.EndsAt ? VietnamTime(term.EndsAt) + " đến " + VietnamTime(start) : "Không")}\n" +
            $"Thanh toán: {payment.AmountVnd:N0} VNĐ · PayOS #{payment.OrderCode} · {VietnamTime(payment.PaidAt.Value)}\n" +
            $"Xác minh: {VietnamTime(now)} · SHA-256 báo giá {row.QuoteHash}\n" +
            (row.OwnerConfirmedAt is { } confirmed ? $"Bên thuê (tài khoản số {row.OwnerId}) xác nhận báo giá lúc {VietnamTime(confirmed)}.\n"
                : $"Đề nghị do Bên cho thuê hỗ trợ (tài khoản số {row.CreatedById}). Phụ lục ghi nhận giao dịch đã xác minh.\n") +
            (row.ResolvedById is int resolver ? $"Xác nhận xử lý bởi Bên cho thuê (tài khoản số {resolver}). {row.ResolutionNote}" : ""));
        term.EndsAt = end;
        var otherEnd = await Terms(store, row.ElectronicRentalId).Where(x => x.Id != term.Id)
            .MaxAsync(x => (DateTimeOffset?)x.EndsAt, ct);
        contract.EndAt = otherEnd is { } latest && latest > end ? latest : end;
        contract.Status = RentalStatus.ACTIVE;
        contract.WarnedForEndAt = null;
        contract.Revision++;
        row.Status = RentalRenewalStatus.Completed;
        row.Issue = null;
        row.EffectiveFrom = start;
        row.EffectiveUntil = end;
        row.ClosedAt = now;
        row.AppendixPdf = appendix;
        row.AppendixHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(appendix)).ToLowerInvariant();
        await RentalRetrievalRepository.CancelForRenewalAsync(store, contract.FarmId, zone, row.ResolvedById ?? row.CreatedById, now, ct);
        store.Add(new RentalHistory
        {
            ContractId = contract.Id, Action = "ELECTRONIC_RENTAL_RENEWED", UserId = row.ResolvedById ?? row.CreatedById,
            CreatedAt = now, StartAt = start, EndAt = end,
            Note = $"Zone #{zone} · gia hạn #{row.Id} · PayOS #{payment.OrderCode}."
        });
        return null;
    }

    private static string VietnamTime(DateTimeOffset at) => at.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm '(UTC+7)'");
}
