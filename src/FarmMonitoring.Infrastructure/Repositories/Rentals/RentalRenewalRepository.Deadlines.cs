using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class RentalRenewalRepository
{
    public async Task ProcessDeadlinesAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var due = await OpenRequests(db).AsNoTracking().Where(x => x.Status != RentalRenewalStatus.PaymentException &&
            (x.DeadlineAt <= now || x.Status == RentalRenewalStatus.PaymentReconciliation || x.CancellationRequestedAt != null ||
                db.Set<PayOsTransaction>().Any(p => p.RentalRenewalId == x.Id && p.ExpiresAt <= now)) &&
            !db.Set<PayOsTransaction>().Any(p => p.RentalRenewalId == x.Id && p.VerifiedAt > now.AddMinutes(-5)))
            .OrderBy(x => x.DeadlineAt).ThenBy(x => x.Id).Take(100)
            .Select(x => new { x.ElectronicRentalId, x.Id }).ToArrayAsync(ct);
        foreach (var item in due)
        {
            if (await Payments(db, item.Id).AnyAsync(ct))
            {
                await ProcessPaymentAsync(item.ElectronicRentalId, item.Id, ct);
                continue;
            }
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var row = await LockRequestAsync(item.ElectronicRentalId, item.Id, ct);
            if (Open.Contains(row.Status) && row.DeadlineAt <= now && !await Payments(db, row.Id).AnyAsync(ct))
                await CloseUnpaidAsync(row, now, ct);
            await tx.CommitAsync(ct);
        }
        await SendRemindersAsync(now, ct);
    }

    private async Task SendRemindersAsync(DateTimeOffset now, CancellationToken ct)
    {
        var admins = await WorkflowNotifications.RecipientsForRoleAsync(db, RoleNames.FarmAdministrator, ct);
        var due = await db.Set<ElectronicRentalZone>().AsNoTracking()
            .Where(x => x.EndsAt > now && x.EndsAt <= now.AddDays(7) && x.Rental.ActivatedAt != null &&
                x.Rental.CancellationJson == null && x.Rental.RentalContract!.Status == RentalStatus.ACTIVE &&
                db.Zones.Any(z => z.Id == x.ZoneId && z.Farm.IsActive) &&
                (db.UserFarms.Any(m => m.UserId == x.Rental.RentalContract.OwnerId &&
                    m.FarmId == x.Rental.RentalContract.FarmId && m.User.IsActive &&
                    m.User.UserRoles.Any(r => r.Role.Name == RoleNames.FarmOwner)) &&
                 !db.Set<RentalRenewalReminder>().Any(r => r.RentalZoneId == x.Id && r.EndsAt == x.EndsAt &&
                        r.RecipientId == x.Rental.RentalContract.OwnerId) ||
                 db.Set<RentalRenewalReminder>().Count(r => r.RentalZoneId == x.Id && r.EndsAt == x.EndsAt &&
                        admins.Contains(r.RecipientId)) < admins.Length))
            .OrderBy(x => x.EndsAt).ThenBy(x => x.Id).Take(100)
            .Select(x => new { x.Id, x.ZoneId, x.ElectronicRentalId, x.EndsAt }).ToArrayAsync(ct);
        foreach (var item in due)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await LockAsync(db, item.ElectronicRentalId, item.ZoneId, ct);
            var term = await db.Set<ElectronicRentalZone>().AsNoTracking().Where(x => x.Id == item.Id &&
                x.EndsAt == item.EndsAt && x.EndsAt > now && x.Rental.CancellationJson == null &&
                x.Rental.RentalContract!.Status == RentalStatus.ACTIVE)
                .Select(x => new { x.EndsAt, x.Rental.RentalContract!.OwnerId,
                    Owner = db.Users.Where(u => u.Id == x.Rental.RentalContract.OwnerId).Select(u => u.FullName).FirstOrDefault(),
                    x.Rental.RentalContract.FarmId }).SingleOrDefaultAsync(ct);
            if (term is null) continue;
            var location = await db.Zones.Where(x => x.Id == item.ZoneId)
                .Select(x => new { x.Name, Farm = x.Farm.Name, x.Farm.IsActive }).SingleAsync(ct);
            if (!location.IsActive) continue;
            var sent = await db.Set<RentalRenewalReminder>().Where(x => x.RentalZoneId == item.Id && x.EndsAt == term.EndsAt)
                .Select(x => x.RecipientId).ToArrayAsync(ct);
            var activeOwner = await db.Users.AnyAsync(x => x.Id == term.OwnerId && x.IsActive, ct) &&
                await FarmAccessQuery.AssignedFarmIds(db, term.OwnerId).ContainsAsync(term.FarmId, ct);
            var state = await OpenRequests(db).Where(x => x.RentalZoneId == item.Id)
                .OrderByDescending(x => x.Id).Select(x => (RentalRenewalStatus?)x.Status).FirstOrDefaultAsync(ct);
            var status = state switch
            {
                RentalRenewalStatus.PendingAdminApproval => "Đang chờ duyệt",
                RentalRenewalStatus.PendingOwnerConfirmation => "Chờ chủ thuê xác nhận",
                RentalRenewalStatus.PendingPayment => "Chờ thanh toán",
                RentalRenewalStatus.PaymentReconciliation => "Chờ đối soát",
                RentalRenewalStatus.PaymentException => "Cần xử lý thanh toán",
                _ => "Chưa yêu cầu gia hạn kỳ này"
            };
            var message = $"{location.Farm} · {location.Name} · hết hạn {VietnamTime(term.EndsAt)} · còn {Math.Ceiling((term.EndsAt - now).TotalDays)} ngày. {status}.";
            var path = $"/app/rental-contracts/electronic/{item.ElectronicRentalId}?renewZone={item.ZoneId}";
            foreach (var user in admins.Concat(activeOwner ? [term.OwnerId] : Array.Empty<int>()).Distinct().Except(sent))
            {
                db.Add(new RentalRenewalReminder { RentalZoneId = item.Id, EndsAt = term.EndsAt, RecipientId = user });
                var owner = user == term.OwnerId;
                var content = owner ? message : $"{message} Chủ thuê {term.Owner}.";
                await WorkflowNotifications.AddWebForUserAsync(db, user, owner ? "Zone sắp hết hạn · Gia hạn ngay" : "Zone sắp hết hạn",
                    content, now, ct, path);
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
    }
}
