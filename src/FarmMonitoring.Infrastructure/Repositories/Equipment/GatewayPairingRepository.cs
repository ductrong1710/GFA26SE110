using System.Security.Cryptography;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static FarmMonitoring.Application.Features.Equipment.GatewayPairingService;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class GatewayPairingRepository(AppDbContext db, TimeProvider clock) : IGatewayPairingRepository
{
    private DbSet<GatewayPairing> Requests => db.Set<GatewayPairing>();

    public Task<PairingStatus[]> ListAsync(DateTimeOffset now, CancellationToken ct) =>
        Requests.AsNoTracking().Where(x => x.ClosedAt == null && x.ExpiresAt > now)
            .OrderByDescending(x => x.SeenAt).ThenBy(x => x.Id)
            .Select(x => new PairingStatus(x.Id, x.GatewayId, x.GatewayCode, x.SerialNumber,
                x.ApprovedAt != null ? "APPROVED" : x.SeenAt == null ? "PREPARED" :
                x.SeenAt < now.AddSeconds(-60) ? "OFFLINE" : "PENDING", x.BoardSerial, x.SeenAt, x.ExpiresAt, x.PreviousCredentialId != null))
            .ToArrayAsync(ct);

    // Serialize with the existing manual issue, rotation and revocation operations.
    private async Task<Gateway> LockAsync(int id, CancellationToken ct) =>
        await db.Gateways.FromSqlInterpolated($"SELECT * FROM gateways WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(ct) ?? throw AccessDeniedException.OutsideScope();

    private async Task<GatewayCredential?> RequireEligibleAsync(Gateway gateway, string code, string serial,
        CancellationToken ct, bool rePair = false)
    {
        if (!gateway.IsActive || gateway.GatewayType != GatewayTypes.Uav || gateway.Code != code ||
            string.IsNullOrWhiteSpace(serial) || gateway.SerialNumber != serial ||
            !await db.Set<InventoryDevice>().AnyAsync(d => d.DeviceCode == serial &&
                (d.Status == InventoryDeviceStatus.Available || d.Status == InventoryDeviceStatus.Issued) &&
                db.Set<InventoryDeviceType>().Any(p => p.Id == d.ProductId && p.Active &&
                    p.DeploymentRole == GatewayTypes.Uav), ct) ||
            await db.Gateways.AnyAsync(g => g.Id != gateway.Id && g.SerialNumber != null &&
                g.SerialNumber.Trim().ToUpper() == serial.Trim().ToUpper(), ct))
            throw new ConflictException("Cần chọn đúng bộ thu Raspberry Pi đang hoạt động và có số sê-ri hợp lệ trong kho.");
        var previous = await db.GatewayCredentials.Where(k => k.GatewayId == gateway.Id)
            .OrderByDescending(k => k.IsActive).ThenByDescending(k => k.Id).FirstOrDefaultAsync(ct);
        if (rePair != (previous != null))
            throw new ConflictException(rePair ? "Bộ thu chưa có khóa. Hãy ghép nối lần đầu." :
                "Bộ thu đã từng được cấp khóa. Hãy dùng Ghép nối lại Raspberry Pi.");
        return previous;
    }

    private static void RequireUnchanged(GatewayCredential? current, int? expectedId, bool? expectedActive)
    {
        if (current?.Id != expectedId || current?.IsActive != expectedActive)
            throw new ConflictException("Khóa đã thay đổi. Hãy hủy phiên cũ và nhận diện lại Pi.");
    }

    public async Task CreateAsync(GatewayPairingDraft draft, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var gateway = await LockAsync(draft.GatewayId, ct);
        await RequireEligibleAsync(gateway, draft.GatewayCode, draft.SerialNumber, ct);
        await EnsureSlotAsync(gateway.Id, ct);
        Requests.Add(new GatewayPairing
        {
            Id = draft.Id, CreatedAt = draft.CreatedAt, CreatedBy = draft.Actor, ExpiresAt = draft.ExpiresAt,
            GatewayId = gateway.Id, GatewayCode = gateway.Code, SerialNumber = draft.SerialNumber,
            InvitationHash = draft.TicketHash
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static void Close(GatewayPairing row, DateTimeOffset now, int? actor)
    {
        row.ClosedAt = now;
        row.ClosedBy = actor;
        row.ProofHash = row.InvitationHash = null;
        row.DeliverySalt = null;
    }

    public async Task ReviewAsync(int gatewayId, Guid id, int actor, PairingApproval? approval, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var gateway = await LockAsync(gatewayId, ct);
        var row = await Requests.SingleOrDefaultAsync(x => x.Id == id && x.GatewayId == gatewayId, ct)
            ?? throw AccessDeniedException.OutsideScope();
        var now = clock.GetUtcNow();
        if (row.ClosedAt != null || row.ExpiresAt <= now)
            throw new ConflictException("Phiên ghép nối đã đóng hoặc hết hạn. Hãy tải lại.");
        if (approval == null) Close(row, now, actor);
        else
        {
            if (row.ApprovedAt != null || row.SeenAt == null || row.SeenAt < now.AddSeconds(-60) ||
                row.BoardSerial != approval.BoardSerial || row.SerialNumber != approval.SerialNumber ||
                row.GatewayCode != approval.GatewayCode)
                throw new ConflictException("Pi đã mất kết nối hoặc thông tin thay đổi. Kiểm tra lại thiết bị.");
            await RequireEligibleAsync(gateway, row.GatewayCode, row.SerialNumber, ct);
            await ApproveAsync(row, actor, now, ct);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<PairingDelivery> PollAsync(Guid id, PairingPoll poll, CancellationToken ct)
    {
        var gatewayId = await Requests.Where(x => x.Id == id).Select(x => (int?)x.GatewayId).SingleOrDefaultAsync(ct)
            ?? throw AccessDeniedException.OutsideScope();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var gateway = await LockAsync(gatewayId, ct);
        var row = await Requests.SingleAsync(x => x.Id == id, ct);
        var now = clock.GetUtcNow();
        if (row.ClosedAt != null)
        {
            // A lost ACK is recoverable only by presenting the exact, still active key.
            if (row.CredentialId != null && poll.ReceivedKey != null && gateway.IsActive &&
                row.BoardSerial == poll.BoardSerial && gateway.Code == row.GatewayCode &&
                gateway.SerialNumber == row.SerialNumber &&
                await db.GatewayCredentials.AnyAsync(k => k.Id == row.CredentialId && k.GatewayId == gateway.Id &&
                    k.IsActive && k.RevokedAt == null && k.KeyHash == Hash(poll.ReceivedKey), ct))
                return new("PAIRED", gateway.Id, gateway.Code);
            throw AccessDeniedException.OutsideScope();
        }
        if (row.ExpiresAt <= now) throw AccessDeniedException.OutsideScope();
        if (row.ProofHash == null)
        {
            if (poll.Ticket == null || row.InvitationHash == null || !Matches(row.InvitationHash, Hash(poll.Ticket)))
                throw AccessDeniedException.OutsideScope();
            row.InvitationHash = null;
            row.ProofHash = Hash(poll.Proof);
            row.BoardSerial = poll.BoardSerial;
        }
        else if (row.BoardSerial != poll.BoardSerial || !Matches(row.ProofHash, Hash(poll.Proof)))
            throw AccessDeniedException.OutsideScope();

        row.SeenAt = now;
        PairingDelivery response;
        if (row.ApprovedAt == null)
        {
            if (poll.ReceivedKey != null) throw AccessDeniedException.OutsideScope();
            response = new("PENDING", gateway.Id, row.GatewayCode);
        }
        else
        {
            var previous = await RequireEligibleAsync(gateway, row.GatewayCode, row.SerialNumber, ct,
                rePair: row.PreviousCredentialId != null);
            RequireUnchanged(previous, row.PreviousCredentialId, row.PreviousCredentialActive);
            var key = DeliveryKey(row, poll.Proof);
            if (poll.ReceivedKey == null) response = new("DELIVER", gateway.Id, row.GatewayCode, key);
            else
            {
                if (!Matches(key, poll.ReceivedKey)) throw AccessDeniedException.OutsideScope();
                var credential = new GatewayCredential { GatewayId = gateway.Id, KeyHash = Hash(key),
                    KeyPrefix = key[..8], CreatedAt = now, CreatedByUserId = row.ApprovedBy };
                // No handover on DELIVER. Rotate only after the Pi has persisted and echoed this key.
                if (previous is { IsActive: true })
                    await GatewayCredentialRepository.RetireAsync(db, previous, now, ct);
                db.GatewayCredentials.Add(credential);
                await db.SaveChangesAsync(ct);
                row.CredentialId = credential.Id;
                Close(row, now, null);
                response = new("PAIRED", gateway.Id, row.GatewayCode);
            }
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return response;
    }

    private async Task EnsureSlotAsync(int gatewayId, CancellationToken ct)
    {
        var previous = await Requests.SingleOrDefaultAsync(x => x.GatewayId == gatewayId && x.ClosedAt == null, ct);
        if (previous != null)
        {
            if (previous.ExpiresAt > clock.GetUtcNow())
                throw new ConflictException("Đã có phiên ghép nối. Hãy tải lại hoặc hủy phiên trước khi tạo tệp khác.");
            Close(previous, clock.GetUtcNow(), null);
            await db.SaveChangesAsync(ct);
        }
    }

    private async Task RequireBoardAsync(int gatewayId, string serial, string board, Guid requestId,
        DateTimeOffset now, CancellationToken ct)
    {
        // Older manually issued credentials have no pairing record. Once bound, both sides must match.
        if (await Requests.AnyAsync(x => x.Id != requestId &&
            (x.CredentialId != null &&
                (x.BoardSerial == board && x.GatewayId != gatewayId ||
                 x.GatewayId == gatewayId && (x.BoardSerial != board || x.SerialNumber != serial)) ||
             x.BoardSerial == board && x.ApprovedAt != null && x.ClosedAt == null && x.ExpiresAt > now), ct))
            throw new ConflictException("Bo mạch không khớp lịch sử ghép nối hoặc đang nhận khóa. Hãy kiểm tra lại bộ thu.");
    }

    private async Task ApproveAsync(GatewayPairing row, int actor, DateTimeOffset now, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(7102, hashtext({row.BoardSerial}))", ct);
        await RequireBoardAsync(row.GatewayId, row.SerialNumber, row.BoardSerial!, row.Id, now, ct);
        row.ApprovedAt = now;
        row.ApprovedBy = actor;
        row.DeliverySalt = RandomNumberGenerator.GetBytes(32);
        row.ExpiresAt = now.AddMinutes(5);
    }
}
