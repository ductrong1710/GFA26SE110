using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Features.TechnicalFees;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class RentalSupplementRepository(AppDbContext db, TimeProvider clock, ISiteVisitRepository offices,
    ISiteVisitRoutingClient routing, ITravelFeePolicies travel, ITechnicalFeePolicies technical)
{
    private const string Consent = "Tôi đồng ý với thiết bị, số lượng, đơn giá thuê, phí dịch vụ và việc triển khai lắp đặt. Tiền thuê chính thức được tính sau nghiệm thu theo thời gian còn lại của Zone.";
    public sealed record LineInput(int ProductId, int Quantity);
    public sealed record RequestInput(int ZoneId, int Revision, LineInput[] Lines);
    public sealed record ReviewInput(int Revision, bool Reject, string Reason);
    public sealed record QuoteInput(int Revision, string OfficeCode, DateTimeOffset EstimatedCompletion,
        bool ConfigurationRequired, decimal? AdjustedDistanceKm, string? AdjustmentReason);
    public sealed record DecisionInput(int Version, string Sha256, bool Accepted);
    public sealed record DeclineInput(int Revision, int Version, string Sha256, string? Reason);
    public sealed record Line(int ProductId, string Title, string? Sku, int TypeId, int Quantity,
        decimal MonthlyRentVnd, int PriceRevision, int Available, string? MeasurementsJson);
    public sealed record QuoteSnapshot(string OfficeCode, string Office, decimal OsrmMeters, decimal ChargedMeters,
        string? AdjustmentReason, SiteVisitTariff TravelPolicy, TechnicalFeePolicy TechnicalPolicy, DateTimeOffset EstimatedCompletion,
        DateTimeOffset ZoneEndsAt, Line[] Lines, long TravelVnd, long InstallationVnd, long ConfigurationVnd, long ServiceVnd,
        SupplementRent.Price EstimatedRent);
    public sealed record QuoteView(int Version, string Sha256, DateTimeOffset ExpiresAt, DateTimeOffset? AcceptedAt,
        bool HasDocument, QuoteSnapshot Price, DateTimeOffset? DeclinedAt = null, string? DeclineReason = null);
    public sealed record ZoneView(int ZoneId, int ContractId, string Farm, string Zone, string? Crop,
        DateTimeOffset EndsAt, int? OpenRequestId);
    public sealed record View(int Id, int Revision, string Status, string? ReviewReason, ZoneView Zone, string Customer,
        Line[] Lines, QuoteView[] Quotes, bool Admin, int? InstallationRequestId, int? JobId, string? JobStatus, int? AcceptanceId, FinalView? FinalQuote);

    private static JsonSerializerOptions Json => ElectronicRentalFlow.Json;
    private static bool Open(RentalSupplementStatus status) =>
        status is not (RentalSupplementStatus.Activated or RentalSupplementStatus.Rejected or RentalSupplementStatus.Cancelled);

    private async Task<bool> IsAdminAsync(int actor, CancellationToken ct)
    {
        var roles = await db.UserRoles.Where(x => x.UserId == actor && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
        if (roles.Contains(RoleNames.FarmAdministrator)) return true;
        if (roles.Contains(RoleNames.FarmOwner)) return false;
        throw AccessDeniedException.OutsideScope();
    }

    private IQueryable<ElectronicRentalZone> ActiveZones(int actor, DateTimeOffset now)
    {
        var farms = FarmAccessQuery.AssignedFarmIds(db, actor);
        return db.Set<ElectronicRentalZone>().Where(x => x.Rental.RentalContract!.OwnerId == actor &&
            x.Rental.RentalContract.Status == RentalStatus.ACTIVE && x.StartsAt <= now && x.EndsAt > now &&
            x.Rental.Request!.Farm.IsActive && farms.Contains(x.Rental.RentalContract.FarmId));
    }

    private async Task<ZoneView> ZoneViewAsync(ElectronicRentalZone zone, CancellationToken ct)
    {
        var pair = await db.Zones.Where(x => x.Id == zone.ZoneId).Select(x => new { x.Name, Farm = x.Farm.Name }).SingleAsync(ct);
        var crop = await CropConversionRepository.CurrentCropAsync(db, zone, ct);
        var current = await db.Set<RentalSupplement>().Where(x => x.RentalZoneId == zone.Id &&
            x.Status != RentalSupplementStatus.Cancelled && x.Status != RentalSupplementStatus.Rejected &&
            x.Status != RentalSupplementStatus.Activated).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);
        return new(zone.ZoneId, zone.ElectronicRentalId, pair.Farm, pair.Name, crop, zone.EndsAt, current);
    }

    public async Task<ZoneView?> EligibleAsync(int actor, int zone, CancellationToken ct)
    {
        if (await IsAdminAsync(actor, ct)) return null;
        var row = await ActiveZones(actor, clock.GetUtcNow()).AsNoTracking().SingleOrDefaultAsync(x => x.ZoneId == zone, ct);
        return row is null ? null : await ZoneViewAsync(row, ct);
    }

    private IQueryable<RentalSupplement> Scope(int actor, bool admin) => db.Set<RentalSupplement>().Where(x =>
        admin || x.OwnerId == actor && FarmAccessQuery.AssignedFarmIds(db, actor).Contains(x.RentalZone.Rental.RentalContract!.FarmId));

    private async Task<RentalSupplement> FindAsync(int actor, bool admin, int id, bool write, CancellationToken ct)
    {
        if (write)
            await db.Database.ExecuteSqlInterpolatedAsync($"""SELECT "Id" FROM rental_supplements WHERE "Id" = {id} FOR UPDATE""", ct);
        return await Scope(actor, admin).Include(x => x.RentalZone).Include(x => x.Lines).Include(x => x.Quotes)
            .SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy yêu cầu thuê bổ sung.");
    }

    public async Task<PagedResult<View>> ListAsync(int actor, PageQuery query, string? status, CancellationToken ct)
    {
        var admin = await IsAdminAsync(actor, ct);
        var rows = Scope(actor, admin).AsNoTracking();
        if (Enum.TryParse<RentalSupplementStatus>(status, out var filter)) rows = rows.Where(x => x.Status == filter);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var value = query.Search.Trim().ToLowerInvariant();
            _ = int.TryParse(value.TrimStart('#'), out var id);
            rows = rows.Where(x => x.Id == id || db.Users.Any(u => u.Id == x.OwnerId && u.FullName.ToLower().Contains(value))
                || db.Zones.Any(z => z.Id == x.RentalZone.ZoneId && (z.Name.ToLower().Contains(value) || z.Farm.Name.ToLower().Contains(value))));
        }
        var count = await rows.CountAsync(ct);
        var page = await rows.Include(x => x.RentalZone).Include(x => x.Lines).Include(x => x.Quotes)
            .OrderByDescending(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToArrayAsync(ct);
        var views = new List<View>();
        foreach (var row in page) views.Add(await ViewAsync(row, admin, ct));
        return new(views, count, query.Page, query.PageSize);
    }

    public async Task<IReadOnlyList<View>> ContractAsync(int actor, int contract, CancellationToken ct)
    {
        var admin = await IsAdminAsync(actor, ct);
        var rows = await Scope(actor, admin).AsNoTracking().Where(x => x.RentalZone.ElectronicRentalId == contract &&
            x.Status == RentalSupplementStatus.Activated).Include(x => x.RentalZone).Include(x => x.Quotes).Include(x => x.Lines)
            .OrderByDescending(x => x.Id).ToArrayAsync(ct);
        var views = new List<View>();
        foreach (var row in rows) views.Add(await ViewAsync(row, admin, ct));
        return views;
    }

    public async Task<View> GetAsync(int actor, int id, CancellationToken ct)
    {
        var admin = await IsAdminAsync(actor, ct);
        return await ViewAsync(await FindAsync(actor, admin, id, false, ct), admin, ct);
    }

    private async Task<View> ViewAsync(RentalSupplement row, bool admin, CancellationToken ct)
    {
        var owner = await db.Users.Where(x => x.Id == row.OwnerId).Select(x => x.FullName).SingleAsync(ct);
        var installation = await db.InstallationRequests.Where(x => x.RentalSupplementId == row.Id).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);
        var job = installation is int requestId ? await db.InstallationJobs.AsNoTracking().SingleOrDefaultAsync(x => x.InstallationRequestId == requestId, ct) : null;
        var final = await db.Set<RentalSupplementFinalQuote>().AsNoTracking().Where(x => x.RequestId == row.Id).OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
        return new(row.Id, row.Revision, row.Status.ToString(), row.ReviewReason, await ZoneViewAsync(row.RentalZone, ct), owner,
            await CatalogAsync(row.Lines.Select(x => new LineInput(x.ProductId, x.Quantity)).ToArray(), false, ct),
            row.Quotes.OrderByDescending(x => x.Version).Select(x => new QuoteView(x.Version, x.Sha256, x.ExpiresAt,
                x.AcceptedAt, false, ReadQuote(x), x.DeclinedAt, x.DeclineReason)).ToArray(), admin, installation, job?.Id, job?.Status.ToString(),
            row.AcceptanceId, final is null ? null : ToFinalView(final));
    }

    private Task<Line[]> CatalogAsync(LineInput[] lines, bool enforce, CancellationToken ct) =>
        CatalogAsync(db, lines, enforce, ct);

    internal static async Task<Line[]> CatalogAsync(AppDbContext db, LineInput[] lines, bool enforce, CancellationToken ct, bool requireStock = true)
    {
        if (enforce && (lines is null || lines.Length is < 1 or > 50 ||
            lines.Any(x => x is null || x.ProductId <= 0 || x.Quantity is < 1 or > 10000) ||
            lines.Select(x => x.ProductId).Distinct().Count() != lines.Length))
            throw new BusinessRuleException("Chọn thiết bị và số lượng hợp lệ, mỗi loại một dòng.");
        var quantities = lines!.ToDictionary(x => x.ProductId, x => x.Quantity);
        var ids = quantities.Keys.ToArray();
        var result = await (from product in db.PublicContent.AsNoTracking()
            join type in db.Set<InventoryDeviceType>() on product.InventoryDeviceTypeId equals type.Id
            join stock in RentalStock.Balances(db) on type.Id equals stock.TypeId
            where ids.Contains(product.Id) && product.Kind == PublicContentKind.DEVICE &&
                (!enforce || (product.Published && product.AllowRental && product.Available && type.Active &&
                    product.EstimatedMonthlyRentVnd > 0))
            orderby product.Id
            select new { product.Id, product.Title, type.Sku, TypeId = type.Id, product.EstimatedMonthlyRentVnd,
                product.Revision, Available = type.Active && product.Published && product.AllowRental && product.Available ? stock.Available : 0,
                product.MeasurementsJson }).ToArrayAsync(ct);
        if (enforce && result.Length != ids.Length)
            throw new ConflictException("Danh sách có thiết bị đã ngừng cho thuê.");
        var selected = result.Select(x => new Line(x.Id, x.Title, x.Sku, x.TypeId, quantities[x.Id],
            x.EstimatedMonthlyRentVnd ?? 0, x.Revision, x.Available, x.MeasurementsJson)).ToArray();
        if (enforce && requireStock)
            foreach (var group in selected.GroupBy(x => x.TypeId))
            {
                var first = group.First();
                var quantity = group.Sum(x => x.Quantity);
                if (quantity > first.Available) throw RentalStock.Shortage(first.Title, first.Sku, quantity, first.Available);
            }
        return selected;
    }

    public async Task<int> SubmitAsync(int actor, int? id, RequestInput input, CancellationToken ct)
    {
        if (await IsAdminAsync(actor, ct)) throw AccessDeniedException.OutsideScope();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""SELECT id FROM zones WHERE id = {input.ZoneId} FOR UPDATE""", ct);
        var now = clock.GetUtcNow();
        var zone = await ActiveZones(actor, now).SingleOrDefaultAsync(x => x.ZoneId == input.ZoneId, ct)
            ?? throw new ConflictException("Khu vực không thuộc hợp đồng đang hiệu lực của bạn.");
        if (await RentalRenewalRepository.HasOpenForZoneAsync(db, input.ZoneId, ct))
            throw new ConflictException("Zone còn yêu cầu gia hạn đang xử lý.");
        if (await CropConversionRepository.OpenForZone(db, input.ZoneId).AnyAsync(ct))
            throw new ConflictException("Khu vực đang có yêu cầu chuyển đổi cây trồng chưa kết thúc.");
        var selected = await CatalogAsync(input.Lines, true, ct);
        RentalSupplement row;
        if (id is int existing)
        {
            row = await FindAsync(actor, false, existing, true, ct);
            if (row.RentalZoneId != zone.Id || row.Revision != input.Revision || row.Status != RentalSupplementStatus.Returned)
                throw new ConflictException("Yêu cầu không còn chờ chỉnh sửa.");
            db.RemoveRange(row.Lines);
            row.Lines.Clear();
            row.Revision++;
        }
        else
        {
            if (await db.Set<RentalSupplement>().AnyAsync(x => x.RentalZoneId == zone.Id &&
                x.Status != RentalSupplementStatus.Activated && x.Status != RentalSupplementStatus.Rejected &&
                x.Status != RentalSupplementStatus.Cancelled, ct))
                throw new ConflictException("Khu vực đang có yêu cầu thuê bổ sung chưa kết thúc.");
            row = new RentalSupplement { RentalZoneId = zone.Id, OwnerId = actor, CreatedAt = now };
            db.Add(row);
        }
        row.Status = RentalSupplementStatus.Submitted;
        row.ReviewReason = null;
        row.Lines.AddRange(selected.Select(x => new RentalSupplementLine { ProductId = x.ProductId, Quantity = x.Quantity }));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return row.Id;
    }

    public async Task ReviewAsync(int actor, int id, ReviewInput input, CancellationToken ct)
    {
        if (!await IsAdminAsync(actor, ct)) throw AccessDeniedException.OutsideScope();
        if (input.Reason?.Trim() is not { Length: > 0 and <= 1000 } reason)
            throw new BusinessRuleException("Nhập lý do xử lý tối đa 1.000 ký tự.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await FindAsync(actor, true, id, true, ct);
        if (row.Revision != input.Revision || row.Status != RentalSupplementStatus.Submitted)
            throw new ConflictException("Yêu cầu không còn chờ xử lý.");
        row.Status = input.Reject ? RentalSupplementStatus.Rejected : RentalSupplementStatus.Returned;
        row.ReviewReason = reason;
        row.Revision++;
        AddWebNotice(db, row.OwnerId, input.Reject ? "Yêu cầu thuê bổ sung đã bị từ chối" : "Yêu cầu thuê bổ sung cần điều chỉnh", $"Yêu cầu #{row.Id}: {reason}", clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task QuoteAsync(int actor, int id, QuoteInput input, CancellationToken ct)
    {
        if (!await IsAdminAsync(actor, ct)) throw AccessDeniedException.OutsideScope();
        var office = (await offices.ListOfficesAsync(ct)).SingleOrDefault(x => x.Code == input.OfficeCode);
        if (office?.Coordinates is not { IsValid: true } origin)
            throw new BusinessRuleException("Cơ sở chưa có tọa độ hợp lệ.");
        var row = await FindAsync(actor, true, id, false, ct);
        var farm = await db.Zones.Where(x => x.Id == row.RentalZone.ZoneId).Select(x => x.Farm).SingleAsync(ct);
        var destination = farm.Latitude is decimal latitude && farm.Longitude is decimal longitude ? new SiteVisitCoordinates(latitude, longitude) : null;
        if (destination is not { IsValid: true } && BoundaryGeometry.Deserialize(farm.BoundaryGeoJson) is { } polygon)
        {
            var center = BoundaryGeometry.Center(polygon);
            destination = new(center.Latitude, center.Longitude);
        }
        if (destination is not { IsValid: true }) throw new ConflictException("Trang trại thiếu tọa độ định tuyến.");
        var route = await routing.FindAsync(origin, destination, ct);
        var reason = input.AdjustmentReason?.Trim();
        if (input.AdjustedDistanceKm is decimal km &&
            (km <= 0 || km > SiteVisitPricing.MaximumDistanceKm || decimal.Round(km, 3) != km || reason is not { Length: > 0 and <= 1000 }))
            throw new BusinessRuleException("Nhập khoảng cách điều chỉnh hợp lệ và lý do.");
        var meters = input.AdjustedDistanceKm * 1000 ?? route.DistanceMeters;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        row = await FindAsync(actor, true, id, true, ct);
        await db.Entry(row).ReloadAsync(ct);
        var now = clock.GetUtcNow();
        if (row.Revision != input.Revision || row.Status != RentalSupplementStatus.Submitted)
            throw new ConflictException("Yêu cầu không còn chờ lập báo phí.");
        if (!await ActiveZones(row.OwnerId, now).AnyAsync(x => x.Id == row.RentalZoneId, ct) ||
            input.EstimatedCompletion <= now || input.EstimatedCompletion >= row.RentalZone.EndsAt)
            throw new ConflictException("Ngày dự kiến hoàn thành phải nằm trong thời hạn thuê của khu vực.");
        var lines = await CatalogAsync(row.Lines.Select(x => new LineInput(x.ProductId, x.Quantity)).ToArray(), true, ct);
        var policies = await travel.CurrentAsync(ct, lockForProposal: true);
        var rates = await technical.CurrentAsync(ct);
        var travelVnd = SiteVisitPricing.CalculateRoadFee(meters, policies);
        var installationVnd = TechnicalFeeCalculator.Calculate(rates.Rates, 0, lines.Sum(x => x.Quantity), 0, 0);
        var configurationVnd = TechnicalFeeCalculator.Calculate(rates.Rates, 0, 0, 0, input.ConfigurationRequired ? 1 : 0);
        var rent = SupplementRent.Calculate(SupplementRent.VietnamDate(input.EstimatedCompletion),
            SupplementRent.VietnamDate(row.RentalZone.EndsAt), lines.Sum(x => x.MonthlyRentVnd * x.Quantity));
        var terms = await db.Set<RentalTermsVersion>().OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct)
            ?? throw new ConflictException("Cần cấu hình doanh nghiệp trước khi lập báo phí.");
        var snapshot = new QuoteSnapshot(office.Code, office.Label, route.DistanceMeters, meters, reason, policies, rates,
            input.EstimatedCompletion.ToUniversalTime(), row.RentalZone.EndsAt, lines, travelVnd, installationVnd, configurationVnd,
            checked(travelVnd + installationVnd + configurationVnd), rent);
        var hold = await RentalStock.HoldAsync(db, new RentalStockHold { RentalSupplementId = id },
            lines.GroupBy(x => x.TypeId).ToDictionary(x => x.Key, x => x.Sum(y => y.Quantity)), now, ct);
        hold.ExpiresAt = now.AddHours(48) < row.RentalZone.EndsAt ? now.AddHours(48) : row.RentalZone.EndsAt;
        var json = JsonSerializer.Serialize(snapshot, Json);
        row.Quotes.Add(new RentalSupplementQuote { Hold = hold, TermsVersion = terms, Version = row.Quotes.Count + 1,
            ExpiresAt = hold.ExpiresAt.Value, SnapshotJson = json, Sha256 = Digest(Encoding.UTF8.GetBytes(json)) });
        row.Status = RentalSupplementStatus.Quoted;
        row.Revision++;
        AddWebNotice(db, row.OwnerId, "Có báo phí thuê bổ sung mới", $"Mở yêu cầu #{row.Id} để xem và xác nhận báo phí.", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    internal static QuoteSnapshot ReadQuote(RentalSupplementQuote quote) =>
        JsonSerializer.Deserialize<QuoteSnapshot>(quote.SnapshotJson, Json)!;

    private static void AddWebNotice(AppDbContext db, int actor, string title, string message, DateTimeOffset now) =>
        db.Notifications.Add(new Notification { UserId = actor, Channel = NotificationChannel.WEB, Status = NotificationStatus.UNREAD,
            Subject = title, Message = message, CreatedAt = now });

    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static string Money(decimal amount) => amount.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) + " VNĐ";

    public async Task ConfirmAsync(int actor, int id, DecisionInput input, CancellationToken ct)
    {
        if (await IsAdminAsync(actor, ct)) throw AccessDeniedException.OutsideScope();
        if (!input.Accepted) throw new BusinessRuleException("Cần xác nhận đồng ý với báo phí.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await FindAsync(actor, false, id, true, ct);
        var quote = row.Quotes.MaxBy(x => x.Version);
        var now = clock.GetUtcNow();
        if (row.Status != RentalSupplementStatus.Quoted || quote is null || quote.AcceptedAt is not null ||
            quote.Version != input.Version || quote.Sha256 != input.Sha256 || quote.ExpiresAt <= now ||
            !await ActiveZones(actor, now).AnyAsync(x => x.Id == row.RentalZoneId, ct))
            throw new ConflictException("Báo phí đã thay đổi, hết hiệu lực hoặc đã được xác nhận.");
        quote.AcceptedById = actor;
        quote.AcceptedAt = now;
        quote.Consent = Consent;
        row.Status = RentalSupplementStatus.WaitingServicePayment;
        row.Revision++;
        if (ReadQuote(quote).ServiceVnd == 0)
            await CompleteServiceAsync(db, row, quote, now, null, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static async Task CompleteServiceAsync(AppDbContext db, RentalSupplement row, RentalSupplementQuote quote,
        DateTimeOffset now, long? paymentCode, CancellationToken ct)
    {
        await db.Entry(row.RentalZone).Reference(x => x.Rental).LoadAsync(ct);
        var hold = await db.Set<RentalStockHold>().SingleAsync(x => x.Id == quote.HoldId, ct);
        if (hold.Status != RentalStockHoldStatus.Temporary)
            throw new ConflictException("Lượt giữ kho đã thay đổi.");
        hold.Status = RentalStockHoldStatus.Confirmed;
        hold.ConfirmedAt = now;
        row.Status = RentalSupplementStatus.ReadyForInstallation;
        var contract = await db.Set<RentalContract>().SingleAsync(x => x.Id == row.RentalZone.Rental.RentalContractId, ct);
        db.InstallationRequests.Add(new InstallationRequest
        {
            RentalSupplementId = row.Id, FarmId = contract.FarmId, OwnerId = row.OwnerId, SubmittedByUserId = row.OwnerId,
            SubmittedAt = now, Status = InstallationRequestStatus.APPROVED
        });
    }

    public async Task<byte[]> DocumentAsync(int actor, int id, int version, CancellationToken ct)
    {
        var admin = await IsAdminAsync(actor, ct);
        var row = await FindAsync(actor, admin, id, false, ct);
        return await db.Set<RentalSupplementFinalQuote>().Where(x => x.RequestId == row.Id && x.Version == version).Select(x => x.ConfirmationPdf).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Phiếu thuê bổ sung chưa được phát hành.");
    }
}
