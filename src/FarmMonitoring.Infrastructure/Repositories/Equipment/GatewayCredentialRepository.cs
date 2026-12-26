using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class GatewayCredentialRepository(AppDbContext db) : IGatewayCredentialRepository
{
    public async Task<GatewayCredentialStatus> GetStatusAsync(int gatewayId, CancellationToken ct)
    {
        var gateway = await db.Gateways.AsNoTracking().SingleOrDefaultAsync(x => x.Id == gatewayId, ct)
            ?? throw new NotFoundException("Không tìm thấy bộ thu.");
        // Project metadata only: the hash never leaves persistence through this query.
        return await db.GatewayCredentials.AsNoTracking().Where(x => x.GatewayId == gatewayId)
            .OrderByDescending(x => x.IsActive).ThenByDescending(x => x.Id)
            .Select(x => new GatewayCredentialStatus(gatewayId, gateway.Code, true,
                gateway.IsActive && x.IsActive && x.RevokedAt == null, x.CreatedAt, x.LastUsedAt, x.RevokedAt, x.KeyPrefix,
                gateway.IsActive && x.IsActive && x.RevokedAt == null
                    ? db.Set<GatewayPairing>().Where(p => p.GatewayId == gatewayId && p.CredentialId == x.Id &&
                        p.GatewayCode == gateway.Code && p.SerialNumber == gateway.SerialNumber)
                        .Max(p => p.ClosedAt)
                    : null))
            .FirstOrDefaultAsync(ct) ?? new(gatewayId, gateway.Code, false, false, null, null, null, null);
    }

    public async Task<string> IssueAsync(int gatewayId, GatewayCredential credential, bool rotate, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var gateway = await LockGatewayAsync(gatewayId, ct);
        if (!gateway.IsActive) throw new BusinessRuleException("Bộ thu phải đang hoạt động để được cấp thông tin xác thực.");
        var active = await db.GatewayCredentials.SingleOrDefaultAsync(x => x.GatewayId == gatewayId && x.IsActive, ct);
        if (rotate && active is null) throw new ConflictException("Chưa có khóa đang hoạt động để thay. Hãy tạo khóa trước.");
        if (!rotate && active is not null) throw new ConflictException("Bộ thu đã có khóa đang hoạt động. Vui lòng dùng chức năng thay khóa.");
        if (active is not null) await RetireAsync(db, active, credential.CreatedAt, ct);
        db.GatewayCredentials.Add(credential);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return gateway.Code;
    }

    // Both callers hold the gateway row lock and insert the replacement in the same transaction.
    internal static async Task RetireAsync(AppDbContext context, GatewayCredential active, DateTimeOffset now,
        CancellationToken ct)
    {
        active.IsActive = false;
        active.RevokedAt = now;
        await context.OfflineCollectionGrants.Where(x => x.GatewayId == active.GatewayId && x.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.RevokedAt, now), ct);
        // Free the partial unique index before inserting the new key.
        await context.SaveChangesAsync(ct);
    }

    public async Task RevokeAsync(int gatewayId, DateTimeOffset revokedAt, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockGatewayAsync(gatewayId, ct);
        await db.GatewayCredentials.Where(x => x.GatewayId == gatewayId && x.IsActive)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.IsActive, false).SetProperty(x => x.RevokedAt, revokedAt), ct);
        await db.OfflineCollectionGrants.Where(x => x.GatewayId == gatewayId && x.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.RevokedAt, revokedAt), ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<Gateway> LockGatewayAsync(int id, CancellationToken ct) =>
        await db.Gateways.FromSqlInterpolated($"SELECT * FROM gateways WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy bộ thu.");
}
