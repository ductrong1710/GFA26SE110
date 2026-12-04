using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class TravelFeePolicyRepository(AppDbContext db, TimeProvider clock) : ITravelFeePolicies
{
    private const long AdvisoryLock = 47102201;
    private IQueryable<TravelFeePolicyVersion> Versions => db.Set<TravelFeePolicyVersion>().AsNoTracking().OrderByDescending(row => row.Id);

    // An older schema uses the original tariff until the additive migration is installed.
    private async Task<bool> InstalledAsync(CancellationToken ct) => await db.Database.SqlQuery<bool>(
        $"SELECT to_regclass('public.travel_fee_policy_versions') IS NOT NULL AS \"Value\"").SingleAsync(ct);

    public async Task<SiteVisitTariff> CurrentAsync(CancellationToken ct, bool lockForProposal = false)
    {
        if (lockForProposal)
        {
            if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("A proposal transaction is required.");
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock_shared({AdvisoryLock})", ct);
        }
        if (!await InstalledAsync(ct)) return SiteVisitPricing.Tariff;
        return ToTariff(await Versions.FirstAsync(ct));
    }

    public async Task<IReadOnlyList<TravelFeePolicy>> HistoryAsync(CancellationToken ct)
    {
        if (!await InstalledAsync(ct)) throw new ConflictException("Cần cập nhật cơ sở dữ liệu trước khi quản lý biểu phí.");
        var versions = await Versions.ToListAsync(ct);
        var userIds = versions.Where(row => row.CreatedBy.HasValue).Select(row => row.CreatedBy!.Value).Distinct().ToArray();
        var names = await db.Users.AsNoTracking().Where(user => userIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.FullName, ct);
        return versions.Select(row => View(row, row.CreatedBy is int id ? names.GetValueOrDefault(id) : null)).ToArray();
    }

    public async Task<TravelFeePolicy> UpdateAsync(UpdateTravelFeePolicy request, int actor, CancellationToken ct)
    {
        var tariff = request.Validate();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({AdvisoryLock})", ct);
        if (!await InstalledAsync(ct)) throw new ConflictException("Cần cập nhật cơ sở dữ liệu trước khi quản lý biểu phí.");
        var current = await Versions.FirstAsync(ct);
        if (current.Id != request.ExpectedVersion) throw new ConflictException("Biểu phí đã thay đổi. Hãy tải lại phiên bản đang áp dụng.");
        var row = current;
        if (ToTariff(current) != (tariff with { Version = Version(current.Id) }))
        {
            row = new TravelFeePolicyVersion
            {
                Id = checked(current.Id + 1), FreeBelowKm = tariff.FreeBelowKm, FirstTierThroughKm = tariff.FirstTierThroughKm,
                BaseThroughKm = tariff.BaseThroughKm, FirstTierVnd = tariff.FirstTierVnd, BaseVnd = tariff.BaseVnd,
                ExtraVndPerKm = tariff.ExtraVndPerKm, EffectiveFrom = clock.GetUtcNow(), CreatedBy = actor,
                ChangeReason = request.ChangeReason!.Trim()
            };
            db.Add(row);
            await db.SaveChangesAsync(ct);
        }
        var name = await db.Users.Where(user => user.Id == row.CreatedBy).Select(user => user.FullName).SingleOrDefaultAsync(ct);
        await transaction.CommitAsync(ct);
        return View(row, name);
    }

    private static string Version(int id) => id == 1 ? SiteVisitPricing.RoadTariffVersion : $"TRAVEL-{id}";
    private static SiteVisitTariff ToTariff(TravelFeePolicyVersion row) => new(Version(row.Id), row.FreeBelowKm,
        row.FirstTierThroughKm, row.BaseThroughKm, row.FirstTierVnd, row.BaseVnd, row.ExtraVndPerKm);
    private static TravelFeePolicy View(TravelFeePolicyVersion row, string? name) =>
        new(row.Id, ToTariff(row), row.EffectiveFrom, row.CreatedBy, name, row.ChangeReason);
}
