using System.Net.Mail;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class InstallationDossierRepository
{
    private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web);

    public async Task<PaidDossierView> PaidAsync(int id, int actor, CancellationToken ct)
    {
        await RequireRoleAsync(actor, RoleNames.FarmAdministrator, ct);
        var proposal = await db.DeviceProposals.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy phương án thuê.");
        var consultation = await db.Consultations.AsNoTracking().SingleAsync(x => x.Id == proposal.ConsultationId, ct);
        var installation = await db.InstallationRequests.AsNoTracking().SingleOrDefaultAsync(x => x.ProposalId == id, ct);
        var (survey, zones, payment) = await PaidSourcesAsync(proposal, installation, ct);
        var email = Normalize(consultation.Email);
        var owner = await customers.FindOwnerAsync(consultation.OwnerId, email, ct);
        var accountStatus = owner is null ? consultation.OwnerId.HasValue || email is null ? "BLOCKED" : "NEW"
            : DossierCustomerProvisioner.IsEligible(owner) ? "EXISTING" : "BLOCKED";
        return new(id, proposal.Revision, installation is null ? "WAITING_CONFIRMATION" : "CONFIRMED",
            installation?.Id, consultation.CustomerName, owner?.Email ?? consultation.Email, consultation.Phone,
            accountStatus, installation?.FarmId, survey, zones, proposal.RequestedInstallationAt, payment);
    }

    public Task<DossierDecision> ConfirmPaidAsync(int id, int actor, ConfirmPaidDossier request, DateTimeOffset now, CancellationToken ct) =>
        ConfirmPaidCoreAsync(id, actor, request, now, ct);

    internal Task<DossierDecision> ConfirmVerifiedDepositAsync(int id, int revision, DateTimeOffset now, CancellationToken ct) =>
        ConfirmPaidCoreAsync(id, null, new ConfirmPaidDossier(revision), now, ct);

    private async Task<DossierDecision> ConfirmPaidCoreAsync(int id, int? actor, ConfirmPaidDossier request, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (actor is int admin) await LockActorAsync(admin, RoleNames.FarmAdministrator, ct);
        var (proposal, consultation) = await LockProposalAsync(id, request.ExpectedRevision, ct);
        var prior = await db.InstallationRequests.SingleOrDefaultAsync(x => x.ProposalId == id, ct);
        if (prior?.SurveyZoneLinksJson is not null)
        {
            var existing = await ElectronicRentalFlow.EnsureAsync(db, proposal, now, ct);
            if (existing is not null) existing.RequestId ??= prior.Id;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new(id, proposal.Status.ToString(), prior.Id);
        }
        var (survey, zones, _) = await PaidSourcesAsync(proposal, null, ct);
        var electronic = await ElectronicRentalFlow.EnsureAsync(db, proposal, now, ct)
            ?? throw new ConflictException("Chưa đủ dữ liệu tạo hồ sơ hợp đồng điện tử.");
        if (await db.InstallationRequests.AnyAsync(x => x.Proposal.ConsultationId == consultation.Id &&
            x.Status != InstallationRequestStatus.RETURNED, ct))
            throw new ConflictException("Hồ sơ tư vấn đã có yêu cầu lắp đặt.");
        var owner = await ResolveOwnerAsync(consultation, now, ct);
        var farm = await CreateFarmAsync(owner, survey, now, ct);
        var links = await CreateZonesAsync(farm, survey, zones, now, ct);
        consultation.Owner = owner;
        consultation.Farm = farm;
        History(consultation, actor, ConsultationAction.CUSTOMER_BOUND, actor is null ? "Hệ thống đã liên kết tài khoản và nông trại lắp đặt." : "Đã xác nhận tài khoản và nông trại lắp đặt.", now);
        History(consultation, actor, ConsultationAction.INSTALLATION_APPROVED, actor is null ? "Hệ thống tự xác nhận hồ sơ lắp đặt từ thanh toán PayOS." : "Đã xác nhận hồ sơ lắp đặt từ thanh toán PayOS.", now);
        var installation = new InstallationRequest
        {
            ProposalId = id, Owner = owner, Farm = farm, SubmittedByUserId = actor, SubmittedAt = now,
            Status = InstallationRequestStatus.APPROVED, ReviewedByUserId = actor, ReviewedAt = now,
            SurveyZoneLinksJson = JsonSerializer.Serialize(links, SnapshotJson)
        };
        db.InstallationRequests.Add(installation);
        electronic.Request = installation;
        proposal.Status = ProposalStatus.SUBMITTED;
        await db.SaveChangesAsync(ct);
        await WorkflowNotifications.AddForUserAsync(db, owner.Id, "Bổ sung thông tin bên thuê",
            $"Mở hồ sơ HĐ-{electronic.Id} tại /app/rental-contracts/electronic/{electronic.Id}.", now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(id, proposal.Status.ToString(), installation.Id);
    }

    private static IQueryable<DeviceProposal> CurrentPaidPlans(AppDbContext db, ProposalStatus status) =>
        db.DeviceProposals.AsNoTracking().Where(p => p.Status == status && p.SourceReportId != null &&
            p.ApprovedRentalZonesJson != null && !db.DeviceProposals.Any(x =>
                x.ConsultationId == p.ConsultationId && x.Revision > p.Revision));

    private static IQueryable<OnlineConsultationReport> ApprovedSources(AppDbContext db) =>
        db.Set<OnlineConsultationReport>().AsNoTracking().Where(x => x.Status == OnlineReportStatus.Approved);

    private static IQueryable<PayOsTransaction> BlockingDeposits(AppDbContext db) =>
        db.Set<PayOsTransaction>().Where(x => x.Status == "RECONCILIATION_REQUIRED" || x.Status == "PENDING" || x.Status == "CREATING");

    internal sealed class VerifiedDeposit
    {
        public int? ProposalId { get; init; }
        public long OrderCode { get; init; }
        public DateTimeOffset? PaidAt { get; init; }
        public long RentalVnd { get; init; }
        public long DepositVnd { get; init; }
        public long CropFlexFeeVnd { get; init; }
        public long AmountVnd { get; init; }
        public long RemainingVnd { get; init; }
    }

    internal static IQueryable<VerifiedDeposit> VerifiedDeposits(AppDbContext db) =>
        from payment in db.Set<PayOsTransaction>().AsNoTracking()
        join hold in db.Set<RentalStockHold>() on payment.RentalStockHoldId equals (int?)hold.Id
        join deposit in db.Set<RentalDeposit>() on hold.Id equals deposit.HoldId
        where payment.RentalProposalId == hold.DeviceProposalId && payment.PaymentType == "RENTAL_DEPOSIT" &&
            payment.Status == "SUCCEEDED" && payment.PaidAt != null && payment.VerifiedAt != null &&
            hold.Status == RentalStockHoldStatus.Confirmed && payment.AmountVnd == deposit.InitialPaymentVnd &&
            payment.ProviderAmountVnd == payment.AmountVnd
        select new VerifiedDeposit
        {
            ProposalId = payment.RentalProposalId, OrderCode = payment.OrderCode, PaidAt = payment.PaidAt,
            RentalVnd = deposit.RentalVnd, DepositVnd = deposit.DepositVnd, CropFlexFeeVnd = deposit.CropFlexFeeVnd,
            AmountVnd = payment.AmountVnd, RemainingVnd = deposit.RemainingVnd
        };

    internal static IQueryable<DeviceProposal> PendingPaidPlans(AppDbContext db)
    {
        var approved = ApprovedSources(db);
        var blocked = BlockingDeposits(db);
        var superseded = ConsultationRepository.SupersededPayments(db);
        var deposits = VerifiedDeposits(db);
        return CurrentPaidPlans(db, ProposalStatus.DEPOSIT_CONFIRMED).Where(p =>
            approved.Any(r => r.Id == p.SourceReportId && r.ConsultationId == p.ConsultationId && r.Revision == p.SourceReportRevision) &&
            !blocked.Any(x => x.RentalProposalId == p.Id) &&
            !superseded.Any(x => x.RentalProposal!.ConsultationId == p.ConsultationId) &&
            deposits.Count(x => x.ProposalId == p.Id) == 1 &&
            !db.InstallationRequests.Any(x => x.ProposalId == p.Id || x.ProposalId != null &&
                x.Proposal.ConsultationId == p.ConsultationId && x.Status != InstallationRequestStatus.RETURNED));
    }

    private async Task<(OnlineReportContent Survey, ApprovedRentalZone[] Zones, DossierPayment Payment)> PaidSourcesAsync(
        DeviceProposal proposal, InstallationRequest? installation, CancellationToken ct)
    {
        var status = installation?.SurveyZoneLinksJson is not null ? ProposalStatus.SUBMITTED : ProposalStatus.DEPOSIT_CONFIRMED;
        if (!await CurrentPaidPlans(db, status).AnyAsync(x => x.Id == proposal.Id, ct))
            throw new ConflictException("Phương án hiện hành chưa đủ điều kiện mở hồ sơ lắp đặt.");
        var report = await ApprovedSources(db).SingleOrDefaultAsync(x =>
            x.Id == proposal.SourceReportId && x.ConsultationId == proposal.ConsultationId && x.Revision == proposal.SourceReportRevision, ct)
            ?? throw new ConflictException("Báo cáo khảo sát nguồn chưa được duyệt.");
        if (await BlockingDeposits(db).AnyAsync(x => x.RentalProposalId == proposal.Id, ct) ||
            await ConsultationRepository.SupersededPayments(db).AnyAsync(x => x.RentalProposal!.ConsultationId == proposal.ConsultationId, ct))
            throw new ConflictException("Cần đối soát giao dịch đặt cọc trước khi xác nhận hồ sơ.");
        var payments = await VerifiedDeposits(db).Where(x => x.ProposalId == proposal.Id).OrderBy(x => x.OrderCode).Take(2).ToArrayAsync(ct);
        if (payments.Length != 1) throw new ConflictException("Cần một giao dịch PayOS đã xác nhận và giữ kho hợp lệ.");
        var paid = payments[0];
        var survey = ConsultationRepository.ReadContent(report);
        var zones = JsonSerializer.Deserialize<ApprovedRentalZone[]>(proposal.ApprovedRentalZonesJson!, SnapshotJson)!;
        return (survey, zones, new(paid.OrderCode.ToString(), paid.PaidAt!.Value, paid.RentalVnd,
            paid.DepositVnd, paid.CropFlexFeeVnd, paid.AmountVnd, paid.RemainingVnd, "Confirmed"));
    }

    private async Task<User> ResolveOwnerAsync(Consultation consultation, DateTimeOffset now, CancellationToken ct)
    {
        var email = Normalize(consultation.Email);
        var name = consultation.CustomerName.Trim();
        var owner = consultation.OwnerId.HasValue
            ? await customers.FindOwnerAsync(consultation.OwnerId, null, ct)
            : email is not null && name.Length is > 0 and <= 150
                ? await customers.FindOrCreateOwnerAsync(email, name, now, ct)
                : throw new BusinessRuleException("Cần tên và email khách hàng hợp lệ để cấp tài khoản.");
        if (owner is null) throw new BusinessRuleException("Tài khoản khách hàng đã liên kết không còn hợp lệ.");
        if (owner.Id > 0)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM users WHERE id = {owner.Id} FOR UPDATE", ct);
            if (!await db.Users.AnyAsync(x => x.Id == owner.Id && x.IsActive && x.UserRoles.Count == 1 &&
                x.UserRoles.Any(r => r.Role.Name == RoleNames.FarmOwner), ct))
                throw new BusinessRuleException("Tài khoản khách hàng không đủ điều kiện liên kết.");
        }
        return owner;
    }

    private async Task<Farm> CreateFarmAsync(User owner, OnlineReportContent survey, DateTimeOffset now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(survey.FarmName) || survey.FarmName.Length > 150)
            throw new BusinessRuleException("Tên nông trại trong báo cáo không hợp lệ.");
        var created = new Farm
        {
            Name = survey.FarmName, Description = survey.Address, BoundaryGeoJson = BoundaryGeometry.Serialize(survey.Boundary),
            Latitude = (decimal?)survey.Latitude, Longitude = (decimal?)survey.Longitude, IsActive = false, CreatedAt = now
        };
        db.UserFarms.Add(new UserFarm { User = owner, Farm = created, CreatedAt = now });
        await db.SaveChangesAsync(ct);
        return created;
    }

    private async Task<Dictionary<int, int>> CreateZonesAsync(Farm farm, OnlineReportContent survey, ApprovedRentalZone[] zones,
        DateTimeOffset now, CancellationToken ct)
    {
        var mapped = new Dictionary<int, Zone>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in zones)
        {
            var surveyed = survey.Zones.Single(x => x.Key == source.SourceZoneKey);
            var name = surveyed.Name.Trim();
            if (name.Length is 0 or > 150 || !names.Add(name))
                throw new ConflictException($"Tên Zone '{name}' trong báo cáo đã duyệt không hợp lệ hoặc bị trùng.");
            BoundaryGeometry.EnsureInside(surveyed.Boundary, survey.Boundary);
            var zone = new Zone
            {
                FarmId = farm.Id, Name = name, BoundaryGeoJson = BoundaryGeometry.Serialize(surveyed.Boundary), CreatedAt = now,
                Description = string.Join("\n", new[] { surveyed.Crop, surveyed.DeclaredAreaHa is decimal area ? $"{area} ha" : null,
                    surveyed.Description, surveyed.Terrain, surveyed.Growth, surveyed.CropCondition, surveyed.Power, surveyed.PowerNotes,
                    surveyed.OtherMonitoring, surveyed.Problem, surveyed.Reason, surveyed.ToVerify, surveyed.Notes }
                    .Concat(surveyed.Monitoring ?? []).Where(x => !string.IsNullOrWhiteSpace(x)))
            };
            if (surveyed.Boundary is { } boundary)
                (zone.CenterLatitude, zone.CenterLongitude) = BoundaryGeometry.Center(boundary);
            db.Zones.Add(zone);
            mapped.Add(source.SurveyZoneId, zone);
        }
        await db.SaveChangesAsync(ct);
        return mapped.ToDictionary(x => x.Key, x => x.Value.Id);
    }

    private static string? Normalize(string? email) =>
        email?.Trim().ToLowerInvariant() is { Length: <= 255 } value && MailAddress.TryCreate(value, out var address) &&
        address.Address == value ? value : null;
}
