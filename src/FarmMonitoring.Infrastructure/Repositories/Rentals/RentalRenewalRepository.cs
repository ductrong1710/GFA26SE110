using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class RentalRenewalRepository(AppDbContext db, IPayOsClient provider, TimeProvider clock)
{
    internal const string PaymentType = "RENTAL_RENEWAL";
    private static readonly RentalRenewalStatus[] Open =
        [RentalRenewalStatus.PendingAdminApproval, RentalRenewalStatus.PendingOwnerConfirmation,
         RentalRenewalStatus.PendingPayment, RentalRenewalStatus.PaymentReconciliation, RentalRenewalStatus.PaymentException];

    public sealed record CreateInput(int ZoneId, int Months, int Days, string? Reason);
    public sealed record DecisionInput(int Version, string Hash, bool Approve, string? Note);
    public sealed record ConfirmationInput(int Version, string Hash, bool Agreed);
    public sealed record ResolutionInput(bool Complete, string Reason);
    public sealed record Asset(int SetupId, string Serial, string Sku, string Name, decimal MonthlyVnd);
    public sealed record SharedAsset(int SetupId, int TypeId, string Serial, string? Sku);
    private sealed record FarmPricing(decimal MonthlyVnd, SharedAsset[] Assets);
    public sealed record Quote(DateTimeOffset OldStartsAt, DateTimeOffset OldEndsAt, DateTimeOffset EstimatedStartAt,
        DateTimeOffset EstimatedEndAt, DateTimeOffset FarmPaidUntil, Asset[] Assets, long ZoneVnd, long FarmVnd,
        decimal FarmMonthlyVnd, SharedAsset[] FarmAssets, int DocumentVersion, string DocumentHash);
    public sealed record ZoneView(int ZoneId, string Name, DateTimeOffset EndsAt, bool CanRequest, bool CanAssist, bool RetrievalBlocked);
    public sealed record RenewalView(int Id, int ZoneId, bool Assisted, int Months, int Days, string Status, DateTimeOffset CreatedAt,
        DateTimeOffset? DeadlineAt, DateTimeOffset? EffectiveFrom, DateTimeOffset? EffectiveUntil, int Version, string Hash,
        long AmountVnd, Quote Quote, string? OrderCode, string? CheckoutUrl, string? PaymentStatus, string? Issue,
        string? ReviewNote, string? AssistedReason, string? ResolutionNote, bool HasAppendix, bool CanResolve);
    public sealed record View(bool Admin, ZoneView[] Zones, RenewalView[] Requests, bool ManualCheckoutOnly = false);
    private sealed record Actor(int Id, bool Admin);

    private async Task<Actor> AccessAsync(int actor, int rental, CancellationToken ct)
    {
        var roles = await db.UserRoles.Where(x => x.UserId == actor && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
        if (roles.Contains(RoleNames.FarmAdministrator)) return new(actor, true);
        if (!roles.Contains(RoleNames.FarmOwner) || !await db.Set<ElectronicRental>().AnyAsync(x => x.Id == rental &&
            x.Request != null && x.Request.OwnerId == actor && FarmAccessQuery.AssignedFarmIds(db, actor).Contains(x.Request.FarmId), ct))
            throw AccessDeniedException.OutsideScope();
        return new(actor, false);
    }

    private static IQueryable<RentalRenewal> OpenRequests(AppDbContext db) =>
        db.Set<RentalRenewal>().Where(x => Open.Contains(x.Status));

    internal static Task<bool> HasOpenForZoneAsync(AppDbContext db, int zone, CancellationToken ct) =>
        OpenRequests(db).AnyAsync(x => x.RentalZone.ZoneId == zone, ct);

    private static IQueryable<ElectronicRentalZone> Terms(AppDbContext db, int rental) =>
        db.Set<ElectronicRentalZone>().Where(x => x.ElectronicRentalId == rental);

    private static IQueryable<PayOsTransaction> Payments(AppDbContext db, int renewal) =>
        db.Set<PayOsTransaction>().Where(x => x.RentalRenewalId == renewal && x.PaymentType == PaymentType);

    private static Quote ReadQuote(RentalRenewal row) =>
        JsonSerializer.Deserialize<Quote>(row.QuoteJson, ElectronicRentalFlow.Json)!;

    private static string Hash(Quote quote) =>
        ZoneExpansionRepository.Hash(JsonSerializer.Serialize(quote, ElectronicRentalFlow.Json));

    private static void RequireQuote(RentalRenewal row, int version, string hash)
    {
        if (row.QuoteVersion != version || row.QuoteHash != hash || Hash(ReadQuote(row)) != hash)
            throw new ConflictException("Báo giá gia hạn đã thay đổi. Hãy tải lại.");
    }

    private static async Task LockAsync(AppDbContext store, int rental, int zone, CancellationToken ct)
    {
        await FlightReservation.LockAsync(store, ct);
        await store.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM electronic_rentals WHERE id = {rental} FOR UPDATE", ct);
        await store.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM zones WHERE id = {zone} FOR UPDATE", ct);
    }

    private async Task<RentalRenewal> LockRequestAsync(int rental, int id, CancellationToken ct)
    {
        var zone = await db.Set<RentalRenewal>().Where(x => x.Id == id && x.ElectronicRentalId == rental)
            .Select(x => (int?)x.RentalZone.ZoneId).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy yêu cầu gia hạn.");
        await LockAsync(db, rental, zone, ct);
        var row = await db.Set<RentalRenewal>().SingleAsync(x => x.Id == id, ct);
        await db.Entry(row).ReloadAsync(ct);
        return row;
    }

    private static Task<ElectronicRentalZone> LoadTermAsync(AppDbContext store, int rental, int zone, CancellationToken ct) =>
        Terms(store, rental).Include(x => x.Rental).ThenInclude(x => x.RentalContract)
            .Include(x => x.Rental).ThenInclude(x => x.Documents)
            .SingleAsync(x => x.ZoneId == zone, ct);

    private static async Task RequireTermAsync(AppDbContext store, ElectronicRentalZone term, CancellationToken ct)
    {
        var rental = term.Rental;
        if (rental.ActivatedAt is null || rental.CancellationJson is not null ||
            rental.RentalContract is not { Status: RentalStatus.ACTIVE or RentalStatus.EXPIRED } contract ||
            !await store.Farms.AnyAsync(x => x.Id == contract.FarmId && x.IsActive, ct) ||
            !await FarmAccessQuery.AssignedFarmIds(store, contract.OwnerId).ContainsAsync(contract.FarmId, ct) ||
            !await store.UserRoles.AnyAsync(x => x.UserId == contract.OwnerId && x.User.IsActive && x.Role.Name == RoleNames.FarmOwner, ct))
            throw new ConflictException("Hợp đồng hoặc quyền thuê hiện tại không đủ điều kiện gia hạn.");
        if (await CropConversionRepository.OpenForZone(store, term.ZoneId).AnyAsync(ct) ||
            await store.Set<RentalSupplement>().AnyAsync(x => x.RentalZoneId == term.Id &&
                x.Status != RentalSupplementStatus.Activated && x.Status != RentalSupplementStatus.Rejected &&
                x.Status != RentalSupplementStatus.Cancelled, ct))
            throw new ConflictException("Zone còn yêu cầu chuyển cây hoặc thuê bổ sung đang xử lý.");
    }

    private static IQueryable<InstallationDeviceSetup> Usable(IQueryable<InstallationDeviceSetup> setups) =>
        setups.Where(x => x.ReleasedAt == null && x.StockSerial.ReleasedAt == null && x.FunctionalCheck &&
            x.StockSerial.Device.Status == InventoryDeviceStatus.Issued);

    private static async Task<Asset[]> AssetsAsync(AppDbContext store, ElectronicRentalZone term, CancellationToken ct)
    {
        var assets = await CropConversionRepository.RentalDevicesAsync(store, term, ct);
        var valid = await Usable(store.Set<RentalInstalledSerial>().Where(x => x.RentalZoneId == term.Id)
            .Select(x => x.Setup)).Select(x => x.Id).ToArrayAsync(ct);
        if (assets.Length == 0 || assets.Length != valid.Length || assets.Any(x => x.MonthlyRentVnd is null or <= 0 || string.IsNullOrWhiteSpace(x.Sku)))
            throw new ConflictException("Thiết bị Zone không còn đủ điều kiện hoặc thiếu đơn giá đã chốt.");
        return assets.Select(x => new Asset(x.SetupId, x.Serial, x.Sku!, x.Name, x.MonthlyRentVnd!.Value)).ToArray();
    }

    private static async Task<FarmPricing> FarmPricingAsync(AppDbContext store, ElectronicRentalZone term, CancellationToken ct)
    {
        var snapshot = JsonSerializer.Deserialize<ElectronicRentalRepository.Snapshot>(term.Rental.SnapshotJson, ElectronicRentalFlow.Json)!;
        var farm = store.Set<ElectronicRentalFarmSerial>().Where(x => x.ElectronicRentalId == term.ElectronicRentalId);
        if (!await farm.AnyAsync(ct) && snapshot.FarmEquipment is null) return new(0, []);
        var assets = await (from setup in Usable(farm.Select(x => x.Setup))
                            join item in store.Set<InventoryDeviceType>() on setup.StockSerial.Device.ProductId equals item.Id
                            orderby setup.Id
                            select new SharedAsset(setup.Id, item.Id, setup.StockSerial.Device.DeviceCode, item.Sku)).ToArrayAsync(ct);
        if (snapshot.FarmEquipment is not { MonthlyRentalVnd: > 0 } agreed || assets.Length == 0 ||
            assets.Any(x => string.IsNullOrWhiteSpace(x.Sku)) ||
            assets.Length != agreed.Devices.Sum(x => x.Snapshot.Quantity) ||
            agreed.Devices.Where(x => x.Snapshot.InventoryDeviceTypeId.HasValue)
                .GroupBy(x => x.Snapshot.InventoryDeviceTypeId)
                .Any(group => assets.Count(x => x.TypeId == group.Key) < group.Sum(x => x.Snapshot.Quantity)))
            throw new ConflictException("Thiếu căn cứ giá hoặc serial hợp lệ cho thiết bị thuê chung cấp Farm.");
        return new(agreed.MonthlyRentalVnd, assets);
    }

    private static DateTimeOffset End(DateTimeOffset start, int months, int days) =>
        ElectronicRentalRepository.CalendarMonths(start, months).AddDays(days);

    private static long Prorate(DateTimeOffset start, DateTimeOffset end, decimal rate) =>
        SupplementRent.Calculate(SupplementRent.VietnamDate(start), SupplementRent.VietnamDate(end), rate).AmountVnd;

    private static long FarmAmount(DateTimeOffset anchor, DateTimeOffset covered, DateTimeOffset start, DateTimeOffset end, decimal rate)
    {
        var uncovered = covered > start ? covered : start;
        return rate == 0 || end <= uncovered ? 0 : Prorate(anchor, end, rate) - Prorate(anchor, uncovered, rate);
    }

    public async Task<View> ViewAsync(int user, int rental, CancellationToken ct)
    {
        var actor = await AccessAsync(user, rental, ct);
        if (!await db.Set<ElectronicRental>().AnyAsync(x => x.Id == rental, ct))
            throw new NotFoundException("Không tìm thấy hợp đồng.");
        var now = clock.GetUtcNow();
        var rows = await db.Set<RentalRenewal>().AsNoTracking().Where(x => x.ElectronicRentalId == rental)
            .Select(x => new { Row = x, x.RentalZone.ZoneId,
                Payment = db.Set<PayOsTransaction>().FirstOrDefault(p => p.RentalRenewalId == x.Id) })
            .OrderByDescending(x => x.Row.Id).ToArrayAsync(ct);
        var retrievalBlocks = await RetrievalBlocks(db, now).Where(x => x.ElectronicRentalId == rental)
            .Select(x => x.RentalZoneId).ToArrayAsync(ct);
        var terms = await (from term in Terms(db, rental)
                           join zone in db.Zones on term.ZoneId equals zone.Id
                           orderby term.EndsAt, zone.Name
                           select new { term.Id, term.ZoneId, zone.Name, term.EndsAt, Eligible = term.Rental.ActivatedAt != null &&
                               term.Rental.CancellationJson == null && term.Rental.RentalContract!.Status != RentalStatus.ENDED })
            .ToArrayAsync(ct);
        return new(actor.Admin, terms.Select(term =>
        {
            var pending = rows.FirstOrDefault(x => x.ZoneId == term.ZoneId && Open.Contains(x.Row.Status));
            return new ZoneView(term.ZoneId, term.Name, term.EndsAt,
                term.Eligible && !actor.Admin && term.EndsAt > now && pending is null,
                term.Eligible && actor.Admin && term.EndsAt <= now && pending is null,
                retrievalBlocks.Contains(term.Id));
        }).ToArray(), rows.Select(x => new RenewalView(x.Row.Id, x.ZoneId, x.Row.Assisted, x.Row.Months, x.Row.Days,
            x.Row.Status.ToString(), x.Row.CreatedAt, x.Row.DeadlineAt, x.Row.EffectiveFrom, x.Row.EffectiveUntil,
            x.Row.QuoteVersion, x.Row.QuoteHash, x.Row.AmountVnd, ReadQuote(x.Row),
            x.Payment?.OrderCode.ToString(System.Globalization.CultureInfo.InvariantCulture),
            x.Row.Status == RentalRenewalStatus.PendingPayment && x.Payment is { Status: "PENDING" } &&
                x.Payment.ExpiresAt > now && x.Row.DeadlineAt > now ? x.Payment.CheckoutUrl : null,
            x.Payment?.Status, x.Row.Issue, x.Row.ReviewNote, x.Row.AssistedReason, x.Row.ResolutionNote, x.Row.AppendixHash is not null,
            actor.Admin && x.Row.Status == RentalRenewalStatus.PaymentException)).ToArray(), provider.ManualCheckoutOnly);
    }

    public async Task<int> CreateAsync(int user, int rental, CreateInput input, CancellationToken ct)
    {
        var actor = await AccessAsync(user, rental, ct);
        if (input.Months is < 0 or > 120 || input.Days is < 0 or > 366 || (input.Months == 0 && input.Days == 0))
            throw new ValidationException("Chọn thời lượng gia hạn hợp lệ.");
        var reason = input.Reason?.Trim();
        if (actor.Admin && reason is not { Length: > 0 and <= 2000 })
            throw new ValidationException("Nhập lý do hỗ trợ gia hạn, tối đa 2.000 ký tự.");
        var now = clock.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(db, rental, input.ZoneId, ct);
        if (!await Terms(db, rental).AnyAsync(x => x.ZoneId == input.ZoneId, ct))
            throw new NotFoundException("Không tìm thấy Zone của hợp đồng.");
        var term = await LoadTermAsync(db, rental, input.ZoneId, ct);
        await RequireTermAsync(db, term, ct);
        if (actor.Admin != (term.EndsAt <= now))
            throw new ConflictException(actor.Admin ? "Chỉ hỗ trợ tạo link khi Zone đã hết hạn." : "Zone đã hết hạn. Hãy liên hệ Admin.");
        var contract = term.Rental.RentalContract!;
        if (!actor.Admin && contract.OwnerId != actor.Id) throw AccessDeniedException.OutsideScope();
        await RentalRetrievalRepository.RequireRenewableAsync(db, rental, contract.FarmId, term.ZoneId, actor.Admin, ct);
        var farm = await FarmPricingAsync(db, term, ct);
        if (await OpenRequests(db).AnyAsync(x => x.RentalZoneId == term.Id || farm.MonthlyVnd > 0 && x.ElectronicRentalId == rental, ct))
            throw new ConflictException("Còn yêu cầu gia hạn chưa xử lý cho Zone hoặc tài sản dùng chung của hợp đồng.");
        var assets = await AssetsAsync(db, term, ct);
        var document = term.Rental.Documents.Where(x => x.RevokedAt == null && x.AcceptedAt != null).MaxBy(x => x.Version)
            ?? throw new ConflictException("Thiếu hợp đồng điện tử đã ký.");
        var start = actor.Admin ? now : term.EndsAt;
        var end = End(start, input.Months, input.Days);
        var quote = new Quote(term.StartsAt, term.EndsAt, start, end, contract.EndAt, assets,
            Prorate(start, end, assets.Sum(x => x.MonthlyVnd)),
            FarmAmount(contract.StartAt, contract.EndAt, start, end, farm.MonthlyVnd), farm.MonthlyVnd, farm.Assets, document.Version, document.Sha256);
        var amount = checked(quote.ZoneVnd + quote.FarmVnd);
        if (amount is <= 0 or > 9_007_199_254_740_991)
            throw new ConflictException("Số tiền gia hạn không hợp lệ.");
        var row = new RentalRenewal
        {
            ElectronicRentalId = rental, RentalZoneId = term.Id, OwnerId = contract.OwnerId, CreatedById = user,
            CreatedAt = now, OldEndsAt = term.EndsAt, Months = input.Months, Days = input.Days,
            Assisted = actor.Admin, AssistedReason = actor.Admin ? reason : null,
            Status = actor.Admin ? RentalRenewalStatus.PendingPayment : RentalRenewalStatus.PendingAdminApproval,
            ReviewedAt = actor.Admin ? now : null, ReviewedById = actor.Admin ? user : null,
            DeadlineAt = actor.Admin ? now.AddHours(24) : term.EndsAt,
            AmountVnd = amount, QuoteJson = JsonSerializer.Serialize(quote, ElectronicRentalFlow.Json), QuoteHash = Hash(quote)
        };
        db.Add(row);
        await db.SaveChangesAsync(ct);
        await NotifyAsync(db, row, actor.Admin ? "Admin đã tạo đề nghị gia hạn sau hạn" : "Có yêu cầu gia hạn Zone cần duyệt",
            now, owner: actor.Admin, admins: !actor.Admin, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return row.Id;
    }

    public async Task ReviewAsync(int user, int rental, int id, DecisionInput input, CancellationToken ct)
    {
        if (!(await AccessAsync(user, rental, ct)).Admin) throw AccessDeniedException.OutsideScope();
        var note = input.Note?.Trim();
        if (note?.Length > 2000 || !input.Approve && string.IsNullOrEmpty(note))
            throw new ValidationException("Nhập lý do từ chối, tối đa 2.000 ký tự.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockRequestAsync(rental, id, ct);
        RequireQuote(row, input.Version, input.Hash);
        var now = clock.GetUtcNow();
        if (row.Status != RentalRenewalStatus.PendingAdminApproval || row.DeadlineAt <= now)
            throw new ConflictException("Yêu cầu không còn chờ duyệt.");
        row.Status = input.Approve ? RentalRenewalStatus.PendingOwnerConfirmation : RentalRenewalStatus.Rejected;
        row.ReviewedAt = now;
        row.ReviewedById = user;
        row.ReviewNote = note;
        if (!input.Approve) row.ClosedAt = now;
        await NotifyAsync(db, row, input.Approve ? "Có báo giá gia hạn cần xác nhận" : "Yêu cầu gia hạn đã bị từ chối",
            now, owner: true, admins: false, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task ConfirmAsync(int user, int rental, int id, ConfirmationInput input, CancellationToken ct)
    {
        if ((await AccessAsync(user, rental, ct)).Admin) throw AccessDeniedException.OutsideScope();
        if (!input.Agreed) throw new ValidationException("Cần xác nhận báo giá gia hạn.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockRequestAsync(rental, id, ct);
        RequireQuote(row, input.Version, input.Hash);
        if (row.OwnerId != user || row.Assisted) throw AccessDeniedException.OutsideScope();
        if (row.OwnerConfirmedAt is not null) return;
        var now = clock.GetUtcNow();
        if (row.Status != RentalRenewalStatus.PendingOwnerConfirmation || row.DeadlineAt <= now)
            throw new ConflictException("Báo giá không còn hiệu lực xác nhận.");
        row.OwnerConfirmedAt = now;
        row.Status = RentalRenewalStatus.PendingPayment;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<byte[]> AppendixAsync(int user, int rental, int id, CancellationToken ct)
    {
        await AccessAsync(user, rental, ct);
        return await db.Set<RentalRenewal>().Where(x => x.Id == id && x.ElectronicRentalId == rental)
            .Select(x => x.AppendixPdf).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Chưa có phụ lục gia hạn.");
    }

    internal static IQueryable<RentalRenewal> RetrievalBlocks(AppDbContext store, DateTimeOffset now) =>
        OpenRequests(store).Where(x => (x.Assisted || x.OldEndsAt <= now) &&
            (x.Status == RentalRenewalStatus.PendingPayment && (x.DeadlineAt > now ||
                store.Set<PayOsTransaction>().Any(p => p.RentalRenewalId == x.Id)) ||
             x.Status == RentalRenewalStatus.PaymentReconciliation || x.Status == RentalRenewalStatus.PaymentException));

    private static async Task NotifyAsync(AppDbContext store, RentalRenewal row, string subject, DateTimeOffset now,
        bool owner, bool admins, CancellationToken ct)
    {
        var zone = await store.Set<ElectronicRentalZone>().Where(x => x.Id == row.RentalZoneId)
            .Select(x => x.ZoneId).SingleAsync(ct);
        var site = await store.Zones.Where(x => x.Id == zone).Select(x => new { x.Name, Farm = x.Farm.Name }).SingleAsync(ct);
        var path = $"/app/rental-contracts/electronic/{row.ElectronicRentalId}?renewZone={zone}";
        var message = $"{site.Farm} · {site.Name} · yêu cầu #{row.Id}.";
        if (owner) await WorkflowNotifications.AddWebForUserAsync(store, row.OwnerId, subject, message, now, ct, path);
        if (admins)
            foreach (var admin in await WorkflowNotifications.RecipientsForRoleAsync(store, RoleNames.FarmAdministrator, ct))
                await WorkflowNotifications.AddWebForUserAsync(store, admin, subject, message, now, ct, path);
    }
}
