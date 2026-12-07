using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class CropConversionRepository
{
    private Task<CropFlexAllocation?> HeldAllocationAsync(int conversionId, CancellationToken ct) =>
        db.Set<CropFlexAllocation>().SingleOrDefaultAsync(x =>
            x.ConversionId == conversionId && x.Status == CropFlexAllocationStatus.Held, ct);

    // The caller holds the Zone lock through the estimate transaction.
    private async Task ReplaceAllocationAsync(CropConversion row, int version, long amount, DateTimeOffset now, CancellationToken ct)
    {
        var current = await HeldAllocationAsync(row.Id, ct);
        if (current?.QuoteVersion == version && current.AmountVnd == amount) return;
        var limit = await db.Set<ElectronicRentalZone>().Where(x => x.Id == row.RentalZoneId).Select(x => x.CropFlexLimitVnd).SingleAsync(ct);
        var committed = await db.Set<CropFlexAllocation>().Where(x => x.Conversion.RentalZoneId == row.RentalZoneId &&
            (x.Status == CropFlexAllocationStatus.Consumed || x.Status == CropFlexAllocationStatus.Held && x.ConversionId != row.Id))
            .SumAsync(x => x.AmountVnd, ct);
        if (amount < 0 || committed > limit || amount > limit - committed)
            throw new ConflictException("Hạn mức CropFlex không đủ cho báo giá.");
        if (current is not null)
        {
            ReleaseAllocation(current, now);
            // Release the partial unique index entry before inserting the new version.
            await db.SaveChangesAsync(ct);
        }
        if (amount > 0)
            db.Add(new CropFlexAllocation { ConversionId = row.Id, QuoteVersion = version, AmountVnd = amount, CreatedAt = now });
    }

    private async Task ReleaseAllocationAsync(int id, DateTimeOffset now, CancellationToken ct)
    {
        if (await HeldAllocationAsync(id, ct) is { } row) ReleaseAllocation(row, now);
    }

    private static void ReleaseAllocation(CropFlexAllocation row, DateTimeOffset now)
    {
        row.Status = CropFlexAllocationStatus.Released;
        row.SettledAt = now;
    }

    private async Task RequireAllocationAsync(int id, int version, long amount, CancellationToken ct)
    {
        var current = await HeldAllocationAsync(id, ct);
        if (amount == 0 ? current is not null : current is null || current.QuoteVersion != version || current.AmountVnd != amount)
            throw new ConflictException("Khoản giữ CropFlex không khớp báo giá.");
    }

    // Called by finalization in its transaction after validating the final quote and completion.
    private static async Task ConsumeAllocationAsync(AppDbContext db, CropConversion conversion, int version, long amount, DateTimeOffset now, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("CropFlex settlement requires a transaction.");
        var id = conversion.Id;
        if (conversion.Status != CropConversionStatus.Completed)
            throw new ConflictException("Chỉ ghi nhận sử dụng CropFlex khi yêu cầu hoàn tất.");
        var prior = await db.Set<CropFlexAllocation>().SingleOrDefaultAsync(x =>
            x.ConversionId == id && x.Status == CropFlexAllocationStatus.Consumed, ct);
        if (prior?.QuoteVersion == version && prior.AmountVnd == amount) return;
        if (prior is not null) throw new ConflictException("Yêu cầu đã ghi nhận sử dụng CropFlex.");
        var held = await db.Set<CropFlexAllocation>().SingleOrDefaultAsync(x =>
            x.ConversionId == id && x.Status == CropFlexAllocationStatus.Held, ct);
        if (amount < 0 || (held is null ? amount != 0 : held.QuoteVersion != version || held.AmountVnd < amount))
            throw new ConflictException("Khoản giữ CropFlex không khớp báo giá.");
        if (held is not null)
        {
            if (amount == 0) ReleaseAllocation(held, now);
            else
            {
                held.ReleasedAmountVnd = held.AmountVnd - amount;
                held.AmountVnd = amount;
                held.Status = CropFlexAllocationStatus.Consumed;
                held.SettledAt = now;
            }
        }
    }
}
