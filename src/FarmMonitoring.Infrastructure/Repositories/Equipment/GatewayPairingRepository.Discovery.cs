using System.Security.Cryptography;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class GatewayPairingRepository
{
    private DbSet<PiDiscovery> Discoveries => db.Set<PiDiscovery>();

    private async Task<PiDiscovery?> LockDiscoveryAsync(string fingerprint, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(7103, hashtext({fingerprint}))", ct);
        return await Discoveries.Include(x => x.Pairing).SingleOrDefaultAsync(x => x.Fingerprint == fingerprint, ct);
    }

    public async Task<PiChallenge> ChallengeAsync(string fingerprint, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockDiscoveryAsync(fingerprint, ct);
        var now = clock.GetUtcNow();
        if (row == null)
        {
            // Bound unauthenticated storage, including across API instances.
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7104, 1)", ct);
            await Discoveries.Where(x => x.ChallengeUntil < now.AddMinutes(-5) &&
                (x.Pairing == null || x.Pairing.CredentialId == null && x.Pairing.ExpiresAt < now))
                .ExecuteDeleteAsync(ct);
            if (await Discoveries.CountAsync(x => x.Pairing == null || x.Pairing.CredentialId == null, ct) >= 512)
                throw new ConflictException("Danh sách Pi chờ đã đầy. Vui lòng thử lại sau.");
            row = new PiDiscovery { Fingerprint = fingerprint };
            Discoveries.Add(row);
        }
        if (row.Pairing?.CredentialId != null) throw AccessDeniedException.OutsideScope();
        // A duplicate hello cannot invalidate an outstanding signature.
        if (row.Challenge == null || row.ChallengeUntil <= now)
        {
            row.Challenge = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            row.ChallengeUntil = now.AddSeconds(45);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return new(row.Challenge);
    }

    private static bool Assigned(PiDiscovery row, DateTimeOffset now) =>
        row.Pairing is { } p && (p.CredentialId != null || p.ClosedAt == null && p.ExpiresAt > now);

    public async Task<PiInstruction> AnnounceAsync(string fingerprint, PiAnnouncement input, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockDiscoveryAsync(fingerprint, ct);
        var now = clock.GetUtcNow();
        if (row == null || row.ChallengeUntil <= now || row.Challenge != input.Challenge ||
            row.BoardSerial != null && (row.BoardSerial != input.BoardSerial || row.ProofHash != input.ProofHash) ||
            row.Pairing?.CredentialId != null)
            throw AccessDeniedException.OutsideScope();
        row.Challenge = null;
        row.BoardSerial = input.BoardSerial;
        row.ProofHash = input.ProofHash;
        row.Model = input.Model;
        row.SeenAt = now;
        row.CanBlink = input.CanBlink;
        PiInstruction next = new("WAITING");
        if (Assigned(row, now))
        {
            var pairing = row.Pairing!;
            next = new("APPROVED", PairingId: pairing.Id, GatewayId: pairing.GatewayId, GatewayCode: pairing.GatewayCode);
        }
        else if (row.VerifyUntil > now && row.Pattern != null && row.CanBlink)
        {
            row.Shown = input.Shown == row.VerificationId;
            next = new("IDENTIFY", row.VerificationId, row.Pattern);
        }
        else ClearVerification(row);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return next;
    }

    public async Task<PiCandidate[]> DiscoveriesAsync(int actor, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var live = await Discoveries.AsNoTracking().Where(x => x.SeenAt > now.AddSeconds(-60) &&
            (x.Pairing == null || x.Pairing.CredentialId == null && (x.Pairing.ClosedAt != null || x.Pairing.ExpiresAt <= now)) &&
            !Requests.Any(r => r.BoardSerial == x.BoardSerial && r.ClosedAt == null && r.ExpiresAt > now))
            .OrderBy(x => x.BoardSerial).ThenBy(x => x.Fingerprint)
            .Select(x => new
            {
                Board = x,
                BoundGatewayId = Requests.Where(r => r.BoardSerial == x.BoardSerial && r.CredentialId != null)
                    .OrderByDescending(r => r.CredentialId).Select(r => (int?)r.GatewayId).FirstOrDefault()
            }).ToListAsync(ct);
        return live.Select(item =>
        {
            var x = item.Board;
            var verifying = x.VerifiedBy == actor && x.VerifyUntil > now;
            return new PiCandidate(x.Fingerprint, x.BoardSerial!, x.Model!, x.SeenAt!.Value, x.CanBlink,
                verifying ? x.VerificationId : null, verifying ? x.TargetId : null,
                verifying && x.Shown, verifying ? x.VerifyUntil : null,
                verifying && x.PreviousCredentialId != null, item.BoundGatewayId);
        }).ToArray();
    }

    private static void ClearVerification(PiDiscovery row)
    {
        row.Pattern = null;
        row.Shown = false;
        row.VerifyUntil = null;
        row.VerificationId = null;
        row.VerifiedBy = row.TargetId = null;
        row.PreviousCredentialId = null;
        row.PreviousCredentialActive = null;
    }

    private async Task<PiDiscovery> LiveAsync(string fingerprint, CancellationToken ct)
    {
        var row = await LockDiscoveryAsync(fingerprint, ct);
        var now = clock.GetUtcNow();
        if (row == null || !row.CanBlink || row.SeenAt == null || row.SeenAt <= now.AddSeconds(-60) || Assigned(row, now))
            throw new ConflictException("Pi đã ngắt kết nối, đã ghép nối hoặc không có đèn nhận diện.");
        return row;
    }

    public async Task IdentifyAsync(int gatewayId, string fingerprint, PiIdentification device, int actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var gateway = await LockAsync(gatewayId, ct);
        var previous = await RequireEligibleAsync(gateway, device.GatewayCode, device.SerialNumber, ct, device.RePair);
        await EnsureSlotAsync(gatewayId, ct);
        var row = await LiveAsync(fingerprint, ct);
        if (row.VerifyUntil > clock.GetUtcNow() && row.VerifiedBy != actor)
            throw new ConflictException("Một quản trị viên khác đang nhận diện Pi này.");
        await RequireBoardAsync(gatewayId, device.SerialNumber, row.BoardSerial!, Guid.Empty, clock.GetUtcNow(), ct);
        row.PreviousCredentialId = previous?.Id;
        row.PreviousCredentialActive = previous?.IsActive;
        row.Pattern = string.Concat(Enumerable.Range(0, 4).Select(_ => RandomNumberGenerator.GetInt32(1, 5)));
        row.VerificationId = Guid.NewGuid();
        row.VerifiedBy = actor;
        row.TargetId = gatewayId;
        row.Shown = false;
        row.VerifyUntil = clock.GetUtcNow().AddMinutes(2);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task ConfirmAsync(int gatewayId, string fingerprint, PiConfirmation input, int actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var gateway = await LockAsync(gatewayId, ct);
        var previous = await RequireEligibleAsync(gateway, input.GatewayCode, input.SerialNumber, ct, input.RePair);
        await EnsureSlotAsync(gatewayId, ct);
        var row = await LiveAsync(fingerprint, ct);
        var now = clock.GetUtcNow();
        if (!row.Shown || row.VerifiedBy != actor || row.TargetId != gatewayId || row.BoardSerial != input.BoardSerial ||
            row.VerificationId != input.VerificationId || row.VerifyUntil == null || row.VerifyUntil <= now || row.Pattern == null)
            throw new ConflictException("Yêu cầu nhận diện không còn hợp lệ. Hãy kiểm tra lại Pi và số sê-ri.");
        RequireUnchanged(previous, row.PreviousCredentialId, row.PreviousCredentialActive);
        var valid = row.Pattern == input.Pattern;
        ClearVerification(row);
        if (!valid)
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            throw new ConflictException("Sai số lần nháy. Hãy bấm Nhận diện để thử lại.");
        }
        var request = new GatewayPairing
        {
            Id = Guid.NewGuid(), GatewayId = gatewayId, GatewayCode = gateway.Code, SerialNumber = input.SerialNumber,
            PreviousCredentialId = previous?.Id, PreviousCredentialActive = previous?.IsActive,
            CreatedAt = now, CreatedBy = actor, BoardSerial = row.BoardSerial, ProofHash = row.ProofHash, SeenAt = row.SeenAt
        };
        await ApproveAsync(request, actor, now, ct);
        Requests.Add(request);
        row.Pairing = request;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
