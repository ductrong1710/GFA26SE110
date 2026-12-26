using System.Net.Mail;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Domain.Constants;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ElectronicRentalRepository
{
    public sealed record TenantInput(string Name, string IdentityNumber, string Phone, string Email, string Address);
    public sealed record TenantProfile(TenantInput Details, string Status, int Revision, string? Reason = null,
        int? ReviewedBy = null, DateTimeOffset? ReviewedAt = null);
    public sealed record TenantReview(int Revision, bool Approve, string? Reason);
    public sealed record DocumentRevocation(int Version, string Reason);
    public sealed record DocumentHistory(int Version, DateTimeOffset PublishedAt, DateTimeOffset? AcceptedAt,
        DateTimeOffset? RevokedAt, int? RevokedById, string? Reason);

    private static TenantProfile? Profile(ElectronicRental rental) => ReadProfile(rental.TenantProfileJson);

    private static TenantProfile? ReadProfile(string? json) => json is null
        ? null : JsonSerializer.Deserialize<TenantProfile>(json, ElectronicRentalFlow.Json);

    public async Task<DocumentHistory[]> DocumentHistoryAsync(int user, int id, CancellationToken ct)
    {
        var actor = await ActorAsync(user, ct);
        if (!actor.Admin) throw AccessDeniedException.OutsideScope();
        var history = await Scope(actor).AsNoTracking().Where(x => x.Id == id)
            .Select(x => x.Documents.OrderByDescending(row => row.Version).Select(row =>
                new DocumentHistory(row.Version, row.PublishedAt, row.AcceptedAt, row.RevokedAt, row.RevokedById, row.RevocationReason))
                .ToArray()).SingleOrDefaultAsync(ct);
        return history ?? throw new NotFoundException("Không tìm thấy hợp đồng.");
    }

    public async Task<TenantProfile?> TenantAsync(int user, int id, CancellationToken ct)
    {
        var actor = await ActorAsync(user, ct);
        var rental = await Scope(actor).AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { HasRequest = x.Request != null, x.TenantProfileJson, x.Proposal.ConsultationId })
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy hợp đồng.");
        if (!rental.HasRequest) return null;
        if (ReadProfile(rental.TenantProfileJson) is { } profile)
        {
            if (profile.Status != "APPROVED") return profile;
            var identity = profile.Details.IdentityNumber;
            return profile with { Reason = null, Details = profile.Details with
            {
                IdentityNumber = identity.Length == 12 ? "••••••••" + identity[^4..] : ""
            } };
        }
        var contact = await db.Consultations.Where(row => row.Id == rental.ConsultationId)
            .Select(row => new { row.CustomerName, row.Phone, row.Email }).SingleAsync(ct);
        return new(new(contact.CustomerName ?? "", "", contact.Phone ?? "", contact.Email ?? "", ""), "DRAFT", 0);
    }

    public async Task SaveTenantAsync(int user, int id, TenantInput input, CancellationToken ct)
    {
        var actor = await ActorAsync(user, ct);
        if (actor.Admin) throw AccessDeniedException.OutsideScope();
        var details = new TenantInput(input.Name.Trim(), input.IdentityNumber.Trim(), input.Phone.Trim(),
            input.Email.Trim(), input.Address.Trim());
        if (details.Name.Length is < 2 or > 150 || details.IdentityNumber.Length != 12 ||
            !details.IdentityNumber.All(char.IsAsciiDigit) || details.Phone.Length is < 9 or > 16 ||
            !details.Phone.TrimStart('+').All(char.IsAsciiDigit) || details.Address.Length is < 5 or > 500 ||
            details.Email.Length > 255 || !MailAddress.TryCreate(details.Email, out var email) ||
            !string.Equals(email.Address, details.Email, StringComparison.OrdinalIgnoreCase))
            throw new ValidationException("Kiểm tra họ tên, CCCD 12 số, điện thoại, email và địa chỉ liên hệ.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var rental = await AccessAsync(actor, id, true, ct);
        var profile = Profile(rental);
        if (Latest(rental) is not null || rental.RequestId is null || profile?.Status is "PENDING" or "APPROVED")
            throw new ConflictException("Thông tin bên thuê hiện không thể chỉnh sửa.");
        rental.TenantProfileJson = JsonSerializer.Serialize(new TenantProfile(details, "PENDING", (profile?.Revision ?? 0) + 1), ElectronicRentalFlow.Json);
        foreach (var admin in await WorkflowNotifications.RecipientsForRoleAsync(db, RoleNames.FarmAdministrator, ct))
            await WorkflowNotifications.AddForUserAsync(db, admin, "Chờ kiểm tra thông tin bên thuê", $"Hồ sơ HĐ-{id} đã gửi thông tin.", clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task ReviewTenantAsync(int user, int id, TenantReview input, CancellationToken ct)
    {
        var actor = await ActorAsync(user, ct);
        if (!actor.Admin) throw AccessDeniedException.OutsideScope();
        var reason = input.Reason?.Trim();
        if (reason?.Length > 1000 || !input.Approve && string.IsNullOrEmpty(reason))
            throw new ValidationException("Nhập lý do chỉnh sửa, tối đa 1.000 ký tự.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var rental = await AccessAsync(actor, id, true, ct);
        var profile = Profile(rental);
        if (profile is not { Status: "PENDING" } || profile.Revision != input.Revision || Latest(rental) is not null)
            throw new ConflictException("Thông tin bên thuê đã thay đổi.");
        var now = clock.GetUtcNow();
        rental.TenantProfileJson = JsonSerializer.Serialize(profile with
        {
            Status = input.Approve ? "APPROVED" : "RETURNED", Reason = reason, ReviewedAt = now, ReviewedBy = user
        }, ElectronicRentalFlow.Json);
        if (!input.Approve)
            await NotifyTenantAsync(rental, "Cần chỉnh sửa thông tin bên thuê", now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task RevokeAsync(int user, int id, DocumentRevocation input, CancellationToken ct)
    {
        var actor = await ActorAsync(user, ct);
        if (!actor.Admin) throw AccessDeniedException.OutsideScope();
        var reason = input.Reason.Trim();
        if (reason.Length is < 1 or > 1000) throw new ValidationException("Nhập lý do thu hồi, tối đa 1.000 ký tự.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var rental = await AccessAsync(actor, id, true, ct);
        if (Latest(rental) is not { AcceptedAt: null } document || document.Version != input.Version)
            throw new ConflictException("Chỉ thu hồi được phiên bản hiện hành chưa ký.");
        document.RevokedAt = clock.GetUtcNow();
        document.RevokedById = user;
        document.RevocationReason = reason;
        if (Profile(rental) is { } profile)
            rental.TenantProfileJson = JsonSerializer.Serialize(profile with
            {
                Status = "RETURNED", Reason = reason, ReviewedAt = document.RevokedAt, ReviewedBy = user
            }, ElectronicRentalFlow.Json);
        await NotifyTenantAsync(rental, "Hợp đồng đang được cập nhật", document.RevokedAt.Value, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private Task NotifyTenantAsync(ElectronicRental rental, string subject, DateTimeOffset now, CancellationToken ct) =>
        WorkflowNotifications.AddForUserAsync(db, rental.Request!.OwnerId, subject,
            $"Mở hồ sơ HĐ-{rental.Id} tại /app/rental-contracts/electronic/{rental.Id}.", now, ct);
}
