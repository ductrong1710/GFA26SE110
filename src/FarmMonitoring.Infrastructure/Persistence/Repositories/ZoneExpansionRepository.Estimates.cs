using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.CropFlex;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ZoneExpansionRepository
{
    internal static async Task<RentalZoneExpansion?> ForProposalAsync(AppDbContext store, int? proposalId, CancellationToken ct)
    {
        if (proposalId is not int proposal) return null;
        return await Expansions(store).SingleOrDefaultAsync(x => x.ProposalId == proposal, ct);
    }

    internal static async Task RequireInstallationAsync(AppDbContext store, RentalZoneExpansion row, DateTimeOffset now, CancellationToken ct)
    {
        var contract = RequireContract(row, now);
        if (row.Status != ZoneExpansionStatus.Installation || row.ZoneId == null || row.ProposalId == null ||
            !await FarmAccessQuery.AssignedFarmIds(store, contract.OwnerId).ContainsAsync(contract.FarmId, ct) ||
            !await store.Zones.AnyAsync(z => z.Id == row.ZoneId && z.FarmId == contract.FarmId, ct) ||
            !await store.Set<RentalZoneExpansionQuote>().Where(q => q.ExpansionId == row.Id && q.Kind == ZoneExpansionQuoteKind.Estimate)
                .OrderByDescending(q => q.Version).Take(1).AnyAsync(q => q.AcceptedAt != null && q.AcceptedById == contract.OwnerId &&
                    q.ProposalId == row.ProposalId && store.Set<RentalStockHold>().Any(h => h.Id == q.HoldId &&
                        h.DeviceProposalId == row.ProposalId && h.Status == RentalStockHoldStatus.Confirmed), ct))
            throw new ConflictException("Cần báo giá dự kiến đã xác nhận và giữ kho hợp lệ cho Zone mới.");
    }

    internal static ZoneCropFlexSnapshot? RepriceCropFlex(ZoneCropFlexSnapshot? prior, long rent)
    {
        if (prior is null || prior.PackageCode == "NONE") return null;
        var plan = new CropFlexTerms(prior.PackageRateBps, prior.SupportRateBps, prior.SupportMultiplier);
        var enrollment = CropFlexCalculator.Enrollment(rent, plan);
        return prior with { RentalBaseVnd = rent, EnrollmentFeeVnd = enrollment.PackageFee,
            SupportLimitVnd = enrollment.SupportLimit, ZoneTotalVnd = enrollment.ZoneTotal };
    }

    internal static async Task CreateEstimateAsync(AppDbContext store, RentalZoneExpansion expansion, DeviceProposal proposal,
        ApprovedRentalZone zone, BoundaryPolygon? boundary, DateTimeOffset now, CancellationToken ct)
    {
        var contract = RequireContract(expansion, now);
        if (expansion.Status is not (ZoneExpansionStatus.Survey or ZoneExpansionStatus.QuoteClosed) || expansion.ZoneId != null)
            throw new ConflictException("Hồ sơ Zone mới chưa thể lập lại báo giá dự kiến.");
        await ValidateBoundaryAsync(store, expansion, boundary, ct);
        if (await store.Zones.AnyAsync(z => z.FarmId == contract.FarmId && z.Name == zone.Name, ct))
            throw new ConflictException("Tên Zone mới đã được sử dụng.");
        var start = SupplementRent.VietnamDate(proposal.RequestedInstallationAt > now ? proposal.RequestedInstallationAt.Value : now);
        var term = ZoneExpansionTerm.Calculate(start, SupplementRent.VietnamDate(contract.EndAt),
            expansion.RequestedMonths, expansion.RequestedDays, zone.MonthlyRentalVnd);
        var stock = await RentalStock.HoldAsync(store, proposal, [zone], now, ct);
        var expires = now.AddHours(48);
        stock.ExpiresAt = expires;
        await store.SaveChangesAsync(ct);
        var termsId = await store.Set<RentalTermsVersion>().OrderByDescending(t => t.Id).Select(t => (int?)t.Id).FirstOrDefaultAsync(ct)
            ?? throw new ConflictException("Cần cấu hình điều khoản hợp đồng trước khi lập báo giá.");
        var version = (await store.Set<RentalZoneExpansionQuote>().Where(q => q.ExpansionId == expansion.Id && q.Kind == ZoneExpansionQuoteKind.Estimate)
            .MaxAsync(q => (int?)q.Version, ct) ?? 0) + 1;
        var snapshot = new ZoneExpansionQuoteSnapshot(term, RepriceCropFlex(zone.CropFlex, term.Price.AmountVnd),
            zone.Devices.Select(d => d with { TermTotalVnd = SupplementRent.Calculate(term.Start, term.End, d.Snapshot.MonthlyRentVnd!.Value * d.Snapshot.Quantity).AmountVnd }).ToArray(), expansion.RequestedMonths, expansion.RequestedDays, zone.Name);
        var json = JsonSerializer.Serialize(snapshot, Json);
        store.Add(new RentalZoneExpansionQuote
        {
            ExpansionId = expansion.Id, Kind = ZoneExpansionQuoteKind.Estimate, Version = version, ProposalId = proposal.Id,
            HoldId = stock.Id, TermsVersionId = termsId, RentDate = start, ExpiresAt = expires,
            AmountVnd = snapshot.CropFlex?.ZoneTotalVnd ?? term.Price.AmountVnd, SnapshotJson = json, Sha256 = Hash(json)
        });
        expansion.ProposalId = proposal.Id;
        expansion.ZoneName = zone.Name;
        expansion.Status = ZoneExpansionStatus.EstimatedQuote;
        expansion.Note = null;
        await WorkflowNotifications.AddForUserAsync(store, contract.OwnerId, "Có báo giá dự kiến cho Zone mới",
            $"Yêu cầu B13 #{expansion.Id}. Báo giá có hiệu lực 48 giờ.", now, ct);
    }

    public async Task RenewAsync(int id, int actor, CancellationToken ct)
    {
        if (!(await RolesAsync(actor, ct)).Contains(RoleNames.FarmAdministrator)) throw AccessDeniedException.OutsideScope();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockAsync(db, id, ct);
        var proposal = await db.DeviceProposals.Include(x => x.Lines).SingleOrDefaultAsync(p => p.Id == row.ProposalId, ct)
            ?? throw new ConflictException("Chưa có phương án đã duyệt.");
        var zone = JsonSerializer.Deserialize<ApprovedRentalZone[]>(proposal.ApprovedRentalZonesJson!, Json)!.Single();
        var ids = zone.Devices.Select(d => d.Snapshot.PublicContentId).ToArray();
        var catalog = await db.PublicContent.AsNoTracking().Where(p => ids.Contains(p.Id) && p.Kind == PublicContentKind.DEVICE &&
            p.Published && p.AllowRental && p.Available && p.EstimatedMonthlyRentVnd > 0).ToDictionaryAsync(p => p.Id, ct);
        var devices = zone.Devices.Select(d =>
        {
            var snapshot = d.Snapshot;
            if (snapshot.PublicContentId is not int id || !catalog.TryGetValue(id, out var product) ||
                snapshot.InventoryDeviceTypeId != product.InventoryDeviceTypeId)
                throw new ConflictException("Thiết bị trong báo giá cũ không còn được công khai cho thuê đúng SKU.");
            return d with { Snapshot = snapshot with { MonthlyRentVnd = product.EstimatedMonthlyRentVnd, PriceRevision = product.Revision } };
        }).ToArray();
        zone = zone with { Devices = devices, MonthlyRentalVnd = devices.Sum(d => d.Snapshot.MonthlyRentVnd!.Value * d.Snapshot.Quantity) };
        var survey = await db.Set<OnlineConsultationReport>().SingleAsync(x => x.Id == proposal.SourceReportId, ct);
        await CreateEstimateAsync(db, row, proposal, zone, ConsultationRepository.ReadContent(survey).Zones.Single().Boundary,
            clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static Task<RentalZoneExpansionQuote?> LatestAsync(AppDbContext store, int id, ZoneExpansionQuoteKind kind, CancellationToken ct) =>
        store.Set<RentalZoneExpansionQuote>().Where(q => q.ExpansionId == id && q.Kind == kind)
            .OrderByDescending(q => q.Version).FirstOrDefaultAsync(ct);

    public async Task DecideAsync(int id, int actor, ZoneExpansionDecision input, bool final, CancellationToken ct)
    {
        await AccessAsync(id, actor, true, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockAsync(db, id, ct);
        var now = clock.GetUtcNow();
        var contract = RequireContract(row, now);
        var kind = final ? ZoneExpansionQuoteKind.Final : ZoneExpansionQuoteKind.Estimate;
        var quote = await LatestAsync(db, id, kind, ct);
        if (quote is null || quote.Version != input.Version || !string.Equals(quote.Sha256, input.Sha256, StringComparison.Ordinal))
            throw new ConflictException("Báo giá đã thay đổi.");
        if (input.Accepted && quote.AcceptedById == actor && (final || row.ZoneId != null))
        {
            await tx.CommitAsync(ct);
            return;
        }
        if (quote.ExpiresAt <= now || quote.AcceptedAt != null ||
            (final ? row.Status != ZoneExpansionStatus.FinalQuote || !input.Accepted : row.Status != ZoneExpansionStatus.EstimatedQuote))
            throw new ConflictException("Báo giá đã hết hiệu lực hoặc đã xử lý.");
        if (final)
        {
            await RequireAcceptedAsync(db, row, ct);
            if (quote.AcceptanceId != row.AcceptanceId) throw new ConflictException("Lượt nghiệm thu đã thay đổi.");
            row.Status = ZoneExpansionStatus.AwaitingPayment;
        }
        else
        {
            var hold = await db.Set<RentalStockHold>().Include(x => x.Lines).SingleAsync(x => x.Id == quote.HoldId, ct);
            if (hold.Status != RentalStockHoldStatus.Temporary || hold.ExpiresAt <= now)
                throw new ConflictException("Lượt giữ kho đã hết hiệu lực.");
            if (!input.Accepted)
            {
                await RentalStock.LockTypesAsync(db, hold.Lines.Select(l => l.InventoryDeviceTypeId).ToArray(), ct);
                quote.Consent = "Khách hàng từ chối báo giá dự kiến.";
                ReleaseHold(hold, now, "Khách hàng từ chối báo giá dự kiến.");
                row.Status = ZoneExpansionStatus.QuoteClosed;
                row.Note = hold.ReleaseReason;
                await NotifyAdminAsync(db, row, now, ct);
            }
            else
            {
                var proposal = await db.DeviceProposals.SingleAsync(p => p.Id == quote.ProposalId && p.Id == row.ProposalId, ct);
                var report = await db.Set<OnlineConsultationReport>().SingleAsync(r => r.Id == proposal.SourceReportId, ct);
                var survey = ConsultationRepository.ReadContent(report).Zones.Single();
                await ValidateBoundaryAsync(db, row, survey.Boundary, ct);
                if (await db.Zones.AnyAsync(z => z.FarmId == contract.FarmId && z.Name == survey.Name, ct))
                    throw new ConflictException("Tên Zone mới đã được sử dụng.");
                var operational = new Zone { FarmId = contract.FarmId, Name = survey.Name, Description = survey.Crop,
                    BoundaryGeoJson = BoundaryGeometry.Serialize(survey.Boundary), CreatedAt = now };
                (operational.CenterLatitude, operational.CenterLongitude) = BoundaryGeometry.Center(survey.Boundary!);
                db.Zones.Add(operational);
                row.Zone = operational;
                await db.SaveChangesAsync(ct);
                var scope = JsonSerializer.Deserialize<ApprovedRentalZone[]>(proposal.ApprovedRentalZonesJson!, Json)!.Single();
                hold.Status = RentalStockHoldStatus.Confirmed;
                hold.ConfirmedAt = now;
                hold.ExpiresAt = null;
                db.InstallationRequests.Add(new InstallationRequest
                {
                    ProposalId = proposal.Id, FarmId = contract.FarmId, OwnerId = actor,
                    SubmittedByUserId = actor, SubmittedAt = now, Status = InstallationRequestStatus.APPROVED,
                    SurveyZoneLinksJson = JsonSerializer.Serialize(new Dictionary<int, int> { [scope.SurveyZoneId] = operational.Id }, Json)
                });
                row.Status = ZoneExpansionStatus.Installation;
                await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Có yêu cầu lắp đặt Zone mới",
                    $"Yêu cầu B13 #{row.Id} đã xác nhận báo giá dự kiến.", now, ct);
            }
        }
        if (input.Accepted)
        {
            quote.AcceptedAt = now;
            quote.AcceptedById = actor;
            quote.Consent = final ? ConsentFinal : ConsentEstimate;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static void ReleaseHold(RentalStockHold hold, DateTimeOffset now, string reason)
    {
        hold.Status = RentalStockHoldStatus.Released;
        hold.ReleasedAt = now;
        hold.ReleaseReason = reason;
    }

    private static Task NotifyAdminAsync(AppDbContext store, RentalZoneExpansion row, DateTimeOffset now, CancellationToken ct) =>
        WorkflowNotifications.AddForRoleAsync(store, RoleNames.FarmAdministrator, "Cần xử lý yêu cầu thuê cho Zone mới",
            $"Yêu cầu B13 #{row.Id} · {row.Note}", now, ct);

    internal async Task ExpireAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var candidates = await db.Set<RentalZoneExpansion>().AsNoTracking()
            .Where(e => e.Status != ZoneExpansionStatus.Activated && e.Status != ZoneExpansionStatus.Exception &&
                e.Status != ZoneExpansionStatus.ContractExpired &&
                (e.Rental.RentalContract!.EndAt <= now || e.Rental.RentalContract.Status != RentalStatus.ACTIVE ||
                 e.Status == ZoneExpansionStatus.EstimatedQuote && db.Set<RentalZoneExpansionQuote>().Any(q => q.ExpansionId == e.Id &&
                    q.Kind == ZoneExpansionQuoteKind.Estimate && q.AcceptedAt == null && q.ExpiresAt <= now &&
                    !db.Set<RentalZoneExpansionQuote>().Any(n => n.ExpansionId == e.Id && n.Kind == q.Kind && n.Version > q.Version))))
            .OrderBy(e => e.Id).Select(e => e.Id).Take(50).ToArrayAsync(ct);
        foreach (var id in candidates)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var row = await LockAsync(db, id, ct);
            var quote = await LatestAsync(db, id, ZoneExpansionQuoteKind.Estimate, ct);
            var ended = row.Rental.RentalContract is not { Status: RentalStatus.ACTIVE } contract || contract.EndAt <= now;
            var timedOut = row.Status == ZoneExpansionStatus.EstimatedQuote && quote is { AcceptedAt: null } && quote.ExpiresAt <= now;
            if ((ended || timedOut) && row.Status is not (ZoneExpansionStatus.Activated or ZoneExpansionStatus.Exception or ZoneExpansionStatus.ContractExpired))
            {
                var issued = row.ProposalId is int proposal && await db.Set<InstallationStockSerial>().AnyAsync(s =>
                    s.Report.Hold.DeviceProposalId == proposal && s.Report.Status == InstallationStockReportStatus.Approved, ct);
                if (quote?.HoldId is int holdId && !issued)
                {
                    var hold = await db.Set<RentalStockHold>().SingleAsync(x => x.Id == holdId, ct);
                    if (hold.Status != RentalStockHoldStatus.Released)
                    {
                        await RentalStock.LockTypesAsync(db, await db.Set<RentalStockHoldLine>().Where(l => l.HoldId == holdId)
                            .Select(l => l.InventoryDeviceTypeId).ToArrayAsync(ct), ct);
                        if (ended)
                        {
                            await db.Set<InstallationStockSerial>().Where(s => s.Report.HoldId == holdId &&
                                    s.Report.Status != InstallationStockReportStatus.Approved && s.ReleasedAt == null &&
                                    s.Device.Status == InventoryDeviceStatus.Available)
                                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ReleasedAt, now), ct);
                            await db.Set<InstallationStockReport>().Where(s => s.HoldId == holdId &&
                                    (s.Status == InstallationStockReportStatus.Draft || s.Status == InstallationStockReportStatus.Pending))
                                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, InstallationStockReportStatus.Discarded)
                                    .SetProperty(x => x.ReviewReason, "Hợp đồng chính đã hết hiệu lực."), ct);
                        }
                        ReleaseHold(hold, now, ended ? "Hợp đồng chính đã hết hiệu lực." : "Hết thời hạn xác nhận 48 giờ.");
                    }
                }
                row.Status = ended ? issued ? ZoneExpansionStatus.Exception : ZoneExpansionStatus.ContractExpired : ZoneExpansionStatus.QuoteClosed;
                row.Note = issued ? "Hợp đồng đã hết hạn sau khi xuất kho. Cần xử lý thu hồi thiết bị thực tế."
                    : ended ? "Hợp đồng chính đã hết hiệu lực." : "Hết thời hạn xác nhận báo giá dự kiến 48 giờ.";
                await NotifyAdminAsync(db, row, now, ct);
                await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
            db.ChangeTracker.Clear();
        }
    }
}
