using FarmMonitoring.Application.Common;
using FluentValidation;
using FarmMonitoring.Domain.Entities;
using System.Text.Json.Serialization;

namespace FarmMonitoring.Application.Features.PublicInformation;

public sealed record PublicEntry(int Id, string Kind, string Title, string Body, decimal? EstimatedMonthlyRentVnd, bool HasImage,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? ReplacementPriceVnd = null, int PriceRevision = 1,
    string? Sku = null, string? Model = null, string? MeasurementsJson = null, string? TechnicalSpecifications = null,
    bool AllowRental = false, bool Available = true, string? SupplyStatus = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? AvailableQuantity = null);
public sealed record PublicImage(string ContentType, byte[] Content);

public sealed record ManagedEntry(int Id, string Kind, string Title, string Body, decimal? EstimatedMonthlyRentVnd,
    bool HasImage, bool Published, int Revision, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? ReplacementPriceVnd = null,
    string? Sku = null, string? Model = null, string? MeasurementsJson = null, string? TechnicalSpecifications = null,
    bool AllowRental = false, bool Available = true);
public sealed record PublicContentRequest(int ExpectedRevision, string Kind, string Title, string Body, decimal? EstimatedMonthlyRentVnd,
    EvidenceImageData? Image, bool RemoveImage, decimal? ReplacementPriceVnd = null, string? Sku = null, string? Model = null,
    string? MeasurementsJson = null, string? TechnicalSpecifications = null, bool AllowRental = false, bool Available = true,
    int? InventoryDeviceTypeId = null, bool PublishOnSave = false, bool ConfirmSpecifications = false);
public sealed record PublicationRequest(int ExpectedRevision, bool ConfirmSpecifications = false);

public interface IPublicContentRepository
{
    Task<PagedResult<ManagedEntry>> ManagedAsync(PageQuery page, PublicContentKind? kind, CancellationToken ct);
    Task<IReadOnlyList<ManagedEntry>> ManagedContactsAsync(CancellationToken ct);
    Task<PublicContentKind?> KindAsync(int id, CancellationToken ct);
    Task<ManagedEntry> SaveAsync(int? id, PublicContentRequest request, PublicContentKind kind, EvidenceImage? image, CancellationToken ct);
    Task<ManagedEntry> PublishAsync(int id, int revision, bool publish, CancellationToken ct, bool confirmSpecifications = false);
    Task<PagedResult<PublicEntry>> PublishedAsync(PageQuery page, CancellationToken ct);
    Task<PagedResult<PublicEntry>> PublishedAsync(PageQuery page, PublicContentKind kind, CancellationToken ct);
    Task<IReadOnlyList<PublicEntry>> PublishedAsync(PublicContentKind kind, CancellationToken ct);
    Task<PublicEntry?> PublishedDeviceAsync(int id, CancellationToken ct);
    Task<PublicImage?> PublishedImageAsync(int id, CancellationToken ct);
}

public sealed class PublicContentService(IPublicContentRepository repository, IValidator<PageQuery> pages)
{
    public async Task<PagedResult<PublicEntry>> PublishedAsync(PageQuery page, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(page, ct);
        return await repository.PublishedAsync(page, ct);
    }
    public async Task<PagedResult<PublicEntry>> PublishedAsync(PageQuery page, PublicContentKind kind, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(page, ct);
        return await repository.PublishedAsync(page, kind, ct);
    }
    public Task<IReadOnlyList<PublicEntry>> PublishedAsync(PublicContentKind kind, CancellationToken ct) =>
        repository.PublishedAsync(kind, ct);
    public Task<PublicEntry?> PublishedDeviceAsync(int id, CancellationToken ct) =>
        repository.PublishedDeviceAsync(id, ct);
    public async Task<PagedResult<ManagedEntry>> ManagedAsync(PageQuery page, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(page, ct);
        return await repository.ManagedAsync(page, null, ct);
    }
    public async Task<PagedResult<ManagedEntry>> ManagedAsync(PageQuery page, PublicContentKind kind, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(page, ct);
        return await repository.ManagedAsync(page, kind, ct);
    }
    public Task<IReadOnlyList<ManagedEntry>> ManagedContactsAsync(CancellationToken ct) => repository.ManagedContactsAsync(ct);
    public Task<ManagedEntry> SaveAsync(int? id, PublicContentRequest request, CancellationToken ct)
    {
        if (!Enum.TryParse<PublicContentKind>(request.Kind, out var kind) || kind.ToString() != request.Kind || !Enum.IsDefined(kind))
            throw new ValidationException("Chọn danh mục thông tin công khai được hỗ trợ.");
        if (request.PublishOnSave && (kind != PublicContentKind.DEVICE || request.InventoryDeviceTypeId is null))
            throw new ValidationException("Chỉ lưu và công khai trực tiếp sản phẩm đã liên kết với kho.");
        if (request.ReplacementPriceVnd is decimal price &&
            (kind != PublicContentKind.COMPONENT || price < 0 || price >= 10000000000000000m || decimal.Round(price,2) != price))
            throw new ValidationException("Chỉ được đặt giá thay thế cho linh kiện. Giá phải là số tiền không âm bằng đồng Việt Nam, có tối đa hai chữ số thập phân.");
        if ((kind != PublicContentKind.DEVICE || request.InventoryDeviceTypeId is null) &&
            (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 200) ||
            string.IsNullOrWhiteSpace(request.Body) || request.Body.Length > 4000)
            throw new ValidationException("Nhập tiêu đề tối đa 200 ký tự và nội dung tối đa 4.000 ký tự.");
        if (request.EstimatedMonthlyRentVnd is decimal rent && (kind != PublicContentKind.DEVICE || rent < 0 ||
            rent >= 10000000000000000m || decimal.Round(rent, 2) != rent))
            throw new ValidationException("Chỉ thiết bị mới có giá thuê tháng dự kiến. Giá có tối đa hai chữ số thập phân.");
        if (kind == PublicContentKind.DEVICE)
        {
            if (request.Image is not null && !request.PublishOnSave || request.RemoveImage)
                throw new ValidationException("Chỉnh sửa ảnh thiết bị trong Quản lý kho.");
            if (request.InventoryDeviceTypeId is null && (string.IsNullOrWhiteSpace(request.Sku) || request.Sku.Trim().Length > 64 ||
                string.IsNullOrWhiteSpace(request.Model) || request.Model.Trim().Length > 120))
                throw new ValidationException("Nhập mã SKU và mẫu thiết bị.");
            if ((request.InventoryDeviceTypeId is not null || request.AllowRental) &&
                (request.EstimatedMonthlyRentVnd is not > 0 || decimal.Round(request.EstimatedMonthlyRentVnd.Value, 0) != request.EstimatedMonthlyRentVnd.Value))
                throw new ValidationException("Thiết bị cho thuê phải có giá tháng là số nguyên dương tính bằng đồng Việt Nam.");
            if (request.MeasurementsJson is { Length: > 1000 }) throw new ValidationException("Danh sách đại lượng đo quá dài.");
            if (request.InventoryDeviceTypeId is null && request.MeasurementsJson is { } measurements)
            {
                try
                {
                    var codes = System.Text.Json.JsonSerializer.Deserialize<string[]>(measurements) ?? [];
                    var allowed = new HashSet<string>(["soil_moisture", "air_temperature", "air_humidity"], StringComparer.Ordinal);
                    if (codes.Length == 0 || codes.Any(x => !allowed.Contains(x)) || codes.Distinct(StringComparer.Ordinal).Count() != codes.Length)
                        throw new ValidationException("Chọn ít nhất một đại lượng đo được hỗ trợ.");
                }
                catch (System.Text.Json.JsonException) { throw new ValidationException("Danh sách đại lượng đo không hợp lệ."); }
            }
        }
        if (id == null && request.ExpectedRevision != 0 || id != null && request.ExpectedRevision < 1)
            throw new ValidationException("Vui lòng cung cấp phiên bản hiện tại.");
        if (request.RemoveImage && request.Image != null) throw new ValidationException("Chọn thay ảnh hoặc xóa ảnh.");
        var image = request.Image == null ? null : EvidenceImages.Decode([request.Image]).Single();
        return repository.SaveAsync(id, request, kind, image, ct);
    }
    public async Task<ManagedEntry> SaveContactAsync(int? id, PublicContentRequest request, CancellationToken ct)
    {
        if (request.Kind != nameof(PublicContentKind.CONTACT))
            throw new ValidationException("Chức năng liên hệ chỉ chấp nhận nội dung thuộc loại liên hệ.");
        if (id is int entryId)
        {
            var kind = await repository.KindAsync(entryId, ct) ?? throw new NotFoundException("Không tìm thấy thông tin liên hệ.");
            if (kind != PublicContentKind.CONTACT) throw new NotFoundException("Không tìm thấy thông tin liên hệ.");
        }
        return await SaveAsync(id, request, ct);
    }
    public async Task<ManagedEntry> SaveForKindAsync(int? id, PublicContentRequest request, PublicContentKind kind, CancellationToken ct)
    {
        if (kind == PublicContentKind.CONTACT || request.Kind != kind.ToString())
            throw new ValidationException("Danh mục nội dung không phù hợp với chức năng này.");
        if (id is int entryId)
        {
            var existingKind = await repository.KindAsync(entryId, ct) ?? throw new NotFoundException("Không tìm thấy nội dung.");
            if (existingKind != kind) throw new NotFoundException("Không tìm thấy nội dung.");
        }
        return await SaveAsync(id, request, ct);
    }
    public Task<ManagedEntry> PublishAsync(int id, PublicationRequest request, bool publish, CancellationToken ct) =>
        repository.PublishAsync(id, request.ExpectedRevision, publish, ct, request.ConfirmSpecifications);

    public async Task<ManagedEntry> PublishContactAsync(int id, PublicationRequest request, bool publish, CancellationToken ct)
    {
        var kind = await repository.KindAsync(id, ct) ?? throw new NotFoundException("Không tìm thấy thông tin liên hệ.");
        if (kind != PublicContentKind.CONTACT) throw new NotFoundException("Không tìm thấy thông tin liên hệ.");
        return await repository.PublishAsync(id, request.ExpectedRevision, publish, ct);
    }

    public async Task<ManagedEntry> PublishForKindAsync(int id, PublicationRequest request, PublicContentKind kind, bool publish, CancellationToken ct)
    {
        var existingKind = await repository.KindAsync(id, ct) ?? throw new NotFoundException("Không tìm thấy nội dung.");
        if (existingKind != kind) throw new NotFoundException("Không tìm thấy nội dung.");
        return await repository.PublishAsync(id, request.ExpectedRevision, publish, ct, request.ConfirmSpecifications);
    }

    public async Task<PublicImage> ImageAsync(int id, CancellationToken ct)
    {
        var kind = await repository.KindAsync(id, ct);
        if (kind != PublicContentKind.DEVICE) throw new NotFoundException("Không tìm thấy ảnh công khai của thiết bị.");
        return await repository.PublishedImageAsync(id, ct) ?? throw new NotFoundException("Không tìm thấy ảnh công khai của thiết bị.");
    }
}
