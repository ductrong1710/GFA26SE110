using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ElectronicRentalRepository(AppDbContext db, TimeProvider clock)
{
    public const string Consent = "Tôi xác nhận đã đọc, hiểu và đồng ý với toàn bộ nội dung và các điều khoản của hợp đồng thuê thiết bị.";
    public sealed record TermsInput(string Company, string Address, string TaxId, string Representative, string Contact, string Terms,
        int? ExpectedVersion = null);
    public sealed record TermsHistoryItem(int Id, int AuthorId, DateTimeOffset CreatedAt);
    public sealed record Confirmation(int Version, string Sha256, bool Agreed);
    public sealed record SurveyZoneSnapshot(Guid Key, string? Crop, decimal? DeclaredAreaHa, double? PolygonAreaM2,
        FarmMonitoring.Application.Features.Farms.BoundaryPolygon? Boundary = null);
    public sealed record Snapshot(string FarmName, string Address, string CustomerName, string? Email,
        ApprovedRentalZone[] Zones, SurveyZoneSnapshot[] SurveyZones, ApprovedRentalFarm? FarmEquipment = null,
        double? Latitude = null, double? Longitude = null,
        FarmMonitoring.Application.Features.Farms.BoundaryPolygon? Boundary = null);
    public sealed record DocumentInfo(int Version, int TermsVersionId, string Sha256, DateTimeOffset PublishedAt, DateTimeOffset? AcceptedAt);
    public sealed record ZonePeriod(int SurveyZoneId, DateTimeOffset StartsAt, DateTimeOffset EndsAt,
        DateTimeOffset[] MaintenanceDates, int ZoneId);
    public sealed record View(int Id, int ProposalId, int? RequestId, int? JobId, int? AcceptanceId, Snapshot Snapshot,
        long RentalVnd, long DepositVnd, long CropFlexVnd, long BalanceVnd, string Status, bool Admin,
        bool CanPublish, bool CanConfirm, bool CanCheckout, DocumentInfo? Document, DateTimeOffset? BalanceVerifiedAt,
        DateTimeOffset? ActivatedAt, DateTimeOffset? WarrantyEndsAt, ZonePeriod[] ZonePeriods,
        DateTimeOffset? FarmEndsAt, RentalCancellation? Cancellation, bool CanCancel = false, string? PaymentStage = null,
        bool TermsReviewRequired = false);
    private sealed record Actor(int Id, string FullName, bool Admin);

    private async Task<Actor> ActorAsync(int id, CancellationToken ct)
    {
        var user = await db.Users.Where(x => x.Id == id && x.IsActive)
            .Select(x => new { x.FullName, Roles = x.UserRoles.Select(r => r.Role.Name).ToArray() })
            .SingleOrDefaultAsync(ct);
        if (user is null) throw AccessDeniedException.OutsideScope();
        if (user.Roles.Contains(RoleNames.FarmAdministrator)) return new(id, user.FullName, true);
        if (user.Roles.Contains(RoleNames.FarmOwner)) return new(id, user.FullName, false);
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
        var documents = await db.Set<RentalDocument>().AsNoTracking().Where(x => ids.Contains(x.ElectronicRentalId) && x.RevokedAt == null)
            .Select(x => new RentalDocument { ElectronicRentalId = x.ElectronicRentalId, Version = x.Version, TermsVersionId = x.TermsVersionId,
                Sha256 = x.Sha256, PublishedAt = x.PublishedAt, AcceptedAt = x.AcceptedAt }).ToArrayAsync(ct);
        var byRental = documents.ToLookup(x => x.ElectronicRentalId);
        foreach (var rental in rentals) rental.Documents = byRental[rental.Id].ToList();
        var requestIds = rentals.Where(x => x.RequestId.HasValue).Select(x => x.RequestId!.Value).ToArray();
        var jobs = await db.InstallationJobs.AsNoTracking().Where(x => requestIds.Contains(x.InstallationRequestId))
            .ToArrayAsync(ct);
        var terms = actor.Admin ? await CurrentTermsAsync(ct) : null;
        return rentals.Select(r => ToView(r, actor, jobs.FirstOrDefault(j => j.InstallationRequestId == r.RequestId), terms)).ToArray();
    }

    public async Task<View> GetAsync(int user, int id, CancellationToken ct)
    {
        var actor = await ActorAsync(user, ct);
        var rental = await AccessAsync(actor, id, false, ct);
        await db.Entry(rental).Collection(x => x.Zones).LoadAsync(ct);
        var job = await db.InstallationJobs.AsNoTracking().FirstOrDefaultAsync(x => x.InstallationRequestId == rental.RequestId, ct);
        var latest = await BalanceAttempts(db, id).AsNoTracking().OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var now = clock.GetUtcNow();
        var view = ToView(rental, actor, job, actor.Admin ? await CurrentTermsAsync(ct) : null);
        return view with
        {
            CanCancel = actor.Admin && EligibleForCancellation(rental, latest, now) && latest?.ProviderCode != "00",
            PaymentStage = rental.BalanceConfigurationFailedAt != null || latest is { PaymentLinkId: null, Status: "FAILED" }
                ? "LINK_CREATION_FAILED" : latest is not null ? PaymentView(latest, now).Status
                : view.Status == "WAITING_BALANCE" && rental.BalanceVnd > 0 ? "NOT_CREATED" : null,
            CanCheckout = view.CanCheckout && (rental.BalanceConfigurationFailedAt != null ||
                latest is not null && latest.ProviderCode != "00" &&
                (latest.Status is "FAILED" or "EXPIRED" or "RECONCILIATION_REQUIRED" ||
                    latest.Status == "PENDING" && latest.ExpiresAt <= now)),
            Cancellation = view.Cancellation is { } cancellation &&
                await BalanceAttempts(db, id).AnyAsync(x => x.LatePaymentNoticeAt != null, ct)
                ? cancellation with { FinancialReviewRequired = true } : view.Cancellation
        };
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
        return await CurrentTermsAsync(ct);
    }

    private Task<RentalTermsVersion?> CurrentTermsAsync(CancellationToken ct) =>
        db.Set<RentalTermsVersion>().AsNoTracking().OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);

    public async Task<string> TermsTemplateAsync(int user, CancellationToken ct)
    {
        if (!(await ActorAsync(user, ct)).Admin) throw AccessDeniedException.OutsideScope();
        return await ReadTermsTemplateAsync(ct);
    }

    public async Task<int> SaveTermsAsync(int user, TermsInput input, CancellationToken ct)
    {
        if (!(await ActorAsync(user, ct)).Admin) throw AccessDeniedException.OutsideScope();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockTermsAsync(ct);
        if (input.ExpectedVersion is int expected && expected != ((await CurrentTermsAsync(ct))?.Id ?? 0))
            throw new ConflictException("Phiên bản điều khoản hiện hành đã thay đổi. Vui lòng tải lại trước khi lưu.");
        var id = await InsertTermsAsync(user, input, ct);
        await transaction.CommitAsync(ct);
        return id;
    }

    public async Task<int> InitializeTermsAsync(int user, CancellationToken ct)
    {
        if (!(await ActorAsync(user, ct)).Admin) throw AccessDeniedException.OutsideScope();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockTermsAsync(ct);
        var current = await db.Set<RentalTermsVersion>().MaxAsync(x => (int?)x.Id, ct);
        if (current is int currentId) return currentId;
        var content = await ReadTermsTemplateAsync(ct);
        var id = await InsertTermsAsync(user, new("Công ty TNHH Công nghệ Nông nghiệp SmartFarm",
            "TP. Hồ Chí Minh, Việt Nam", "0000000000", "Hoàng Nhật Lệ · Giám đốc", "farm.vn2026@gmail.com", content), ct);
        await transaction.CommitAsync(ct);
        return id;
    }

    public async Task<TermsHistoryItem[]> TermsHistoryAsync(int user, CancellationToken ct)
    {
        if (!(await ActorAsync(user, ct)).Admin) throw AccessDeniedException.OutsideScope();
        return await db.Set<RentalTermsVersion>().AsNoTracking().OrderByDescending(x => x.Id)
            .Select(x => new TermsHistoryItem(x.Id, x.AuthorId, x.CreatedAt)).ToArrayAsync(ct);
    }

    public async Task<RentalTermsVersion> TermsVersionAsync(int user, int version, CancellationToken ct)
    {
        if (!(await ActorAsync(user, ct)).Admin) throw AccessDeniedException.OutsideScope();
        return await db.Set<RentalTermsVersion>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == version, ct)
            ?? throw new NotFoundException("Không tìm thấy phiên bản điều khoản.");
    }

    private static async Task<string> ReadTermsTemplateAsync(CancellationToken ct)
    {
        using var stream = typeof(ElectronicRentalRepository).Assembly.GetManifestResourceStream("SmartFarm.Rental.Terms.V2.txt")
            ?? throw new InvalidOperationException("Không tìm thấy mẫu điều khoản thuê SmartFarm.");
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(ct);
    }

    private Task<int> LockTermsAsync(CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("LOCK TABLE rental_terms_versions IN SHARE ROW EXCLUSIVE MODE", ct);

    private async Task<int> InsertTermsAsync(int user, TermsInput input, CancellationToken ct)
    {
        var fields = new[] { input.Company, input.Address, input.TaxId, input.Representative, input.Contact };
        if (fields.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 300) || string.IsNullOrWhiteSpace(input.Terms) || input.Terms.Length > 32000)
            throw new ValidationException("Nhập đầy đủ thông tin doanh nghiệp và điều khoản đã được phê duyệt.");
        if (RentalTermsContent.RequiresReview(input.Terms))
            throw new ConflictException(RentalTermsContent.ReviewMessage);
        var version = new RentalTermsVersion
        {
            Company = input.Company.Trim(), Address = input.Address.Trim(), TaxId = input.TaxId.Trim(),
            Representative = input.Representative.Trim(), Contact = input.Contact.Trim(), Terms = input.Terms.Trim(),
            VideoPolicyVersion = RentalTermsVersion.FirstWeekVideoPolicy, NonPaymentForfeiture = true,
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
        if (Latest(rental) is not null) return;
        if (rental.Request is null || rental.Request.SurveyZoneLinksJson is null)
            throw new ConflictException("Cần xác nhận hồ sơ đã thanh toán và liên kết tài khoản, trang trại.");
        await ValidateDepositAsync(rental, ct);
        if (Profile(rental) is not { Status: "APPROVED" } approved)
            throw new ConflictException("Cần duyệt thông tin bên thuê trước khi phát hành hợp đồng.");
        var terms = await CurrentTermsAsync(ct) ?? throw new ConflictException("Cần cấu hình thông tin doanh nghiệp và điều khoản.");
        if (RentalTermsContent.RequiresReview(terms.Terms)) throw new ConflictException(RentalTermsContent.ReviewMessage);
        var snapshot = ReadSnapshot(rental);
        var owner = await db.Users.Where(x => x.Id == rental.Request.OwnerId && x.IsActive &&
                x.UserRoles.Any(y => y.Role.Name == RoleNames.FarmOwner) &&
                x.UserFarms.Any(f => f.FarmId == rental.Request.FarmId))
            .Select(x => new { x.FullName, x.Email }).SingleOrDefaultAsync(ct)
            ?? throw new ConflictException("Tài khoản chủ trang trại chưa hợp lệ.");
        if (string.IsNullOrWhiteSpace(snapshot.FarmName) || string.IsNullOrWhiteSpace(snapshot.Address) ||
            string.IsNullOrWhiteSpace(owner.FullName) || string.IsNullOrWhiteSpace(owner.Email))
            throw new ConflictException("Thông tin bắt buộc của khách hàng hoặc trang trại còn thiếu.");
        var version = (rental.Documents.Select(row => row.Version).DefaultIfEmpty().Max()) + 1;
        var tenant = approved.Details;
        var body = new StringBuilder()
            .AppendLine($"Mã HĐ-{id} • Phiên bản {version} • Điều khoản phiên bản {terms.Id}")
            .AppendLine().AppendLine("ĐIỀU 1. THÔNG TIN CÁC BÊN")
            .AppendLine($"Bên cung cấp: {terms.Company} | MST: {terms.TaxId}")
            .AppendLine($"Địa chỉ: {terms.Address} | Đại diện: {terms.Representative} | Liên hệ: {terms.Contact}")
            .AppendLine($"Bên thuê: {tenant.Name} | CCCD: {tenant.IdentityNumber}")
            .AppendLine($"Liên hệ: {tenant.Phone} | {tenant.Email} | {tenant.Address}")
            .AppendLine().AppendLine("ĐIỀU 2. PHẠM VI VÀ THỜI HẠN THUÊ")
            .AppendLine($"Trang trại: {snapshot.FarmName} | {snapshot.Address}")
            .AppendLine("Thời gian thuê từng Zone bắt đầu khi nghiệm thu thành công, thanh toán đầy đủ và đáp ứng điều kiện kích hoạt.");
        if (snapshot.Latitude is double latitude && snapshot.Longitude is double longitude)
            body.AppendLine(FormattableString.Invariant($"Bản đồ Farm: https://www.google.com/maps?q={latitude},{longitude}"));
        var tables = new List<ElectronicRentalPdf.Table>();
        var equipmentColumns = new[] { "Thiết bị", "SKU", "SL", "Đơn giá/tháng", "Thời hạn", "Thành tiền" };
        double[] equipmentWidths = [143, 83, 30, 86, 62, 99];
        if (snapshot.FarmEquipment is { } shared)
        {
            body.AppendLine().AppendLine($"Thiết bị dùng chung cấp Farm • {shared.RentalMonths} tháng")
                .AppendLine($"Tiền thuê mỗi tháng: {Money(shared.MonthlyRentalVnd)} | Cả kỳ: {Money(shared.RentalTotalVnd)}");
            tables.Add(new("Thiết bị dùng chung cấp Farm", equipmentColumns, equipmentWidths, shared.Devices.Select(line =>
                new[] { line.Snapshot.ProductName ?? "Thiết bị", line.Snapshot.Sku ?? "—", line.Snapshot.Quantity.ToString(),
                    Money(line.Snapshot.MonthlyRentVnd ?? 0), $"{shared.RentalMonths} tháng", Money(line.TermTotalVnd) }).ToArray()));
        }
        foreach (var zone in snapshot.Zones)
        {
            var surveyed = snapshot.SurveyZones.FirstOrDefault(x => x.Key == zone.SourceZoneKey);
            body.AppendLine().AppendLine($"Khu vực {zone.Name} • {zone.RentalMonths} tháng")
                .AppendLine($"Cây trồng: {surveyed?.Crop ?? "Chưa ghi nhận"} | Diện tích: {Area(surveyed)}")
                .AppendLine($"Tiền thuê mỗi tháng: {Money(zone.MonthlyRentalVnd)} | Cả kỳ: {Money(zone.RentalTotalVnd)}");
            tables.Add(new($"Thiết bị — {zone.Name}", equipmentColumns, equipmentWidths, zone.Devices.Select(line =>
                new[] { line.Snapshot.ProductName ?? "Thiết bị", line.Snapshot.Sku ?? "—", line.Snapshot.Quantity.ToString(),
                    Money(line.Snapshot.MonthlyRentVnd ?? 0), $"{zone.RentalMonths} tháng",
                    Money(line.TermTotalVnd) }).ToArray()));
            if (zone.CropFlex is { PackageCode: not "NONE", EnrollmentFeeVnd: > 0 } package)
                body.AppendLine($"CropFlex {package.PackageCode}: {Money(package.EnrollmentFeeVnd)} | Tỷ lệ {package.SupportRateBps / 100m}% | Hạn mức {Money(package.SupportLimitVnd)}");
            body.AppendLine($"Tổng khu vực: {Money(zone.TotalVnd)}");
        }
        var rateBps = await (from payment in db.Set<PayOsTransaction>()
                             join deposit in db.Set<RentalDeposit>() on payment.RentalStockHoldId equals (int?)deposit.HoldId
                             where payment.Id == rental.DepositTransactionId && deposit.RentalVnd == rental.RentalVnd &&
                                 deposit.DepositVnd == rental.DepositVnd && deposit.CropFlexFeeVnd == rental.CropFlexVnd &&
                                 deposit.RemainingVnd == rental.BalanceVnd
                             select (int?)deposit.RateBps).SingleOrDefaultAsync(ct);
        var rateLabel = rateBps is int rate
            ? " (" + (rate / 100m).ToString("0.##", CultureInfo.GetCultureInfo("vi-VN")) + "%)" : "";
        var firstPayment = rental.DepositVnd + rental.CropFlexVnd;
        var total = rental.RentalVnd + rental.CropFlexVnd;
        string[][] paymentRows = rental.CropFlexVnd > 0
            ? [["Tổng tiền thuê", Money(rental.RentalVnd)], ["Phí CropFlex", Money(rental.CropFlexVnd)],
               ["Tổng giá trị hợp đồng", Money(total)], ["Tiền đặt cọc" + rateLabel, Money(rental.DepositVnd)],
               ["Phí CropFlex thanh toán đợt đầu", Money(rental.CropFlexVnd)], ["Tổng thanh toán đợt 1", Money(firstPayment)],
               ["Thanh toán đợt 2 – Sau nghiệm thu", Money(rental.BalanceVnd)]]
            : [["Tổng giá trị hợp đồng", Money(total)],
               ["Thanh toán đợt 1 – Đặt cọc" + rateLabel, Money(rental.DepositVnd)],
               ["Thanh toán đợt 2 – Sau nghiệm thu", Money(rental.BalanceVnd)]];
        tables.Add(new("Tiến độ thanh toán theo thỏa thuận", ["Khoản mục", "Số tiền"], [350, 153], paymentRows,
            KeepTogether: true, Note: "Các khoản tiền trên thể hiện tiến độ thanh toán theo thỏa thuận tại thời điểm ký hợp đồng. Trạng thái thanh toán thực tế được cập nhật trên hệ thống SmartFarm."));
        body.AppendLine().AppendLine("ĐIỀU 3. THANH TOÁN VÀ XÁC NHẬN ĐIỆN TỬ")
            .AppendLine("Tiến độ thanh toán gồm đợt đặt cọc và đợt thanh toán sau nghiệm thu. Chi tiết từng đợt được ghi trong bảng tiến độ thanh toán theo thỏa thuận. Bên thuê xác nhận hợp đồng qua tài khoản trên website.");
        if (terms.NonPaymentForfeiture) body.AppendLine(rental.CropFlexVnd > 0 ? NonPaymentClause : RentalNonPaymentClause);
        body.AppendLine().AppendLine("ĐIỀU 4. QUYỀN SỬ DỤNG IoT, UAV VÀ DỮ LIỆU");
        if (terms.VideoPolicyVersion == RentalTermsVersion.FirstWeekVideoPolicy)
        {
            body.AppendLine("Khách được sử dụng thiết bị và xem dữ liệu IoT trong phạm vi thuê. Trong suốt thời hạn thuê hợp lệ, Farm có 3 chuyến bay thu thập dữ liệu cảm biến mỗi ngày, lúc 08:00, 12:00 và 16:00 giờ Việt Nam.")
                .AppendLine("Mỗi Farm được quay video tổng quan miễn phí trong 7 ngày liên tiếp đầu tiên, tính ngày chính thức kích hoạt thuê Farm là ngày thứ nhất theo giờ Việt Nam. UAV kết hợp quay video với 3 chuyến thu thập dữ liệu định kỳ mỗi ngày, tối đa 21 video miễn phí.")
                .AppendLine("Từ ngày thứ 8, các chuyến định kỳ chỉ thu thập dữ liệu cảm biến. Quyền lợi 7 ngày áp dụng một lần theo Farm và không được chọn ngày hoặc cấp lại theo tháng, Zone, thiết bị, khách hàng, gia hạn, thuê bổ sung, bổ sung Zone hay chuyển đổi cây trồng.")
                .AppendLine("Dịch vụ UAV trả phí duy nhất là mua thêm chuyến bay theo yêu cầu, có báo giá riêng. Khách cần video ngoài thời gian miễn phí có thể mua thêm chuyến bay theo yêu cầu.")
                .AppendLine("Video miễn phí lưu 30 ngày và video chuyến bay trả phí lưu 90 ngày kể từ ngày quay. Khách có thể tải video trong thời hạn lưu trữ. Hệ thống tự xóa tệp video hết hạn và giữ dữ liệu cảm biến, lịch sử chuyến bay, thanh toán cùng hồ sơ nghiệp vụ liên quan.");
        }
        else
        {
            body.AppendLine("Khách được sử dụng thiết bị và xem dữ liệu IoT trong phạm vi thuê. Ba chuyến bay định kỳ miễn phí mỗi ngày lúc 08:00, 12:00 và 16:00 giờ Việt Nam, kết hợp thu thập dữ liệu cảm biến và quay video tổng quan Farm.")
                .AppendLine("Chuyến bay bổ sung được báo giá riêng. Video định kỳ lưu 30 ngày, video trả phí lưu 90 ngày. Khách có thể tải trước hạn. Hệ thống tự xóa video hết hạn. Dữ liệu cảm biến giữ theo quy định phân quyền lịch sử hiện hành.");
        }
        body
            .AppendLine().AppendLine("ĐIỀU 5. BẢO HÀNH VÀ BẢO TRÌ")
            .AppendLine("Bảo hành một đổi một trong 7 ngày từ khi kích hoạt đối với lỗi kỹ thuật không do khách gây ra. Sau 7 ngày, doanh nghiệp tiếp tục sửa chữa hoặc thay thế miễn phí lỗi kỹ thuật thuộc trách nhiệm doanh nghiệp trong thời hạn thuê.")
            .AppendLine("Bảo trì định kỳ 3 tháng/lần. Khách chịu trách nhiệm đối với thiết bị hỏng hoặc mất do lỗi của mình.")
            .AppendLine().AppendLine("ĐIỀU 6. PHẠM VI VÀ KẾT THÚC THUÊ")
            .AppendLine("Thuê thêm thiết bị, bổ sung Zone và gia hạn thực hiện theo thỏa thuận được xác nhận. Khi kết thúc thuê, các bên phối hợp bàn giao và thu hồi thiết bị theo điều khoản hợp đồng.")
            .AppendLine().AppendLine("ĐIỀU 7. ĐIỀU KHOẢN ĐÃ CẤU HÌNH").AppendLine(terms.Terms);
        var content = body.ToString();
        var pdf = ElectronicRentalPdf.Generate("HỢP ĐỒNG THUÊ THIẾT BỊ VÀ DỊCH VỤ SMARTFARM", content, tables);
        rental.Documents.Add(new RentalDocument { TermsVersionId = terms.Id, Version = version, Content = content,
            Pdf = pdf, Sha256 = Convert.ToHexString(SHA256.HashData(pdf)), PublishedAt = clock.GetUtcNow() });
        await NotifyTenantAsync(rental, "Hợp đồng đã sẵn sàng để ký", clock.GetUtcNow(), ct);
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
            $"Mã HĐ-{id}\nPhiên bản {document.Version}\nMã SHA-256: {document.Sha256}\nKhách hàng: {actor.FullName}\nThời gian: {now.AddHours(7):HH:mm dd/MM/yyyy} (UTC+7)\n{Consent}");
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
        var actor = await ActorAsync(user, ct);
        var rental = await AccessAsync(actor, id, false, ct);
        var doc = rental.Documents.SingleOrDefault(x => x.Version == version && (actor.Admin || x.RevokedAt == null));
        return (confirmation ? doc?.ConfirmationPdf : doc?.Pdf) ?? throw new NotFoundException("Tài liệu chưa được phát hành.");
    }

    private async Task ValidateDepositAsync(ElectronicRental rental, CancellationToken ct)
    {
        if (!await ElectronicRentalFlow.HasVerifiedDepositAsync(db, rental, ct))
            throw new ConflictException("Cần kiểm tra giao dịch đặt cọc trước khi tiếp tục.");
    }

    private static RentalDocument? Latest(ElectronicRental rental) => rental.Documents.Where(x => x.RevokedAt == null).MaxBy(x => x.Version);
    private static Snapshot ReadSnapshot(ElectronicRental rental) =>
        JsonSerializer.Deserialize<Snapshot>(rental.SnapshotJson, ElectronicRentalFlow.Json)!;
    private static string Money(decimal amount) => amount.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) + " VNĐ";
    private static string Area(SurveyZoneSnapshot? zone) => zone?.DeclaredAreaHa is decimal ha ? $"{ha} ha"
        : zone?.PolygonAreaM2 is double m2 ? $"{m2:N2} m²" : "Chưa ghi nhận";

    private View ToView(ElectronicRental rental, Actor actor, InstallationJob? job, RentalTermsVersion? terms)
    {
        var doc = Latest(rental);
        var profileStatus = Profile(rental)?.Status;
        var farmEndsAt = rental.Zones.Count == 0 ? (DateTimeOffset?)null : rental.Zones.Max(x => x.EndsAt);
        var status = rental.CancellationJson is not null ? "CANCELLED_AWAITING_RETRIEVAL"
            : rental.ActivatedAt.HasValue
            ? farmEndsAt <= clock.GetUtcNow() || farmEndsAt is null ? "EXPIRED" : "ACTIVE"
            : rental.BalanceVerifiedAt.HasValue || rental is { BalanceVnd: 0, AcceptanceId: not null } ? "ACTIVATION_REQUIRED"
            : rental.AcceptanceId.HasValue ? "WAITING_BALANCE"
            : doc is null ? rental.RequestId is null || profileStatus == "APPROVED" ? "WAITING_DOCUMENT"
                : profileStatus == "PENDING" ? "WAITING_TENANT_REVIEW" : profileStatus == "RETURNED" ? "TENANT_RETURNED" : "WAITING_TENANT"
            : doc.AcceptedAt is null ? "WAITING_SIGNATURE"
            : job is null ? "WAITING_INSTALLATION"
            : job.Status == InstallationJobStatus.AWAITING_CUSTOMER_ACCEPTANCE ? "WAITING_ACCEPTANCE"
            : job.Status == InstallationJobStatus.AWAITING_ACCEPTANCE_RESOLUTION ? "ACCEPTANCE_DISPUTED" : "INSTALLING";
        var needsTermsReview = doc is null && terms is not null && RentalTermsContent.RequiresReview(terms.Terms);
        return new(rental.Id, rental.ProposalId, rental.RequestId, job?.Id, rental.AcceptanceId, ReadSnapshot(rental),
            rental.RentalVnd, rental.DepositVnd, rental.CropFlexVnd, rental.BalanceVnd, status, actor.Admin,
            actor.Admin && doc is null && rental.RequestId.HasValue && terms is not null && !needsTermsReview && Profile(rental)?.Status == "APPROVED", !actor.Admin && doc is { AcceptedAt: null },
            actor.Admin && status == "WAITING_BALANCE" && rental.BalanceVnd > 0,
            doc is null ? null : new(doc.Version, doc.TermsVersionId, doc.Sha256, doc.PublishedAt, doc.AcceptedAt),
            rental.BalanceVerifiedAt, rental.ActivatedAt, rental.WarrantyEndsAt,
            rental.Zones.Select(x => new ZonePeriod(x.SurveyZoneId, x.StartsAt, x.EndsAt,
                Enumerable.Range(1, (x.Months - 1) / 3).Select(n => CalendarMonths(x.StartsAt, n * 3)).ToArray(), x.ZoneId)).ToArray(),
            farmEndsAt,
            actor.Admin && rental.CancellationJson is { } cancellation ? ReadCancellation(cancellation) : null,
            TermsReviewRequired: needsTermsReview);
    }
}
