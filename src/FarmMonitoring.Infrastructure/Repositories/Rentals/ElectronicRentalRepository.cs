using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ElectronicRentalRepository(AppDbContext db, TimeProvider clock)
{
    public const string Consent = "Tôi xác nhận đã đọc, hiểu và đồng ý với toàn bộ nội dung và điều khoản của hợp đồng thuê thiết bị.";
    public sealed record TermsInput(string Company, string Address, string TaxId, string Representative, string Contact, string Terms);
    public sealed record Confirmation(int Version, string Sha256, bool Agreed);
    public sealed record SurveyZoneSnapshot(Guid Key, string? Crop, decimal? DeclaredAreaHa, double? PolygonAreaM2);
    public sealed record Snapshot(string FarmName, string Address, string CustomerName, string? Email,
        ApprovedRentalZone[] Zones, SurveyZoneSnapshot[] SurveyZones, ApprovedRentalFarm? FarmEquipment = null);
    public sealed record DocumentInfo(int Version, int TermsVersionId, string Sha256, DateTimeOffset PublishedAt, DateTimeOffset? AcceptedAt);
    public sealed record ZonePeriod(int SurveyZoneId, DateTimeOffset StartsAt, DateTimeOffset EndsAt, DateTimeOffset[] MaintenanceDates);
    public sealed record View(int Id, int ProposalId, int? RequestId, int? JobId, int? AcceptanceId, Snapshot Snapshot,
        long RentalVnd, long DepositVnd, long CropFlexVnd, long BalanceVnd, string Status, bool Admin,
        bool CanPublish, bool CanConfirm, bool CanCheckout, DocumentInfo? Document, DateTimeOffset? BalanceVerifiedAt,
        DateTimeOffset? ActivatedAt, DateTimeOffset? WarrantyEndsAt, ZonePeriod[] ZonePeriods);
    private sealed record Actor(int Id, bool Admin);

    private async Task<Actor> ActorAsync(int id, CancellationToken ct)
    {
        var roles = await db.Users.Where(x => x.Id == id && x.IsActive).SelectMany(x => x.UserRoles.Select(r => r.Role.Name)).ToArrayAsync(ct);
        if (roles.Contains(RoleNames.FarmAdministrator)) return new(id, true);
        if (roles.Contains(RoleNames.FarmOwner)) return new(id, false);
        throw AccessDeniedException.OutsideScope();
    }

    private IQueryable<ElectronicRental> Scope(Actor actor) => db.Set<ElectronicRental>().Where(x =>
        actor.Admin || (x.Request != null && x.Request.OwnerId == actor.Id
            && db.UserFarms.Any(f => f.UserId == actor.Id && f.FarmId == x.Request.FarmId)));

    private async Task<ElectronicRental> AccessAsync(Actor actor, int id, bool write, CancellationToken ct)
    {
        if (write)
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM electronic_rentals WHERE id = {id} FOR UPDATE", ct);
        return await Scope(actor).Include(x => x.Documents).Include(x => x.Request).Include(x => x.Proposal)
            .SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy hợp đồng.");
    }

    public async Task<IReadOnlyList<View>> ListAsync(int user, CancellationToken ct)
    {
        var actor = await ActorAsync(user, ct);
        var rentals = await Scope(actor).AsNoTracking()
            .OrderByDescending(x => x.Id).ToArrayAsync(ct);
        var ids = rentals.Select(x => x.Id).ToArray();
        var documents = await db.Set<RentalDocument>().AsNoTracking().Where(x => ids.Contains(x.ElectronicRentalId))
            .Select(x => new RentalDocument { ElectronicRentalId = x.ElectronicRentalId, Version = x.Version, TermsVersionId = x.TermsVersionId,
                Sha256 = x.Sha256, PublishedAt = x.PublishedAt, AcceptedAt = x.AcceptedAt }).ToArrayAsync(ct);
        var byRental = documents.ToLookup(x => x.ElectronicRentalId);
        foreach (var rental in rentals) rental.Documents = byRental[rental.Id].ToList();
        var requestIds = rentals.Where(x => x.RequestId.HasValue).Select(x => x.RequestId!.Value).ToArray();
        var jobs = await db.InstallationJobs.AsNoTracking().Where(x => requestIds.Contains(x.InstallationRequestId))
            .ToArrayAsync(ct);
        var configured = actor.Admin && await db.Set<RentalTermsVersion>().AnyAsync(ct);
        return rentals.Select(r => ToView(r, actor, jobs.FirstOrDefault(j => j.InstallationRequestId == r.RequestId), configured)).ToArray();
    }

    public async Task<View> GetAsync(int user, int id, CancellationToken ct)
    {
        var actor = await ActorAsync(user, ct);
        var rental = await AccessAsync(actor, id, false, ct);
        await db.Entry(rental).Collection(x => x.Zones).LoadAsync(ct);
        var job = await db.InstallationJobs.AsNoTracking().FirstOrDefaultAsync(x => x.InstallationRequestId == rental.RequestId, ct);
        return ToView(rental, actor, job, actor.Admin && await db.Set<RentalTermsVersion>().AnyAsync(ct));
    }

    public async Task<object> AssignmentAsync(int user, int requestId, CancellationToken ct)
    {
        if (!(await ActorAsync(user, ct)).Admin) throw AccessDeniedException.OutsideScope();
        var request = await db.InstallationRequests.AsNoTracking().SingleOrDefaultAsync(x => x.Id == requestId, ct)
            ?? throw new NotFoundException("Không tìm thấy yêu cầu lắp đặt.");

        if (await ZoneExpansionRepository.ForProposalAsync(db, request.ProposalId, ct) is { } expansion)
        {
            try
            {
                await ZoneExpansionRepository.RequireInstallationAsync(db, expansion, clock.GetUtcNow(), ct);
                return new { ZoneExpansionId = expansion.Id, ContractId = expansion.ElectronicRentalId, CanAssign = true };
            }
            catch (ConflictException) { return new { ZoneExpansionId = expansion.Id, ContractId = expansion.ElectronicRentalId, CanAssign = false }; }
        }
        if (request.RentalSupplementId is int supplement)
        {
            try
            {
                await RentalSupplementInstallation.ReadyAsync(db, supplement, clock.GetUtcNow(), ct);
                return new { RentalSupplementId = supplement, CanAssign = true };
            }
            catch (ConflictException) { return new { RentalSupplementId = supplement, CanAssign = false }; }
        }
        var rental = await ElectronicRentalFlow.ByRequestAsync(db, requestId, ct);
        return new { ContractId = rental?.Id, CanAssign = request.SurveyZoneLinksJson is null || ElectronicRentalFlow.IsSigned(rental) };
    }

    public async Task<RentalTermsVersion?> TermsAsync(int user, CancellationToken ct)
    {
        if (!(await ActorAsync(user, ct)).Admin) throw AccessDeniedException.OutsideScope();
        return await db.Set<RentalTermsVersion>().AsNoTracking().OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
    }

    public async Task<int> SaveTermsAsync(int user, TermsInput input, CancellationToken ct)
    {
        if (!(await ActorAsync(user, ct)).Admin) throw AccessDeniedException.OutsideScope();
        var fields = new[] { input.Company, input.Address, input.TaxId, input.Representative, input.Contact };
        if (fields.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 300) || string.IsNullOrWhiteSpace(input.Terms) || input.Terms.Length > 32000)
            throw new ValidationException("Nhập đầy đủ thông tin doanh nghiệp và điều khoản đã được phê duyệt.");
        var version = new RentalTermsVersion
        {
            Company = input.Company.Trim(), Address = input.Address.Trim(), TaxId = input.TaxId.Trim(),
            Representative = input.Representative.Trim(), Contact = input.Contact.Trim(), Terms = input.Terms.Trim(),
            AuthorId = user, CreatedAt = clock.GetUtcNow()
        };
        db.Add(version);
        await db.SaveChangesAsync(ct);
        return version.Id;
    }

    public async Task PublishAsync(int user, int id, CancellationToken ct)
    {
        var actor = await ActorAsync(user, ct);
        if (!actor.Admin) throw AccessDeniedException.OutsideScope();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var rental = await AccessAsync(actor, id, true, ct);
        if (rental.Documents.Count > 0) return;
        if (rental.Request is null || rental.Request.SurveyZoneLinksJson is null)
            throw new ConflictException("Cần xác nhận hồ sơ đã thanh toán và liên kết tài khoản, trang trại.");
        await ValidateDepositAsync(rental, ct);
        var terms = await TermsAsync(user, ct) ?? throw new ConflictException("Cần cấu hình thông tin doanh nghiệp và điều khoản.");
        var snapshot = ReadSnapshot(rental);
        var owner = await db.Users.Where(x => x.Id == rental.Request.OwnerId && x.IsActive &&
                x.UserRoles.Any(y => y.Role.Name == RoleNames.FarmOwner) &&
                x.UserFarms.Any(f => f.FarmId == rental.Request.FarmId))
            .Select(x => new { x.FullName, x.Email }).SingleOrDefaultAsync(ct)
            ?? throw new ConflictException("Tài khoản chủ trang trại chưa hợp lệ.");
        if (string.IsNullOrWhiteSpace(snapshot.FarmName) || string.IsNullOrWhiteSpace(snapshot.Address) ||
            string.IsNullOrWhiteSpace(owner.FullName) || string.IsNullOrWhiteSpace(owner.Email))
            throw new ConflictException("Thông tin bắt buộc của khách hàng hoặc trang trại còn thiếu.");
        var body = new StringBuilder()
            .AppendLine($"Mã HĐ-{id} • Phiên bản 1 • Điều khoản phiên bản {terms.Id}")
            .AppendLine($"Bên cung cấp: {terms.Company} | MST: {terms.TaxId}")
            .AppendLine($"Địa chỉ: {terms.Address} | Đại diện: {terms.Representative} | Liên hệ: {terms.Contact}")
            .AppendLine($"Bên thuê: {owner.FullName} | {owner.Email}")
            .AppendLine($"Trang trại: {snapshot.FarmName} | {snapshot.Address}")
            .AppendLine($"Thời hạn hợp đồng: {snapshot.Zones.Max(x => x.RentalMonths)} tháng kể từ ngày kích hoạt.");
        if (snapshot.FarmEquipment is { } shared)
        {
            body.AppendLine().AppendLine($"Thiết bị dùng chung cấp Farm • {shared.RentalMonths} tháng")
                .AppendLine($"Tiền thuê mỗi tháng: {Money(shared.MonthlyRentalVnd)} | Cả kỳ: {Money(shared.RentalTotalVnd)}");
            foreach (var line in shared.Devices)
            {
                var item = line.Snapshot;
                body.AppendLine($"• {item.ProductName} | SKU {item.Sku} | SL {item.Quantity} | {Money(line.TermTotalVnd)} cả kỳ");
            }
        }
        foreach (var zone in snapshot.Zones)
        {
            var surveyed = snapshot.SurveyZones.FirstOrDefault(x => x.Key == zone.SourceZoneKey);
            body.AppendLine().AppendLine($"Khu vực {zone.Name} • {zone.RentalMonths} tháng")
                .AppendLine($"Cây trồng: {surveyed?.Crop ?? "Chưa ghi nhận"} | Diện tích: {Area(surveyed)}")
                .AppendLine($"Tiền thuê mỗi tháng: {Money(zone.MonthlyRentalVnd)} | Cả kỳ: {Money(zone.RentalTotalVnd)}");
            foreach (var item in zone.Devices.Select(x => x.Snapshot))
                body.AppendLine($"• {item.ProductName} | SKU {item.Sku} | SL {item.Quantity} | {Money(item.MonthlyRentVnd ?? 0)}/tháng/thiết bị");
            if (zone.CropFlex is { } package)
                body.AppendLine($"CropFlex {package.PackageCode}: {Money(package.EnrollmentFeeVnd)} | Tỷ lệ {package.SupportRateBps / 100m}% | Hạn mức {Money(package.SupportLimitVnd)}");
            body.AppendLine($"Tổng khu vực: {Money(zone.TotalVnd)}");
        }
        body.AppendLine().AppendLine($"Tổng giá trị: {Money(rental.RentalVnd + rental.CropFlexVnd)}")
            .AppendLine($"Đã trả cọc: {Money(rental.DepositVnd)} | Đã trả phí CropFlex: {Money(rental.CropFlexVnd)}")
            .AppendLine($"Tiền thuê còn lại sau nghiệm thu: {Money(rental.BalanceVnd)}")
            .AppendLine("Xác nhận điện tử qua tài khoản trên website.")
            .AppendLine().AppendLine(terms.Terms);
        var content = body.ToString();
        var pdf = ElectronicRentalPdf.Generate("HỢP ĐỒNG THUÊ THIẾT BỊ IOT", content);
        rental.Documents.Add(new RentalDocument { TermsVersionId = terms.Id, Version = 1, Content = content,
            Pdf = pdf, Sha256 = Convert.ToHexString(SHA256.HashData(pdf)), PublishedAt = clock.GetUtcNow() });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task ConfirmAsync(int user, int id, Confirmation input, CancellationToken ct)
    {
        var actor = await ActorAsync(user, ct);
        if (actor.Admin) throw AccessDeniedException.OutsideScope();
        if (!input.Agreed) throw new ValidationException("Cần đồng ý với nội dung và điều khoản hợp đồng.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var rental = await AccessAsync(actor, id, true, ct);
        await ValidateDepositAsync(rental, ct);
        var document = Latest(rental);
        if (document is null || document.Version != input.Version || document.Sha256 != input.Sha256 ||
            Convert.ToHexString(SHA256.HashData(document.Pdf)) != document.Sha256)
            throw new ConflictException("Phiên bản hợp đồng đã thay đổi. Vui lòng mở lại tài liệu.");
        if (document.AcceptedAt.HasValue)
            throw new ConflictException("Khách hàng đã xác nhận phiên bản hợp đồng này.");
        var now = clock.GetUtcNow();
        document.AcceptedAt = now;
        document.AcceptedById = actor.Id;
        document.Agreement = Consent;
        document.ConfirmationPdf = ElectronicRentalPdf.Generate("XÁC NHẬN HỢP ĐỒNG ĐIỆN TỬ",
            $"Mã HĐ-{id}\nPhiên bản {document.Version}\nMã SHA-256: {document.Sha256}\nTài khoản #{actor.Id}\nThời gian: {now.AddHours(7):HH:mm dd/MM/yyyy} (UTC+7)\n{Consent}");
        var accepted = await db.Set<InstallationAcceptance>().Where(x => x.Job.InstallationRequestId == rental.RequestId &&
            x.Job.Status == InstallationJobStatus.AWAITING_CONTRACT_CONFIRMATION).OrderByDescending(x => x.ReportRevision)
            .Select(x => new { x.Id, x.Outcome, x.DecidedById, x.Report.FieldComplete, x.Report.Approved }).FirstOrDefaultAsync(ct);
        if (accepted is { Outcome: InstallationAcceptanceOutcome.Accepted, FieldComplete: true, Approved: true } &&
            accepted.DecidedById == actor.Id) rental.AcceptanceId = accepted.Id;
        foreach (var adminId in await WorkflowNotifications.RecipientsForRoleAsync(db, RoleNames.FarmAdministrator, ct))
            db.Notifications.Add(new Notification { UserId = adminId, Channel = NotificationChannel.WEB, Status = NotificationStatus.UNREAD,
                Subject = "Khách hàng đã xác nhận hợp đồng", Message = $"Hợp đồng HĐ-{id} đã được xác nhận qua website.", CreatedAt = now });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (rental is { BalanceVnd: 0, AcceptanceId: not null })
        {
            await tx.DisposeAsync();
            await TryActivateAsync(db, id, clock.GetUtcNow(), ct);
        }
    }

    public async Task<byte[]> DocumentAsync(int user, int id, int version, bool confirmation, CancellationToken ct)
    {
        var rental = await AccessAsync(await ActorAsync(user, ct), id, false, ct);
        var doc = rental.Documents.SingleOrDefault(x => x.Version == version);
        return (confirmation ? doc?.ConfirmationPdf : doc?.Pdf) ?? throw new NotFoundException("Tài liệu chưa được phát hành.");
    }

    private async Task ValidateDepositAsync(ElectronicRental rental, CancellationToken ct)
    {
        if (!await ElectronicRentalFlow.HasVerifiedDepositAsync(db, rental, ct))
            throw new ConflictException("Cần kiểm tra giao dịch đặt cọc trước khi tiếp tục.");
    }

    private static RentalDocument? Latest(ElectronicRental rental) => rental.Documents.MaxBy(x => x.Version);
    private static Snapshot ReadSnapshot(ElectronicRental rental) =>
        JsonSerializer.Deserialize<Snapshot>(rental.SnapshotJson, ElectronicRentalFlow.Json)!;
    private static string Money(decimal amount) => amount.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) + " VNĐ";
    private static string Area(SurveyZoneSnapshot? zone) => zone?.DeclaredAreaHa is decimal ha ? $"{ha} ha"
        : zone?.PolygonAreaM2 is double m2 ? $"{m2:N2} m²" : "Chưa ghi nhận";

    private View ToView(ElectronicRental rental, Actor actor, InstallationJob? job, bool configured)
    {
        var doc = Latest(rental);
        var status = rental.ActivatedAt.HasValue
            ? CalendarMonths(rental.ActivatedAt.Value, ReadSnapshot(rental).Zones.Max(x => x.RentalMonths ?? 0)) <= clock.GetUtcNow() ? "EXPIRED" : "ACTIVE"
            : rental.BalanceVerifiedAt.HasValue || rental is { BalanceVnd: 0, AcceptanceId: not null } ? "ACTIVATION_REQUIRED"
            : rental.AcceptanceId.HasValue ? "WAITING_BALANCE"
            : doc is null ? "WAITING_DOCUMENT"
            : doc.AcceptedAt is null ? "WAITING_SIGNATURE"
            : job is null ? "WAITING_INSTALLATION"
            : job.Status == InstallationJobStatus.AWAITING_CUSTOMER_ACCEPTANCE ? "WAITING_ACCEPTANCE"
            : job.Status == InstallationJobStatus.AWAITING_ACCEPTANCE_RESOLUTION ? "ACCEPTANCE_DISPUTED" : "INSTALLING";
        return new(rental.Id, rental.ProposalId, rental.RequestId, job?.Id, rental.AcceptanceId, ReadSnapshot(rental),
            rental.RentalVnd, rental.DepositVnd, rental.CropFlexVnd, rental.BalanceVnd, status, actor.Admin,
            actor.Admin && doc is null && rental.RequestId.HasValue && configured, !actor.Admin && doc is { AcceptedAt: null },
            !actor.Admin && status == "WAITING_BALANCE" && rental.BalanceVnd > 0,
            doc is null ? null : new(doc.Version, doc.TermsVersionId, doc.Sha256, doc.PublishedAt, doc.AcceptedAt),
            rental.BalanceVerifiedAt, rental.ActivatedAt, rental.WarrantyEndsAt,
            rental.Zones.Select(x => new ZonePeriod(x.SurveyZoneId, x.StartsAt, x.EndsAt,
                Enumerable.Range(1, (x.Months - 1) / 3).Select(n => CalendarMonths(x.StartsAt, n * 3)).ToArray())).ToArray());
    }
}
