using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class RentalSupplementRepository
{
    private Task<Dictionary<int, ZoneView>> ZoneViewsAsync(IQueryable<ElectronicRentalZone> terms, CancellationToken ct) =>
        (from term in terms.AsNoTracking()
         join zone in db.Zones on term.ZoneId equals zone.Id
         join survey in db.Set<SurveyZone>() on term.SurveyZoneId equals survey.Id
         let crop = db.Set<CropConversion>().Where(x => x.RentalZoneId == term.Id && x.Status == CropConversionStatus.Completed)
             .OrderByDescending(x => x.Id).Select(x => x.RequestedCrop).FirstOrDefault() ?? survey.Crop
         let open = db.Set<RentalSupplement>().Where(x => x.RentalZoneId == term.Id &&
             x.Status != RentalSupplementStatus.Cancelled && x.Status != RentalSupplementStatus.Rejected &&
             x.Status != RentalSupplementStatus.Activated).Select(x => (int?)x.Id).SingleOrDefault()
         select new
         {
             term.Id,
             View = new ZoneView(term.ZoneId, term.ElectronicRentalId, zone.Farm.Name, zone.Name, crop, term.EndsAt, open)
         }).ToDictionaryAsync(x => x.Id, x => x.View, ct);

    private async Task<View[]> ViewsAsync(IQueryable<RentalSupplement> source, bool admin, CancellationToken ct)
    {
        var rows = await (from row in source.AsNoTracking()
            join owner in db.Users on row.OwnerId equals owner.Id
            join installation in db.InstallationRequests on row.Id equals installation.RentalSupplementId into installations
            from installation in installations.DefaultIfEmpty()
            join job in db.InstallationJobs on installation.Id equals job.InstallationRequestId into jobs
            from job in jobs.DefaultIfEmpty()
            orderby row.Id descending
            select new
            {
                row.Id, row.Revision, row.Status, row.ReviewReason, row.RentalZoneId, row.AcceptanceId, owner.FullName,
                InstallationId = (int?)installation.Id, JobId = (int?)job.Id, JobStatus = (InstallationJobStatus?)job.Status
            }).ToArrayAsync(ct);
        if (rows.Length == 0) return [];

        // Use the selected IDs for each collection so lines and quote versions never multiply each other.
        var ids = rows.Select(x => x.Id).ToArray();
        var zoneIds = rows.Select(x => x.RentalZoneId).Distinct().ToArray();
        var zones = await ZoneViewsAsync(db.Set<ElectronicRentalZone>().Where(x => zoneIds.Contains(x.Id)), ct);
        var lines = await ViewLinesAsync(ids, ct);
        var quotes = await db.Set<RentalSupplementQuote>().AsNoTracking().Where(x => ids.Contains(x.RequestId))
            .OrderByDescending(x => x.Version)
            .Select(x => new
            {
                x.RequestId,
                View = new QuoteView(x.Version, x.Sha256, x.ExpiresAt, x.AcceptedAt, false, ReadQuote(x.SnapshotJson),
                    x.DeclinedAt, x.DeclineReason)
            }).ToArrayAsync(ct);
        var quotesByRequest = quotes.ToLookup(x => x.RequestId, x => x.View);
        var finals = await db.Set<RentalSupplementFinalQuote>().AsNoTracking().Where(x => ids.Contains(x.RequestId) &&
                !db.Set<RentalSupplementFinalQuote>().Any(later => later.RequestId == x.RequestId && later.Version > x.Version))
            .Select(x => new
            {
                x.RequestId,
                View = new FinalView(x.Version, x.Sha256, x.ExpiresAt, x.AcceptedAt, x.ConfirmationPdf != null,
                    ReadFinal(x.SnapshotJson), x.PdfSha256)
            }).ToDictionaryAsync(x => x.RequestId, x => x.View, ct);

        return rows.Select(x => new View(x.Id, x.Revision, x.Status.ToString(), x.ReviewReason, zones[x.RentalZoneId],
            x.FullName, lines[x.Id].ToArray(), quotesByRequest[x.Id].ToArray(), admin, x.InstallationId, x.JobId,
            x.JobStatus?.ToString(), x.AcceptanceId, finals.GetValueOrDefault(x.Id))).ToArray();
    }

    private async Task<ILookup<int, Line>> ViewLinesAsync(int[] ids, CancellationToken ct)
    {
        var lines = await db.Set<RentalSupplementLine>().AsNoTracking().Where(x => ids.Contains(x.RequestId))
            .OrderBy(x => x.ProductId).Select(x => new { x.RequestId, x.ProductId, x.Quantity }).ToArrayAsync(ct);
        var products = lines.DistinctBy(x => x.ProductId).Select(x => new LineInput(x.ProductId, x.Quantity)).ToArray();
        var catalog = await CatalogAsync(products, false, ct);
        return lines.Join(catalog, x => x.ProductId, x => x.ProductId,
            (line, product) => new { line.RequestId, Line = product with { Quantity = line.Quantity } })
            .ToLookup(x => x.RequestId, x => x.Line);
    }
}
