using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class RentalDepositPolicyRepository(AppDbContext db, TimeProvider clock) : IRentalDepositPolicies
{
    private const long AdvisoryLock = 47102205;

    private IQueryable<RentalDepositPolicy> Views() =>
        from version in db.Set<RentalDepositPolicyVersion>().AsNoTracking()
        join user in db.Users on version.CreatedByUserId equals (int?)user.Id into authors
        from author in authors.DefaultIfEmpty()
        orderby version.Id descending
        select new RentalDepositPolicy(version.Id, version.RateBps, version.EffectiveAt,
            author == null ? null : author.FullName, version.ChangeReason);

    public async Task<IReadOnlyList<RentalDepositPolicy>> HistoryAsync(CancellationToken ct) => await Views().ToArrayAsync(ct);

    public Task<RentalDepositPolicy> CurrentAsync(CancellationToken ct) => Views().FirstAsync(ct);

    internal static async Task<RentalDepositPolicyVersion> LockCurrentAsync(AppDbContext db, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock_shared({AdvisoryLock})", ct);
        return await db.Set<RentalDepositPolicyVersion>().AsNoTracking().OrderByDescending(policy => policy.Id).FirstAsync(ct);
    }

    internal static Task LockForUpdateAsync(AppDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({AdvisoryLock})", ct);

    internal static string ValidateChange(UpdateRentalDepositPolicy request)
    {
        var reason = request.ChangeReason?.Trim();
        if (request.ExpectedVersion <= 0 || request.RateBps is < 1 or > 10000 || string.IsNullOrEmpty(reason) || reason.Length > 500)
            throw new ValidationException("Nhập tỷ lệ đặt cọc từ 0,01% đến 100% và lý do thay đổi tối đa 500 ký tự.");

        return reason;
    }

    internal static RentalDepositPolicyVersion NextVersion(UpdateRentalDepositPolicy request, string reason,
        int actor, DateTimeOffset now) => new()
    {
        Id = checked(request.ExpectedVersion + 1), RateBps = request.RateBps,
        EffectiveAt = now, CreatedByUserId = actor, ChangeReason = reason
    };

    public async Task<RentalDepositPolicy> UpdateAsync(UpdateRentalDepositPolicy request, int actor, CancellationToken ct)
    {
        var reason = ValidateChange(request);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockForUpdateAsync(db, ct);
        var current = await CurrentAsync(ct);
        if (current.Id != request.ExpectedVersion)
            throw new ConflictException("Chính sách đặt cọc đã thay đổi. Hãy tải lại phiên bản hiện hành.");
        if (current.RateBps != request.RateBps)
        {
            db.Add(NextVersion(request, reason, actor, clock.GetUtcNow()));
            await db.SaveChangesAsync(ct);
            current = await CurrentAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return current;
    }
}
