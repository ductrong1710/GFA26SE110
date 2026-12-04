using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalFees;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class TechnicalFeePolicyRepository(AppDbContext db, TimeProvider clock) : ITechnicalFeePolicies
{
    private const long AdvisoryLock = 47102203;
    private IQueryable<TechnicalFeePolicyVersion> Versions =>
        db.Set<TechnicalFeePolicyVersion>().AsNoTracking().OrderByDescending(row => row.Id);

    private async Task EnsureInstalledAsync(CancellationToken ct)
    {
        if (!await db.Database.SqlQuery<bool>(
                $"SELECT to_regclass('public.technical_fee_policy_versions') IS NOT NULL AS \"Value\"").SingleAsync(ct))
            throw new ConflictException("Cần cập nhật cơ sở dữ liệu trước khi quản lý biểu phí kỹ thuật.");
    }

    private IQueryable<TechnicalFeePolicy> Views() =>
        from row in Versions
        join user in db.Users on row.CreatedByUserId equals (int?)user.Id into authors
        from author in authors.DefaultIfEmpty()
        orderby row.Id descending
        select new TechnicalFeePolicy(row.Id, row.VersionCode,
            new(row.RemovalUnitPriceVnd, row.InstallationUnitPriceVnd, row.RelocationUnitPriceVnd, row.ConfigurationUnitPriceVnd),
            row.EffectiveAt, row.CreatedAt, row.CreatedByUserId, author == null ? null : author.FullName, row.ChangeReason);

    public async Task<TechnicalFeePolicy> CurrentAsync(CancellationToken ct)
    {
        await EnsureInstalledAsync(ct);
        return await Views().FirstAsync(ct);
    }

    public async Task<IReadOnlyList<TechnicalFeePolicy>> HistoryAsync(CancellationToken ct)
    {
        await EnsureInstalledAsync(ct);
        return await Views().ToArrayAsync(ct);
    }

    public async Task<TechnicalFeePolicy> UpdateAsync(UpdateTechnicalFeePolicy request, int actor, CancellationToken ct)
    {
        var rates = request.Validate();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({AdvisoryLock})", ct);
        var current = await CurrentAsync(ct);
        if (request.ExpectedVersion != current.Id)
            throw new ConflictException("Biểu phí kỹ thuật đã được cập nhật. Hãy tải phiên bản hiện hành để đối chiếu.");
        if (rates != current.Rates)
        {
            var id = checked(current.Id + 1);
            var now = clock.GetUtcNow();
            db.Add(new TechnicalFeePolicyVersion
            {
                Id = id, VersionCode = FormattableString.Invariant($"TECH-{id}"),
                RemovalUnitPriceVnd = rates.RemovalUnitPriceVnd, InstallationUnitPriceVnd = rates.InstallationUnitPriceVnd,
                RelocationUnitPriceVnd = rates.RelocationUnitPriceVnd, ConfigurationUnitPriceVnd = rates.ConfigurationUnitPriceVnd,
                EffectiveAt = now, CreatedAt = now, CreatedByUserId = actor, ChangeReason = request.ChangeReason!.Trim()
            });
            await db.SaveChangesAsync(ct);
            current = await Views().FirstAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return current;
    }
}
