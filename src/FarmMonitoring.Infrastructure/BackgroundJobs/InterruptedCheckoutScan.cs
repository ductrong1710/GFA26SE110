using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.BackgroundJobs;

// One cursor per worker and payment type. A restart can safely repeat a read, never mark it verified.
internal sealed class InterruptedCheckoutScan
{
    private const int PageSize = 20;
    private (DateTimeOffset Until, DateTimeOffset After, long Id)? cursor;

    public async Task<PayOsTransaction[]> NextAsync(IQueryable<PayOsTransaction> candidates,
        DateTimeOffset now, CancellationToken ct)
    {
        // Freeze each pass so new orders and fresh verification timestamps cannot delay wraparound.
        var until = cursor?.Until ?? now;
        var cutoff = until.AddMinutes(-2);
        var query = candidates.AsNoTracking().Where(x => x.PaymentLinkId == null && x.CreatedAt <= cutoff &&
            (x.Status == "CREATING" || x.Status == "RECONCILIATION_REQUIRED") &&
            (x.VerifiedAt == null || x.VerifiedAt <= until));
        if (cursor is { } previous)
            query = query.Where(x => (x.VerifiedAt ?? x.CreatedAt) > previous.After ||
                (x.VerifiedAt ?? x.CreatedAt) == previous.After && x.Id > previous.Id);

        var rows = await query.OrderBy(x => x.VerifiedAt ?? x.CreatedAt).ThenBy(x => x.Id)
            .Take(PageSize + 1).ToArrayAsync(ct);
        if (rows.Length <= PageSize)
        {
            cursor = null;
            return rows;
        }
        var last = rows[PageSize - 1];
        cursor = (until, last.VerifiedAt ?? last.CreatedAt, last.Id);
        return rows[..PageSize];
    }
}
