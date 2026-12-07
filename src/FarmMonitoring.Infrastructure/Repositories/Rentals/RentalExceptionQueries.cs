using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static class RentalExceptionQueries
{
    public static RentalExceptionPayment Payment(PayOsTransaction row, int version) =>
        new(row.OrderCode.ToString(System.Globalization.CultureInfo.InvariantCulture), row.PaymentType, version, row.Status,
            row.PaymentLinkId ?? row.ProviderPaymentLinkId, row.ProviderReference, row.AmountVnd,
            row.PaidAt != null && row.Status == "SUCCEEDED" ? row.ProviderAmountVnd : null,
            row.ExpiresAt, row.PaidAt, row.WebhookReceivedAt, row.VerifiedAt);

    public static Task<RentalExceptionHold[]> HoldsAsync(AppDbContext db, int[] ids, CancellationToken ct) =>
        db.Set<RentalStockHold>().AsNoTracking().Where(h => ids.Contains(h.Id)).OrderBy(h => h.Id)
            .Select(h => new RentalExceptionHold(h.Id, h.Status.ToString(), h.ExpiresAt, h.ConfirmedAt, h.ReleasedAt,
                h.ReleaseReason, h.Lines.Select(l => new RentalExceptionHoldLine(l.Sku, l.Quantity)).ToArray())).ToArrayAsync(ct);

    public static Task<RentalExceptionAcceptance?> AcceptanceAsync(AppDbContext db, int? jobId, CancellationToken ct) =>
        jobId is null ? Task.FromResult<RentalExceptionAcceptance?>(null) :
            db.Set<InstallationAcceptance>().AsNoTracking().Where(a => a.JobId == jobId)
                .OrderByDescending(a => a.Id).Select(a => new RentalExceptionAcceptance(a.Id, a.Outcome.ToString(),
                    a.ReportRevision, a.DecidedAt)).FirstOrDefaultAsync(ct);

    public static async Task<RentalExceptionSerial[]> SerialsAsync(AppDbContext db, int? jobId, CancellationToken ct)
    {
        if (jobId is null) return [];
        var rows = await (from serial in db.Set<InstallationStockSerial>().AsNoTracking()
                          join item in db.Set<InventoryDeviceType>() on serial.Device.ProductId equals item.Id
                          where serial.Report.JobId == jobId && serial.Report.Status == InstallationStockReportStatus.Approved
                          orderby serial.Id
                          select new
                          {
                              serial.Id, serial.ReportId, serial.InventoryDeviceId, Code = serial.Device.DeviceCode, item.Sku, serial.Device.Status,
                              IssuedAt = serial.Report.ReviewedAt, serial.ReleasedAt,
                              TripReturnedAt = db.Set<InstallationTrip>().Where(t => t.JobId == jobId &&
                                  (t.Id == serial.Report.TripId || serial.Report.TripId == null && t.Number == 1))
                                  .Select(t => t.ReturnedAt).FirstOrDefault(),
                          }).ToArrayAsync(ct);
        var serialIds = rows.Select(x => x.Id).ToArray();
        var setups = await db.Set<InstallationDeviceSetup>().AsNoTracking()
            .Where(s => serialIds.Contains(s.StockSerialId))
            .Select(s => new
            {
                s.Id, s.StockSerialId, s.ConfiguredAt, s.ReleasedAt,
                HqReceivedAt = db.Set<RentalRetrievalItem>().Where(i => i.SetupId == s.Id && i.ReceivedAt != null).Max(i => i.ReceivedAt),
                Entitlement = db.Set<ElectronicRentalZone>().SelectMany(z => z.Serials.Where(l => l.SetupId == s.Id)
                    .Select(l => (DateTimeOffset?)(l.EffectiveAt ?? z.StartsAt))).Min(),
            }).ToArrayAsync(ct);
        var evidence = new List<RentalExceptionSerial>();
        foreach (var row in rows)
        {
            var matches = setups.Where(s => s.StockSerialId == row.Id).ToArray();
            var installed = matches.OrderByDescending(s => s.ReleasedAt is null).ThenByDescending(s => s.Id).FirstOrDefault();
            // Returning to HQ is a trip milestone. A serial needs separate warehouse evidence.
            var received = matches.Select(s => s.HqReceivedAt).Max();
            if (received is null && row.ReleasedAt.HasValue)
                received = await db.Set<StockMovement>().Where(m => m.Device.Id == row.InventoryDeviceId &&
                    m.InstallationStockReportId == row.ReportId && m.CreatedAt == row.ReleasedAt &&
                    (m.Status == InventoryDeviceStatus.Available || m.Status == InventoryDeviceStatus.Damaged))
                    .Select(m => (DateTimeOffset?)m.CreatedAt).FirstOrDefaultAsync(ct);
            evidence.Add(new(row.Id, row.Code, row.Sku, row.Status.ToString(), row.IssuedAt, installed?.ConfiguredAt,
                installed?.ReleasedAt, row.TripReturnedAt, received, matches.Select(s => s.Entitlement).Min()));
        }
        return [.. evidence];
    }
}
