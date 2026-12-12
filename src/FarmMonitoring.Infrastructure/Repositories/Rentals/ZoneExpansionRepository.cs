using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ZoneExpansionRepository(AppDbContext db, TimeProvider clock, IPayOsClient provider) : IZoneExpansionRepository
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string ConsentEstimate = "Tôi đồng ý với báo giá dự kiến. Tiền thuê chính thức được tính lại sau nghiệm thu.";
    private const string ConsentFinal = "Tôi xác nhận báo giá chính thức, kỳ thuê và điều khoản bổ sung khu vực giám sát.";

    private static IQueryable<RentalZoneExpansion> Expansions(AppDbContext store) =>
        store.Set<RentalZoneExpansion>().Include(x => x.Consultation).ThenInclude(x => x.Farm)
            .Include(x => x.Consultation).ThenInclude(x => x.Owner).Include(x => x.Rental).ThenInclude(x => x.RentalContract);

    private async Task<string[]> RolesAsync(int actor, CancellationToken ct) =>
        await db.UserRoles.Where(x => x.UserId == actor && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);

    private IQueryable<ElectronicRental> EligibleContracts(int actor, int farmId, DateTimeOffset now) =>
        db.Set<ElectronicRental>().Where(x => x.ActivatedAt != null &&
            x.RentalContract!.OwnerId == actor && x.RentalContract.FarmId == farmId &&
            x.RentalContract.Status == RentalStatus.ACTIVE && x.RentalContract.EndAt > now &&
            FarmAccessQuery.AssignedFarmIds(db, actor).Contains(farmId));

    public async Task<ZoneExpansionEligibility> EligibilityAsync(int actor, int farmId, CancellationToken ct)
    {
        if (!(await RolesAsync(actor, ct)).Contains(RoleNames.FarmOwner) ||
            !await FarmAccessQuery.AssignedFarmIds(db, actor).ContainsAsync(farmId, ct))
            throw AccessDeniedException.OutsideScope();
        var farm = await db.Farms.AsNoTracking().SingleOrDefaultAsync(x => x.Id == farmId, ct)
            ?? throw new NotFoundException("Không tìm thấy trang trại.");
        var owner = await db.Users.AsNoTracking().SingleAsync(x => x.Id == actor, ct);
        var phone = await db.Consultations.AsNoTracking().Where(x => x.OwnerId == actor && x.FarmId == farmId && x.Phone != "")
            .OrderByDescending(x => x.CreatedAt).Select(x => x.Phone).FirstOrDefaultAsync(ct);
        var contracts = farm.IsActive && BoundaryGeometry.Deserialize(farm.BoundaryGeoJson) != null ? await EligibleContracts(actor, farmId, clock.GetUtcNow())
            .OrderBy(x => x.Id).Select(x => new ZoneExpansionContractOption(x.Id, x.RentalContract!.EndAt)).ToArrayAsync(ct) : [];
        return new(farmId, farm.Name, farm.Description, owner.FullName, owner.Email, phone, contracts);
    }

    public async Task<int> CreateAsync(int actor, int farmId, ZoneExpansionRequest input, CancellationToken ct)
    {
        var zoneName = input.ZoneName?.Trim();
        var crop = input.Crop?.Trim();
        var needs = input.Monitoring?.Trim();
        if (zoneName is not { Length: > 0 and <= 150 } || crop is not { Length: > 0 and <= 150 } ||
            needs is not { Length: > 0 and <= 2000 } || input.Notes?.Length > 2000 || input.AreaHa is <= 0 or > 1000000000000m ||
            input.Months < 0 || input.Days < 0 || input.Months == 0 && input.Days == 0)
            throw new BusinessRuleException("Thông tin Zone và thời hạn thuê không hợp lệ.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var eligibility = await EligibilityAsync(actor, farmId, ct);
        await LockFarmAsync(db, farmId, ct);
        var now = clock.GetUtcNow();
        var contract = await EligibleContracts(actor, farmId, now).Include(x => x.RentalContract)
            .SingleOrDefaultAsync(x => x.Id == input.ContractId, ct);
        if (contract is null || !await db.Farms.AnyAsync(x => x.Id == farmId && x.IsActive && x.BoundaryGeoJson != null, ct))
            throw new ConflictException("Chọn hợp đồng chính còn hiệu lực của trang trại.");
        _ = ZoneExpansionTerm.Calculate(SupplementRent.VietnamDate(now), SupplementRent.VietnamDate(contract.RentalContract!.EndAt),
            input.Months, input.Days, 0);
        var phone = string.IsNullOrWhiteSpace(eligibility.Phone) ? input.Phone?.Trim() : eligibility.Phone;
        if (phone is null || phone.Length > 32 || phone.Count(char.IsAsciiDigit) is < 7 or > 15)
            throw new BusinessRuleException("Cần số điện thoại liên hệ hợp lệ.");
        var consultation = new Consultation
        {
            OwnerId = actor, FarmId = farmId, CustomerName = eligibility.Customer, Email = eligibility.Email, Phone = phone,
            FarmLocation = eligibility.Address ?? eligibility.Farm, FarmArea = input.AreaHa, CropType = crop,
            ServiceNeed = "Thuê cho Zone mới", Content = $"{zoneName} · {needs}\n{input.Notes?.Trim()}",
            CreatedAt = now, Status = ConsultationStatus.NEW,
            History = [new ConsultationHistory { Action = ConsultationAction.SUBMITTED, Status = ConsultationStatus.NEW, UserId = actor, CreatedAt = now }]
        };
        var expansion = new RentalZoneExpansion
        {
            Consultation = consultation, Rental = contract, RequestedMonths = input.Months, RequestedDays = input.Days,
            ZoneName = zoneName, CreatedAt = now
        };
        db.Add(expansion);
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Có yêu cầu thuê cho Zone mới", zoneName, now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return expansion.Id;
    }

    internal static Task LockFarmAsync(AppDbContext store, int farmId, CancellationToken ct) =>
        store.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM farms WHERE id = {farmId} FOR UPDATE", ct);

    internal static async Task<RentalZoneExpansion> LockAsync(AppDbContext store, int id, CancellationToken ct)
    {
        await store.Database.ExecuteSqlInterpolatedAsync($"SELECT \"Id\" FROM rental_zone_expansions WHERE \"Id\" = {id} FOR UPDATE", ct);
        var row = await Expansions(store).SingleAsync(x => x.Id == id, ct);
        // The caller may have loaded this entity during authorization, before waiting for the row lock.
        await store.Entry(row).ReloadAsync(ct);
        if (row.Rental.RentalContract is { } contract) await store.Entry(contract).ReloadAsync(ct);
        if (row.Consultation.Farm is { } farm) await store.Entry(farm).ReloadAsync(ct);
        return row;
    }

    internal static RentalContract RequireContract(RentalZoneExpansion x, DateTimeOffset now) =>
        x.Rental.RentalContract is { Status: RentalStatus.ACTIVE } contract && contract.EndAt > now &&
        x.Consultation.Farm?.IsActive == true && contract.OwnerId == x.Consultation.OwnerId && contract.FarmId == x.Consultation.FarmId
            ? contract : throw new ConflictException("Hợp đồng chính đã hết hiệu lực hoặc không còn thuộc trang trại.");

    private async Task<RentalZoneExpansion> AccessAsync(int id, int actor, bool ownerOnly, CancellationToken ct)
    {
        var row = await Expansions(db).SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy yêu cầu thuê cho Zone mới.");
        var roles = await RolesAsync(actor, ct);
        var owner = await FarmAccessQuery.AssignedFarmIds(db, actor).ContainsAsync(row.Consultation.FarmId!.Value, ct) &&
            row.Consultation.OwnerId == actor;
        if (!owner && (ownerOnly || !roles.Contains(RoleNames.FarmAdministrator) &&
            !(roles.Contains(RoleNames.FarmEngineer) && row.Consultation.EngineerId == actor)))
            throw AccessDeniedException.OutsideScope();
        return row;
    }

    public async Task<ZoneExpansionView> GetAsync(int id, int actor, CancellationToken ct)
    {
        var x = await AccessAsync(id, actor, false, ct);
        var farm = x.Consultation.Farm!;
        var zones = await db.Zones.AsNoTracking().Where(z => z.FarmId == farm.Id && z.Id != x.ZoneId)
            .Where(z => !db.Set<RentalZoneExpansion>().Any(p => p.ZoneId == z.Id && p.ActivatedAt == null))
            .OrderBy(z => z.Id).Select(z => new ZoneExpansionReferenceZone(z.Id, z.Name, BoundaryGeometry.Deserialize(z.BoundaryGeoJson))).ToArrayAsync(ct);
        var job = await db.InstallationRequests.Where(r => r.ProposalId == x.ProposalId && x.ProposalId != null)
            .Select(r => new { RequestId = r.Id, JobId = db.InstallationJobs.Where(j => j.InstallationRequestId == r.Id).Select(j => (int?)j.Id).FirstOrDefault() })
            .SingleOrDefaultAsync(ct);
        var latest = await db.Set<RentalZoneExpansionQuote>().AsNoTracking().Where(q => q.ExpansionId == id &&
            !db.Set<RentalZoneExpansionQuote>().Any(n => n.ExpansionId == id && n.Kind == q.Kind && n.Version > q.Version))
            .Select(q => new { q.Kind, q.Version, q.Sha256, q.ExpiresAt, q.AmountVnd, q.AcceptedAt, q.PublishedAt, q.SnapshotJson,
                Terms = q.Kind == ZoneExpansionQuoteKind.Final ? db.Set<RentalTermsVersion>().Where(t => t.Id == q.TermsVersionId).Select(t => t.Terms).FirstOrDefault() : null })
            .ToArrayAsync(ct);
        ZoneExpansionQuoteView? View(ZoneExpansionQuoteKind kind) => latest.SingleOrDefault(q => q.Kind == kind) is { } q
            ? new(q.Version, q.Sha256, q.ExpiresAt, q.AmountVnd, q.AcceptedAt, q.PublishedAt,
                JsonSerializer.Deserialize<ZoneExpansionQuoteSnapshot>(q.SnapshotJson, Json)!, q.Terms,
                q.Terms is not null && RentalTermsContent.RequiresReview(q.Terms)) : null;
        return new(id, x.ConsultationId, x.ElectronicRentalId, x.ProposalId, job?.JobId, job?.RequestId,
            farm.Id, farm.Name, farm.Description, x.Rental.RentalContract!.EndAt, BoundaryGeometry.Deserialize(farm.BoundaryGeoJson), zones, x.ZoneName,
            x.Consultation.CropType, x.Consultation.FarmArea, x.RequestedMonths, x.RequestedDays, x.Status.ToString(), x.Note,
            View(ZoneExpansionQuoteKind.Estimate), View(ZoneExpansionQuoteKind.Final), x.Consultation.OwnerId == actor);
    }

    public async Task<ZoneExpansionView?> ForConsultationAsync(int id, int actor, CancellationToken ct) =>
        await db.Set<RentalZoneExpansion>().Where(x => x.ConsultationId == id).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct) is int expansion
            ? await GetAsync(expansion, actor, ct) : null;

    public async Task<ZoneExpansionListItem[]> ListAsync(int actor, int? farmId, int? contractId, CancellationToken ct)
    {
        if (farmId is null && contractId is null) throw new BusinessRuleException("Chọn trang trại hoặc hợp đồng.");
        var admin = (await RolesAsync(actor, ct)).Contains(RoleNames.FarmAdministrator);
        var farms = FarmAccessQuery.AssignedFarmIds(db, actor);
        return await db.Set<RentalZoneExpansion>().Where(x => (admin || x.Consultation.OwnerId == actor &&
            farms.Contains(x.Consultation.FarmId!.Value)) && (farmId == null || x.Consultation.FarmId == farmId) &&
            (contractId == null || x.ElectronicRentalId == contractId)).OrderByDescending(x => x.Id)
            .Select(x => new ZoneExpansionListItem(x.Id, x.ZoneName, x.Status.ToString(), x.ActivatedAt)).ToArrayAsync(ct);
    }

    internal static string Hash(string json) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    internal static ZoneExpansionQuoteSnapshot ReadQuote(RentalZoneExpansionQuote quote) =>
        JsonSerializer.Deserialize<ZoneExpansionQuoteSnapshot>(quote.SnapshotJson, Json)!;

    internal static async Task ValidateBoundaryAsync(AppDbContext store, RentalZoneExpansion x, BoundaryPolygon? boundary,
        CancellationToken ct)
    {
        var farmId = x.Consultation.FarmId!.Value;
        await LockFarmAsync(store, farmId, ct);
        var parent = BoundaryGeometry.Deserialize(await store.Farms.Where(f => f.Id == farmId).Select(f => f.BoundaryGeoJson).SingleAsync(ct));
        if (parent is null || boundary is null) throw new ConflictException("Cần ranh giới trang trại và Zone mới.");
        BoundaryGeometry.EnsureInside(boundary, parent);
        var zones = await store.Zones.Where(z => z.FarmId == farmId && z.Id != x.ZoneId && z.BoundaryGeoJson != null)
            .Select(z => z.BoundaryGeoJson).ToArrayAsync(ct);
        var drafts = await store.Set<RentalZoneExpansion>().Where(other => other.Id != x.Id && other.ZoneId == null &&
                other.Consultation.FarmId == farmId && other.Status == ZoneExpansionStatus.EstimatedQuote)
            .Select(other => other.Proposal!.SourceReportId)
            .ToArrayAsync(ct);
        var surveys = await store.Set<OnlineConsultationReport>().Where(r => drafts.Contains(r.Id)).Select(r => r.ContentJson).ToArrayAsync(ct);
        if (zones.Select(BoundaryGeometry.Deserialize).Concat(surveys.Select(json =>
                JsonSerializer.Deserialize<OnlineReportContent>(json, Json)?.Zones.SingleOrDefault()?.Boundary))
            .Any(other => BoundaryGeometry.InteriorsOverlap(boundary, other)))
            throw new ConflictException("Ranh giới Zone mới chồng lấn Zone đã có hoặc đang được giữ.");
    }
}
