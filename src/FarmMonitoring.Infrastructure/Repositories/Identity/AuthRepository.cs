using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Domain.Constants;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class AuthRepository(AppDbContext db, TimeProvider clock) : IAuthRepository
{
    public Task<AccountAccess?> GetAccessAsync(int id, CancellationToken ct) =>
        db.Users.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new AccountAccess(x.Id, x.PasswordVersion, x.IsActive,
                x.UserRoles.Select(r => r.Role.Name).ToArray()))
            .SingleOrDefaultAsync(ct);

    public Task<User?> GetUserByEmailAsync(string normalizedEmail, CancellationToken ct) =>
        db.Users.Include(x => x.UserRoles).ThenInclude(x => x.Role)
            .SingleOrDefaultAsync(x => x.Email == normalizedEmail, ct);

    public Task<User?> GetUserByIdAsync(int id, CancellationToken ct) =>
        db.Users.AsNoTracking().Include(x => x.UserRoles).ThenInclude(x => x.Role)
            .SingleOrDefaultAsync(x => x.Id == id, ct);

    public async Task SaveLoginAsync(RefreshToken token, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockUserAsync(token.UserId, ct);
        var currentVersion = await db.Users.Where(x => x.Id == token.UserId).Select(x => x.PasswordVersion).SingleAsync(ct);
        if (currentVersion != token.PasswordVersion)
            throw new FarmMonitoring.Application.Common.AuthException("Tài khoản đã thay đổi. Vui lòng đăng nhập lại.");
        db.RefreshTokens.Add(token);
        // Also persists a password rehash on the tracked login user, if needed.
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new FarmMonitoring.Application.Common.AuthException("Tài khoản đã thay đổi. Vui lòng đăng nhập lại."); }
        await transaction.CommitAsync(ct);
    }

    public async Task<User?> RotateAsync(string oldHash, RefreshToken replacement, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var userId = await db.RefreshTokens.Where(x => x.TokenHash == oldHash).Select(x => (int?)x.UserId).SingleOrDefaultAsync(ct);
        if (userId is null) return null;
        // Password replacement locks user then tokens; use the same order before rotating.
        await LockUserAsync(userId.Value, ct);
        var old = await LockTokenAsync(oldHash, ct);
        // Lock acquisition can wait; validate against the time AFTER the wait.
        var now = clock.GetUtcNow();
        if (old is null || old.RevokedAt is not null || old.ExpiresAt <= now)
            return null;
        var user = await GetUserByIdAsync(old.UserId, ct);
        if (user is null || !user.IsActive || old.PasswordVersion != user.PasswordVersion || !user.UserRoles.Any(x => RoleNames.IsSupported(x.Role.Name)))
            return null;

        replacement.UserId = old.UserId;
        replacement.PasswordVersion = old.PasswordVersion;
        var lifetime = replacement.ExpiresAt - replacement.CreatedAt;
        replacement.CreatedAt = now;
        replacement.ExpiresAt = now.Add(lifetime);
        db.RefreshTokens.Add(replacement);
        await db.SaveChangesAsync(ct);
        old.RevokedAt = now;
        old.ReplacedByTokenId = replacement.Id;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return user;
    }

    public async Task<bool> RevokeAsync(int userId, string tokenHash, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var token = await LockTokenAsync(tokenHash, ct);
        var now = clock.GetUtcNow();
        if (token is null || token.UserId != userId || token.RevokedAt is not null || token.ExpiresAt <= now)
            return false;
        token.RevokedAt = now;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    private Task<RefreshToken?> LockTokenAsync(string hash, CancellationToken ct) =>
        // Parameterized SQL; PostgreSQL serializes competing refresh/logout operations
        // on the same token. A waiter reads the committed revocation before proceeding.
        db.RefreshTokens.FromSqlInterpolated($"SELECT * FROM refresh_tokens WHERE token_hash = {hash} FOR UPDATE")
            .SingleOrDefaultAsync(ct);

    private Task<int> LockUserAsync(int id, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM users WHERE id = {id} FOR UPDATE", ct);
}
