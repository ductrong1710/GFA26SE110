using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ElectronicRentalRepository(AppDbContext db, TimeProvider clock,
    IOptions<RentalDocumentSettings>? documentSettings = null,
    Microsoft.Extensions.Hosting.IHostEnvironment? environment = null,
    Microsoft.Extensions.Configuration.IConfiguration? settings = null)
{
    private bool IsDemonstration => documentSettings?.Value.Demonstration == true;

    public const string Consent = "Tôi xác nhận đã đọc, hiểu và đồng ý với toàn bộ nội dung và các điều khoản của hợp đồng thuê thiết bị.";
    public sealed record CompanyInput(string Company, string Address, string? TaxId, string Representative, string Contact);
    public sealed record TermsInput(string Company, string Address, string? TaxId, string Representative, string Contact, string Terms,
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
        bool TermsReviewRequired = false, bool SampleBasis = false);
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

    private sealed record RentalMetadata(ElectronicRental Rental, RentalDocument? Document, List<ElectronicRentalZone> Zones)
    {
        public ElectronicRental Materialize()
        {
            Rental.Zones = Zones;
            if (Document is not null) Rental.Documents.Add(Document);
            return Rental;
        }
    }

    // Both views need the same periods and signature metadata. Never load PDF bodies here.
    private static IQueryable<RentalMetadata> Metadata(IQueryable<ElectronicRental> rows, bool detail) =>
        rows.AsNoTracking().Select(x => new RentalMetadata(
                new ElectronicRental
                {
                    Id = x.Id, ProposalId = x.ProposalId, RequestId = x.RequestId, AcceptanceId = x.AcceptanceId,
                    SnapshotJson = x.SnapshotJson, CancellationJson = x.CancellationJson,
                    // Only the pre-publication states need the tenant profile.
                    TenantProfileJson = x.Documents.Any(d => d.RevokedAt == null) ? null : x.TenantProfileJson,
                    RentalVnd = x.RentalVnd, DepositVnd = x.DepositVnd, CropFlexVnd = x.CropFlexVnd, BalanceVnd = x.BalanceVnd,
                    ActivatedAt = x.ActivatedAt, WarrantyEndsAt = x.WarrantyEndsAt, BalanceVerifiedAt = x.BalanceVerifiedAt,
                    BalanceConfigurationFailedAt = detail ? x.BalanceConfigurationFailedAt : null
                },
                x.Documents.Where(d => d.RevokedAt == null).OrderByDescending(d => d.Version)
                    .Select(d => new RentalDocument
                    {
                        Version = d.Version, TermsVersionId = d.TermsVersionId, Sha256 = d.Sha256,
                        PublishedAt = d.PublishedAt, AcceptedAt = d.AcceptedAt
                    }).FirstOrDefault(),
                x.Zones.OrderBy(z => z.Id).Select(z => new ElectronicRentalZone
                {
                    SurveyZoneId = z.SurveyZoneId, StartsAt = z.StartsAt, EndsAt = z.EndsAt, Months = z.Months, ZoneId = z.ZoneId
                }).ToList()));

    public async Task<IReadOnlyList<View>> ListAsync(int user, CancellationToken ct)
    {
        var actor = await ActorAsync(user, ct);
        var rows = await Metadata(Scope(actor).OrderByDescending(x => x.Id), detail: false).ToArrayAsync(ct);
        var requestIds = rows.Where(x => x.Rental.RequestId.HasValue).Select(x => x.Rental.RequestId!.Value).ToArray();
        var jobs = await db.InstallationJobs.AsNoTracking().Where(x => requestIds.Contains(x.InstallationRequestId))
            .Select(x => new InstallationJob { Id = x.Id, InstallationRequestId = x.InstallationRequestId, Status = x.Status })
            .ToDictionaryAsync(x => x.InstallationRequestId, ct);
        var terms = actor.Admin ? await CurrentTermsAsync(ct) : null;
        return rows.Select(row => ToView(row.Materialize(), actor,
            row.Rental.RequestId is int key ? jobs.GetValueOrDefault(key) : null, terms)).ToArray();
    }

    public async Task<View> GetAsync(int user, int id, CancellationToken ct)
    {
        var actor = await ActorAsync(user, ct);
        var detail = await Metadata(Scope(actor).Where(x => x.Id == id), detail: true).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy hợp đồng.");
        var rental = detail.Materialize();
        var installation = await db.InstallationJobs.AsNoTracking().Where(x => x.InstallationRequestId == rental.RequestId)
            .Select(job => new
            {
                Job = new InstallationJob { Id = job.Id, Status = job.Status },
                Basis = (from acceptance in db.Set<InstallationAcceptance>()
                         join report in db.InstallationReports on acceptance.ReportId equals report.Id
                         where acceptance.Id == rental.AcceptanceId && acceptance.JobId == job.Id
                         select report.FieldSnapshotJson).FirstOrDefault()
            }).FirstOrDefaultAsync(ct);
        var job = installation?.Job;
        var sample = InstallationFieldRepository.HasSampleBasis(installation?.Basis);
        var latest = await BalanceAttempts(db, id).AsNoTracking().OrderByDescending(x => x.Id)
            .Select(x => new PayOsTransaction
            {
                Status = x.Status, PaymentLinkId = x.PaymentLinkId, ProviderCode = x.ProviderCode, ExpiresAt = x.ExpiresAt
            }).FirstOrDefaultAsync(ct);
        var now = clock.GetUtcNow();
        var view = ToView(rental, actor, job, actor.Admin ? await CurrentTermsAsync(ct) : null);
        return view with
        {
            SampleBasis = sample,
            CanCancel = actor.Admin && EligibleForCancellation(rental, latest, now) && latest?.ProviderCode != "00",
            PaymentStage = rental.BalanceConfigurationFailedAt != null || latest is { PaymentLinkId: null, Status: "FAILED" }
                ? "LINK_CREATION_FAILED" : latest is not null ? PaymentStatus(latest, now)
                : view.Status == "WAITING_BALANCE" && rental.BalanceVnd > 0 ? "NOT_CREATED" : null,
            CanCheckout = view.CanCheckout && (!sample || environment.AllowsSampleJob(settings, job?.Id, payment: true,
                inventory: InstallationFieldRepository.HasInventorySampleBasis(installation?.Basis))) &&
                (rental.BalanceConfigurationFailedAt != null ||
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
        if (input.ExpectedVersion is < 0)
            throw new ValidationException([new ValidationFailure("expectedVersion", "Phiên bản điều khoản phải là số nguyên không âm.")]);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockTermsAsync(ct);
        if (input.ExpectedVersion is int expected && expected != ((await CurrentTermsAsync(ct))?.Id ?? 0))
            throw new ConflictException("Phiên bản điều khoản hiện hành đã thay đổi. Vui lòng tải lại trước khi lưu.");
        var id = await InsertTermsAsync(user, input, ct);
        await transaction.CommitAsync(ct);
        return id;
    }

    public async Task<int> InitializeTermsAsync(int user, CompanyInput? input, CancellationToken ct)
    {
        if (!(await ActorAsync(user, ct)).Admin) throw AccessDeniedException.OutsideScope();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockTermsAsync(ct);
        var current = await db.Set<RentalTermsVersion>().MaxAsync(x => (int?)x.Id, ct);
        if (current is int currentId) return currentId;
        if (input is null)
            throw new ValidationException([new ValidationFailure("company", "Nhập thông tin bên cho thuê trước khi lưu điều khoản.")]);
        var content = await ReadTermsTemplateAsync(ct);
        var id = await InsertTermsAsync(user, new(input.Company, input.Address, input.TaxId, input.Representative, input.Contact, content), ct);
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
        using var stream = typeof(ElectronicRentalRepository).Assembly.GetManifestResourceStream("SmartFarm.Rental.Terms.V3.txt")
            ?? throw new InvalidOperationException("Không tìm thấy mẫu điều khoản thuê SmartFarm.");
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(ct);
    }

    private Task<int> LockTermsAsync(CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("LOCK TABLE rental_terms_versions IN SHARE ROW EXCLUSIVE MODE", ct);

    private (string TaxId, string Terms) ValidateTerms(TermsInput input)
    {
        var fields = new (string Key, string Label, string? Value, int MaxLength)[]
        {
            ("company", "Tên doanh nghiệp", input.Company, 300),
            ("address", "Địa chỉ đăng ký", input.Address, 300),
            ("representative", "Người đại diện và chức vụ", input.Representative, 300),
            ("contact", "Thông tin liên hệ", input.Contact, 300),
            ("taxId", "Mã số thuế", input.TaxId, 300),
            ("terms", "Nội dung điều khoản", input.Terms, 32000)
        };
        var errors = new List<ValidationFailure>();
        foreach (var (key, label, value, maxLength) in fields)
        {
            var length = value?.Trim().Length ?? 0;
            if (length == 0)
                errors.Add(new(key, $"Cần nhập {label.ToLowerInvariant()}."));
            else if (length > maxLength)
                errors.Add(new(key, $"{label} tối đa {maxLength.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"))} ký tự."));
        }
        var taxId = RentalDocumentSettings.TaxIdForDisplay(input.TaxId, IsDemonstration);
        if (taxId is null && !string.IsNullOrWhiteSpace(input.TaxId))
            errors.Add(new("taxId", input.TaxId.Trim() == RentalDocumentSettings.DemonstrationTaxId
                ? "Mã số thuế 0000000000 chỉ dùng cho hồ sơ mô phỏng. Hãy nhập mã số thuế của doanh nghiệp."
                : "Mã số thuế chưa hợp lệ."));
        if (errors.Count > 0) throw new ValidationException(errors);

        var terms = input.Terms.Trim();
        if (RentalTermsContent.ReadForPublication(terms, out var error) is null)
            throw new ValidationException([new ValidationFailure("terms", error!)]);
        return (taxId!, terms);
    }

    private async Task<int> InsertTermsAsync(int user, TermsInput input, CancellationToken ct,
        int? policyId = null, DateTimeOffset? publishedAt = null)
    {
        var (taxId, terms) = ValidateTerms(input);
        var version = new RentalTermsVersion
        {
            Company = input.Company.Trim(), Address = input.Address.Trim(), TaxId = taxId!,
            Representative = input.Representative.Trim(), Contact = input.Contact.Trim(), Terms = terms,
            VideoPolicyVersion = RentalTermsVersion.FirstWeekVideoPolicy, NonPaymentForfeiture = RentalTermsContent.HasForfeiture(terms),
            AuthorId = user, CreatedAt = publishedAt ?? clock.GetUtcNow(), DepositPolicyVersionId = policyId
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
        var articles = RentalTermsContent.ReadForPublication(terms.Terms) ?? throw new ConflictException(RentalTermsContent.ReviewMessage);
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
        var rateBps = await (from payment in db.Set<PayOsTransaction>()
                             join deposit in db.Set<RentalDeposit>() on payment.RentalStockHoldId equals (int?)deposit.HoldId
                             where payment.Id == rental.DepositTransactionId && deposit.RentalVnd == rental.RentalVnd &&
                                 deposit.DepositVnd == rental.DepositVnd && deposit.CropFlexFeeVnd == rental.CropFlexVnd &&
                                 deposit.RemainingVnd == rental.BalanceVnd
                             select (int?)deposit.RateBps).SingleOrDefaultAsync(ct);
        var (content, pdf) = RenderAgreement(rental, snapshot, terms, articles, approved.Details, version, rateBps,
            IsDemonstration);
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
            ElectronicRentalPdf.DemonstrationPrefix(document.Content) +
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
        var document = await Scope(actor).AsNoTracking().Where(x => x.Id == id)
            .Select(x => new
            {
                Bytes = x.Documents.Where(d => d.Version == version && (actor.Admin || d.RevokedAt == null))
                    .Select(d => confirmation ? d.ConfirmationPdf : d.Pdf).SingleOrDefault()
            }).SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy hợp đồng.");
        return document.Bytes ?? throw new NotFoundException("Tài liệu chưa được phát hành.");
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
        var needsTermsReview = doc is null && terms is not null && RentalTermsContent.ReadForPublication(terms.Terms) is null;
        return new(rental.Id, rental.ProposalId, rental.RequestId, job?.Id, rental.AcceptanceId, ReadSnapshot(rental),
            rental.RentalVnd, rental.DepositVnd, rental.CropFlexVnd, rental.BalanceVnd, status, actor.Admin,
            actor.Admin && doc is null && rental.RequestId.HasValue && terms is not null && !needsTermsReview && profileStatus == "APPROVED", !actor.Admin && doc is { AcceptedAt: null },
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
