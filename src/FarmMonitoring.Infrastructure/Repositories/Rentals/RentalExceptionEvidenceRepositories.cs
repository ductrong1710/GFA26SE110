using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class RentalSupplementRepository
{
    public async Task<RentalExceptionEvidence> ExceptionEvidenceAsync(int id, int actor, CancellationToken ct)
    {
        if (!await IsAdminAsync(actor, ct)) throw AccessDeniedException.OutsideScope();
        var row = await FindAsync(actor, true, id, false, ct);
        var jobId = await db.InstallationJobs.Where(j => j.InstallationRequest.RentalSupplementId == id)
            .Select(j => (int?)j.Id).SingleOrDefaultAsync(ct);
        var finals = await db.Set<RentalSupplementFinalQuote>().AsNoTracking().Where(q => q.RequestId == id).ToArrayAsync(ct);
        var serviceIds = row.Quotes.Select(q => q.Id).ToArray();
        var finalIds = finals.Select(q => q.Id).ToArray();
        var payments = await db.Set<PayOsTransaction>().AsNoTracking().Where(p =>
            p.RentalSupplementQuoteId.HasValue && serviceIds.Contains(p.RentalSupplementQuoteId.Value) ||
            p.RentalSupplementFinalQuoteId.HasValue && finalIds.Contains(p.RentalSupplementFinalQuoteId.Value))
            .OrderByDescending(p => p.Id).ToArrayAsync(ct);
        var quotes = row.Quotes.OrderByDescending(q => q.Version)
            .Select(q => new RentalExceptionQuote("Service", q.Version, q.Sha256, ReadQuote(q).ServiceVnd,
                q.ExpiresAt, q.AcceptedAt, q.HoldId, q.DeclinedAt, q.DeclineReason))
            .Concat(finals.OrderByDescending(q => q.Version).Select(q => new RentalExceptionQuote("Rent", q.Version,
                q.Sha256, q.AmountVnd, q.ExpiresAt, q.AcceptedAt, null))).ToArray();
        var final = finals.MaxBy(q => q.Version);
        var now = clock.GetUtcNow();
        return new(row.Status.ToString(), row.ReviewReason, row.RentalZone.StartsAt, row.RentalZone.EndsAt,
            row.RentalZone.ZoneId, jobId, row.ActivatedAt, await RentalExceptionQueries.AcceptanceAsync(db, jobId, ct),
            quotes, payments.Select(p => RentalExceptionQueries.Payment(p, p.RentalSupplementQuoteId is int service
                ? row.Quotes.Single(q => q.Id == service).Version : finals.Single(q => q.Id == p.RentalSupplementFinalQuoteId).Version)).ToArray(),
            await RentalExceptionQueries.HoldsAsync(db, row.Quotes.Select(q => q.HoldId).ToArray(), ct),
            await RentalExceptionQueries.SerialsAsync(db, jobId, ct),
            row.Status == RentalSupplementStatus.Finalizing && final is { AcceptedAt: not null } &&
                final.RentDate == SupplementRent.VietnamDate(now) && row.RentalZone.EndsAt > now,
            "Chỉ thử lại khi đang hoàn tất, giá chính thức còn phù hợp ngày và kỳ thuê, nghiệm thu, tiền và serial đều hợp lệ.");
    }
}

public sealed partial class ZoneExpansionRepository
{
    public async Task<RentalExceptionEvidence> ExceptionEvidenceAsync(int id, int actor, CancellationToken ct)
    {
        if (!(await RolesAsync(actor, ct)).Contains(RoleNames.FarmAdministrator)) throw AccessDeniedException.OutsideScope();
        var row = await AccessAsync(id, actor, false, ct);
        var contract = row.Rental.RentalContract!;
        var jobId = row.ProposalId is int proposal ? await db.InstallationJobs.Where(j => j.InstallationRequest.ProposalId == proposal)
            .Select(j => (int?)j.Id).SingleOrDefaultAsync(ct) : null;
        var quotes = await db.Set<RentalZoneExpansionQuote>().AsNoTracking().Where(q => q.ExpansionId == id)
            .OrderBy(q => q.Kind).ThenByDescending(q => q.Version).ToArrayAsync(ct);
        var payments = await Attempts(db, id).AsNoTracking().OrderByDescending(p => p.Id).ToArrayAsync(ct);
        var final = quotes.FirstOrDefault(q => q.Kind == ZoneExpansionQuoteKind.Final);
        var now = clock.GetUtcNow();
        return new(row.Status.ToString(), row.Note, contract.StartAt, contract.EndAt, row.ZoneId, jobId, row.ActivatedAt,
            await RentalExceptionQueries.AcceptanceAsync(db, jobId, ct),
            quotes.Select(q => new RentalExceptionQuote(q.Kind.ToString(), q.Version, q.Sha256, q.AmountVnd,
                q.ExpiresAt, q.AcceptedAt, q.HoldId)).ToArray(),
            payments.Select(p => RentalExceptionQueries.Payment(p, quotes.Single(q => q.Id == p.ZoneExpansionQuoteId).Version)).ToArray(),
            await RentalExceptionQueries.HoldsAsync(db, quotes.Select(q => q.HoldId).OfType<int>().ToArray(), ct),
            await RentalExceptionQueries.SerialsAsync(db, jobId, ct),
            row.Status == ZoneExpansionStatus.Paid && final is { AcceptedAt: not null } && final.ExpiresAt > now &&
                final.RentDate == SupplementRent.VietnamDate(now) && contract.EndAt > now,
            "Chỉ thử lại khi đã xác minh tiền và đang chờ kích hoạt, báo giá còn hiệu lực, ranh giới và serial khớp nghiệm thu.");
    }
}
