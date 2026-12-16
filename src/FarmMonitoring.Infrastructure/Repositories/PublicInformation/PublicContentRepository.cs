using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.PublicInformation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using FarmMonitoring.Domain.Entities;
using System.Linq.Expressions;
using System.Text.Json;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed class PublicContentRepository(AppDbContext db, TimeProvider clock) : IPublicContentRepository
{
    private const string ExistingDevicePost = "Thiết bị này đã có bài đăng sản phẩm. Vui lòng chỉnh sửa bài đăng hiện có.";
    public PublicContentRepository(AppDbContext db) : this(db,TimeProvider.System) { }
    private Expression<Func<PublicContent, ManagedEntry>> Summary => x =>
        new ManagedEntry(x.Id, x.Kind.ToString(), x.Title, x.Body, x.EstimatedMonthlyRentVnd,
            x.Kind == PublicContentKind.DEVICE && x.InventoryDeviceTypeId != null
                ? db.Set<InventoryDeviceType>().Any(t => t.Id == x.InventoryDeviceTypeId && t.ImageType != null)
                : x.ImageType != null, x.Published, x.Revision,
            x.Kind == PublicContentKind.COMPONENT ? x.ReplacementPriceVnd : null, x.Sku, x.Model, x.MeasurementsJson,
            x.Kind == PublicContentKind.DEVICE ? db.Set<InventoryDeviceType>().Where(t => t.Id == x.InventoryDeviceTypeId)
                .Select(t => t.TechnicalSpecifications).FirstOrDefault() : x.TechnicalSpecifications, x.AllowRental, x.Available);
    public async Task<PagedResult<ManagedEntry>> ManagedAsync(PageQuery page, PublicContentKind? kind, CancellationToken ct)
    {
        var rows = db.PublicContent.AsNoTracking();
        rows = kind.HasValue
            ? rows.Where(x => x.Kind == kind.Value)
            : rows.Where(x => x.Kind != PublicContentKind.CONTACT);
        var count = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(x => x.Id).Skip((page.Page - 1) * page.PageSize).Take(page.PageSize)
            .Select(Summary).ToArrayAsync(ct);
        return new(items, count, page.Page, page.PageSize);
    }

    public async Task<IReadOnlyList<ManagedEntry>> ManagedContactsAsync(CancellationToken ct) =>
        await db.PublicContent.AsNoTracking().Where(x => x.Kind == PublicContentKind.CONTACT)
            .OrderByDescending(x => x.Id).Select(Summary).ToArrayAsync(ct);

    public Task<PublicContentKind?> KindAsync(int id, CancellationToken ct) =>
        db.PublicContent.AsNoTracking().Where(x => x.Id == id).Select(x => (PublicContentKind?)x.Kind).SingleOrDefaultAsync(ct);

    private async Task<PublicContent> CurrentAsync(int id, int revision, CancellationToken ct)
    {
        var row = await db.PublicContent.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy nội dung.");
        if (row.Revision != revision || revision == int.MaxValue) throw new ConflictException("Tải lại phiên bản hiện tại của nội dung.");
        row.Revision++;
        return row;
    }
    public async Task<ManagedEntry> SaveAsync(int? id, PublicContentRequest request, PublicContentKind kind, EvidenceImage? image, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var row = id.HasValue ? await CurrentAsync(id.Value, request.ExpectedRevision, ct) : new PublicContent();
        var typeId = request.InventoryDeviceTypeId ?? row.InventoryDeviceTypeId;
        if (kind == PublicContentKind.DEVICE && (typeId is null || row.InventoryDeviceTypeId.HasValue && typeId != row.InventoryDeviceTypeId))
            throw new FluentValidation.ValidationException("Chọn thiết bị trong danh mục kho. Không đổi loại thiết bị của sản phẩm đã đăng.");
        var type = kind == PublicContentKind.DEVICE
            ? (await RentalStock.LockTypesAsync(db, [typeId!.Value], ct)).SingleOrDefault()
                ?? throw new NotFoundException("Không tìm thấy loại thiết bị trong kho.")
            : null;
        if (!id.HasValue && type is not null)
        {
            if (await db.PublicContent.AnyAsync(post => post.InventoryDeviceTypeId == type.Id, ct))
                throw new ConflictException(ExistingDevicePost);
            if (!type.Active || string.IsNullOrWhiteSpace(type.Sku) ||
                !await db.Set<InventoryDevice>().AnyAsync(device => device.ProductId == type.Id && device.Status == InventoryDeviceStatus.Available, ct))
                throw new ConflictException("Loại thiết bị đang không có hàng khả dụng để đăng sản phẩm mới.");
        }
        if (!id.HasValue) db.PublicContent.Add(row);
        row.Kind = kind;
        row.InventoryDeviceTypeId = type?.Id;
        row.Title = type?.Title ?? request.Title.Trim();
        row.Body = request.Body.Trim();
        row.EstimatedMonthlyRentVnd = request.EstimatedMonthlyRentVnd;
        row.ReplacementPriceVnd = kind == PublicContentKind.COMPONENT ? request.ReplacementPriceVnd : null;
        row.Sku = type?.Sku;
        row.Model = kind == PublicContentKind.DEVICE ? row.Model : null;
        row.MeasurementsJson = type?.MeasurementsJson;
        if (kind != PublicContentKind.DEVICE)
        {
            row.AllowRental = false;
            row.Available = true;
        }
        if (request.PublishOnSave && type is not null)
        {
            if (row.Published) throw new ConflictException("Sản phẩm đã công khai. Vui lòng tải lại kho.");
            if (request.TechnicalSpecifications != type.TechnicalSpecifications)
                throw new ConflictException("Thông số đã thay đổi. Tải lại kho để đối chiếu trước khi công khai.");
            if (image != null)
            {
                if (type.ImageType != null) throw new ConflictException("SKU đã có ảnh. Tải lại kho để xem ảnh mới.");
                db.Attach(type);
                type.Image = image.Content;
                type.ImageType = image.ContentType;
            }
            await PreparePublicationAsync(row, type, request.ConfirmSpecifications, ct);
            row.Published = true;
        }
        else if (image != null || request.RemoveImage)
        {
            row.Image = image?.Content;
            row.ImageType = image?.ContentType;
        }
        return await CommitAsync(row, transaction, ct);
    }
    public async Task<ManagedEntry> PublishAsync(int id, int revision, bool publish, CancellationToken ct, bool confirmSpecifications = false)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var row = await CurrentAsync(id, revision, ct);
        if (publish && row.Kind == PublicContentKind.DEVICE)
        {
            var type = row.InventoryDeviceTypeId is int typeId
                ? (await RentalStock.LockTypesAsync(db, [typeId], ct)).SingleOrDefault() : null;
            await PreparePublicationAsync(row, type, confirmSpecifications, ct);
        }
        if (row.Published == publish) throw new ConflictException("Nội dung đã ở trạng thái công bố được yêu cầu.");
        row.Published = publish;
        return await CommitAsync(row, transaction, ct);
    }

    private async Task PreparePublicationAsync(PublicContent row, InventoryDeviceType? type, bool confirmSpecifications, CancellationToken ct)
    {
        if (type is null || string.IsNullOrWhiteSpace(type.TechnicalSpecifications))
            throw new ConflictException("Bổ sung thông số kỹ thuật trong Quản lý kho trước khi công khai.");
        if (type.DeploymentRole is not ("UAV" or "UAV_GATEWAY" or "SENSOR_GATEWAY") &&
            JsonSerializer.Deserialize<string[]>(type.MeasurementsJson ?? "[]") is not { Length: > 0 })
            throw new ConflictException("Bổ sung chức năng đo trong Quản lý kho trước khi công khai.");
        if (!confirmSpecifications)
            throw new ConflictException("Xác nhận đã đối chiếu thông số với tài liệu kỹ thuật của nhà cung cấp.");
        row.SpecificationsConfirmedAt = clock.GetUtcNow();
        if (type is not { Active: true, ImageType: not null } ||
            string.IsNullOrWhiteSpace(row.Body) || row.EstimatedMonthlyRentVnd is not > 0 ||
            decimal.Truncate(row.EstimatedMonthlyRentVnd.Value) != row.EstimatedMonthlyRentVnd.Value ||
            !await db.Set<InventoryDevice>().AnyAsync(d => d.ProductId == type.Id && d.Status == InventoryDeviceStatus.Available, ct))
            throw new ConflictException("Cần thiết bị đang hoạt động, có hàng khả dụng, ảnh trong kho, mô tả và giá thuê hợp lệ trước khi công khai.");
        row.Available = true;
        row.AllowRental = true;
    }

    private async Task<ManagedEntry> CommitAsync(PublicContent row, IDbContextTransaction transaction, CancellationToken ct)
    {
        try {
            await db.SaveChangesAsync(ct);
            db.Set<PublicPriceVersion>().Add(new() { PublicContentId=row.Id,Revision=row.Revision,Title=row.Title,MonthlyRentVnd=row.EstimatedMonthlyRentVnd,
                ReplacementPriceVnd=row.ReplacementPriceVnd,Published=row.Published,RecordedAt=clock.GetUtcNow() });
            await db.SaveChangesAsync(ct);
            var summary = await db.PublicContent.AsNoTracking().Where(item => item.Id == row.Id).Select(Summary).SingleAsync(ct);
            await transaction.CommitAsync(ct);
            return summary;
        }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("Tải lại phiên bản hiện tại của nội dung."); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "IX_public_content_sku" or "IX_public_content_inventory_device_type_id" })
        { throw new ConflictException(ExistingDevicePost); }
    }
    public async Task<PagedResult<PublicEntry>> PublishedAsync(PageQuery page, CancellationToken ct)
    {
        return await PublishedAsync(page, null, ct);
    }

    public async Task<PagedResult<PublicEntry>> PublishedAsync(PageQuery page, PublicContentKind kind, CancellationToken ct)
    {
        return await PublishedAsync(page, (PublicContentKind?)kind, ct);
    }

    public async Task<IReadOnlyList<PublicEntry>> PublishedAsync(PublicContentKind kind, CancellationToken ct) =>
        await PublishedEntries(db.PublicContent.AsNoTracking().Where(x => x.Published && x.Kind == kind).OrderBy(x => x.Id))
            .ToArrayAsync(ct);

    public Task<PublicEntry?> PublishedDeviceAsync(int id, CancellationToken ct) =>
        PublishedEntries(db.PublicContent.AsNoTracking().Where(x => x.Id == id && x.Published && x.Kind == PublicContentKind.DEVICE))
            .SingleOrDefaultAsync(ct);

    private IQueryable<PublicEntry> PublishedEntries(IQueryable<PublicContent> entries)
    {
        var balances = RentalStock.Balances(db);
        return from x in entries
        let available = balances.Where(balance => balance.TypeId == x.InventoryDeviceTypeId)
            .Select(balance => (int?)balance.Available).FirstOrDefault() ?? 0
        select new PublicEntry(x.Id, x.Kind.ToString(), x.Title, x.Body, x.EstimatedMonthlyRentVnd,
                x.Kind == PublicContentKind.DEVICE && x.InventoryDeviceTypeId != null
                    ? db.Set<InventoryDeviceType>().Any(t => t.Id == x.InventoryDeviceTypeId && t.ImageType != null)
                    : x.ImageType != null, x.Kind == PublicContentKind.COMPONENT ? x.ReplacementPriceVnd : null, x.Revision,
                x.Sku, x.Model, x.MeasurementsJson,
                x.Kind == PublicContentKind.DEVICE ? db.Set<InventoryDeviceType>().Where(t => t.Id == x.InventoryDeviceTypeId)
                    .Select(t => t.TechnicalSpecifications).FirstOrDefault() : x.TechnicalSpecifications, x.AllowRental, x.Available,
                x.Kind != PublicContentKind.DEVICE ? null : !x.Available || !x.AllowRental || !(x.EstimatedMonthlyRentVnd > 0) ? "STOPPED" :
                available > 0 ? "IN_STOCK" : "OUT_OF_STOCK",
                x.Kind == PublicContentKind.DEVICE ? available : null);
    }

    private async Task<PagedResult<PublicEntry>> PublishedAsync(PageQuery page, PublicContentKind? kind, CancellationToken ct)
    {
        var published = db.PublicContent.AsNoTracking().Where(x => x.Published);
        published = published.Where(x => x.Kind != PublicContentKind.DEVICE || (x.Available && x.AllowRental && x.EstimatedMonthlyRentVnd > 0));
        published = kind.HasValue
            ? published.Where(x => x.Kind == kind.Value)
            : published.Where(x => x.Kind != PublicContentKind.CONTACT);
        var total = await published.CountAsync(ct);
        var entries = await PublishedEntries(published.OrderBy(x => x.Id).Skip((page.Page - 1) * page.PageSize).Take(page.PageSize))
            .ToArrayAsync(ct);
        return new(entries, total, page.Page, page.PageSize);
    }
    public Task<PublicImage?> PublishedImageAsync(int id, CancellationToken ct) =>
        (from product in db.PublicContent.AsNoTracking()
         join type in db.Set<InventoryDeviceType>() on product.InventoryDeviceTypeId equals (int?)type.Id into types
         from type in types.DefaultIfEmpty()
         where product.Id == id && product.Published && product.Kind == PublicContentKind.DEVICE
             && (product.InventoryDeviceTypeId == null ? product.ImageType != null : type.ImageType != null)
         select new PublicImage((product.InventoryDeviceTypeId == null ? product.ImageType : type.ImageType)!,
             (product.InventoryDeviceTypeId == null ? product.Image : type.Image)!)).SingleOrDefaultAsync(ct);
}
