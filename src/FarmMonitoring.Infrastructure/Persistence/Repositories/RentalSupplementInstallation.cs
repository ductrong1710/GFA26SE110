using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static class RentalSupplementInstallation
{
    internal static async Task<(RentalSupplement Row, RentalSupplementQuote Quote)> ReadyAsync(
        AppDbContext db, int id, DateTimeOffset now, CancellationToken ct, bool preparing = false)
    {
        var row = await db.Set<RentalSupplement>().Include(x => x.RentalZone).ThenInclude(x => x.Rental)
            .ThenInclude(x => x.RentalContract).Include(x => x.Lines).Include(x => x.Quotes).ThenInclude(x => x.Hold)
            .SingleAsync(x => x.Id == id, ct);
        var quote = row.Quotes.MaxBy(x => x.Version);
        if (row.Status != RentalSupplementStatus.ReadyForInstallation || quote?.AcceptedAt is null ||
            quote.Hold.Status != RentalStockHoldStatus.Confirmed || (!preparing && row.RentalZone.EndsAt <= now) ||
            row.RentalZone.Rental.RentalContract is not { Status: RentalStatus.ACTIVE } contract ||
            !await FarmAccessQuery.AssignedFarmIds(db, row.OwnerId).ContainsAsync(contract.FarmId, ct))
            throw new ConflictException("Báo phí, phí dịch vụ và giữ kho phải được xác nhận trước khi phân công.");
        return (row, quote);
    }
}
