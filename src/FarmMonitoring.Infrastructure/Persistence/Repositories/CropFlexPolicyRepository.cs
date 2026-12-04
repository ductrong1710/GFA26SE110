using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.CropFlex;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class CropFlexPolicyRepository(AppDbContext db, TimeProvider clock) : ICropFlexPolicies
{
    private const long AdvisoryLock = 47102204;
    private IQueryable<CropFlexPolicyVersion> Versions =>
        db.Set<CropFlexPolicyVersion>().AsNoTracking().OrderByDescending(row => row.Id);

    private async Task EnsureInstalledAsync(CancellationToken ct)
    {
        if (!await db.Database.SqlQuery<bool>(
                $"SELECT to_regclass('public.crop_flex_policy_versions') IS NOT NULL AS \"Value\"").SingleAsync(ct))
            throw new ConflictException("Cần cập nhật cơ sở dữ liệu trước khi quản lý chính sách CropFlex.");
    }

    private IQueryable<CropFlexPolicy> Views() =>
        from row in Versions
        join user in db.Users on row.CreatedByUserId equals (int?)user.Id into authors
        from author in authors.DefaultIfEmpty()
        orderby row.Id descending
        select new CropFlexPolicy(row.Id, row.VersionCode,
            new(new(row.BasicPackageRateBps, row.BasicSupportRateBps, row.BasicSupportMultiplier),
                new(row.StandardPackageRateBps, row.StandardSupportRateBps, row.StandardSupportMultiplier),
                new(row.PremiumPackageRateBps, row.PremiumSupportRateBps, row.PremiumSupportMultiplier)),
            row.EffectiveAt, row.CreatedAt, row.CreatedByUserId, author == null ? null : author.FullName, row.ChangeReason);

    public async Task<CropFlexPolicy> CurrentAsync(CancellationToken ct)
    {
        await EnsureInstalledAsync(ct);
        return await Views().FirstAsync(ct);
    }

    internal async Task<CropFlexPolicy> CurrentForSubmissionAsync(CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock_shared({AdvisoryLock})", ct);
        return await CurrentAsync(ct);
    }

    public async Task<IReadOnlyList<CropFlexPolicy>> HistoryAsync(CancellationToken ct)
    {
        await EnsureInstalledAsync(ct);
        return await Views().ToArrayAsync(ct);
    }

    public async Task<CropFlexPolicy> UpdateAsync(UpdateCropFlexPolicy request, int actor, CancellationToken ct)
    {
        var packages = request.Validate();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({AdvisoryLock})", ct);
        var current = await CurrentAsync(ct);
        if (request.ExpectedVersion != current.Id)
            throw new ConflictException("Chính sách CropFlex đã được cập nhật. Hãy tải phiên bản hiện hành để đối chiếu.");
        if (packages != current.Packages)
        {
            var id = checked(current.Id + 1);
            var now = clock.GetUtcNow();
            db.Add(new CropFlexPolicyVersion
            {
                Id = id, VersionCode = FormattableString.Invariant($"CROPFLEX-{id}"),
                BasicPackageRateBps = packages.Basic.PackageRateBps,
                BasicSupportRateBps = packages.Basic.SupportRateBps,
                BasicSupportMultiplier = packages.Basic.SupportMultiplier,
                StandardPackageRateBps = packages.Standard.PackageRateBps,
                StandardSupportRateBps = packages.Standard.SupportRateBps,
                StandardSupportMultiplier = packages.Standard.SupportMultiplier,
                PremiumPackageRateBps = packages.Premium.PackageRateBps,
                PremiumSupportRateBps = packages.Premium.SupportRateBps,
                PremiumSupportMultiplier = packages.Premium.SupportMultiplier,
                EffectiveAt = now, CreatedAt = now, CreatedByUserId = actor, ChangeReason = request.ChangeReason!.Trim()
            });
            await db.SaveChangesAsync(ct);
            current = await Views().FirstAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return current;
    }
}
