using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/admin/inventory")]
[Authorize(Policy = AccessPolicies.ManageUsers)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InventoryController(IInventoryRepository inventory, ICurrentUser current, IValidator<PageQuery> pages) : ControllerBase
{
    [HttpGet("products")]
    public async Task<ApiResponse<StockProduct[]>> Products(CancellationToken ct) =>
        ApiResponse<StockProduct[]>.Ok(await inventory.ProductsAsync(false, ct));

    [HttpGet("publication-candidates")]
    public async Task<ApiResponse<StockProduct[]>> PublicationCandidates(CancellationToken ct) =>
        ApiResponse<StockProduct[]>.Ok(await inventory.PublicationCandidatesAsync(ct));

    [HttpGet("products/{id:int}/image")]
    public async Task<IActionResult> ProductImage(int id, CancellationToken ct)
    {
        var image = await inventory.ProductImageAsync(id, ct);
        return image is null ? NotFound() : File(image.Content, image.ContentType);
    }

    [HttpPut("products/{id:int}")]
    [RequestSizeLimit(3 * 1024 * 1024)]
    public async Task<IActionResult> UpdateType(int id, UpdateInventoryTypeRequest request, CancellationToken ct)
    {
        await inventory.UpdateTypeAsync(id, request, ct);
        return NoContent();
    }

    [HttpGet("products/{id:int}/devices")]
    public async Task<ApiPageResponse<InventoryDevice>> Devices(int id, string? search, InventoryDeviceStatus? status,
        string? batch, DateOnly? date, CancellationToken ct, [FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        var paging = new PageQuery { Page = page, PageSize = pageSize, Search = search };
        await pages.ValidateAndThrowAsync(paging, ct);
        return ApiPageResponse<InventoryDevice>.From(await inventory.DevicesAsync(id, search, status, batch, date, paging, ct));
    }

    [HttpGet("history")]
    public async Task<ApiPageResponse<StockEvent>> History(string? search, [FromQuery] PageQuery page, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(page, ct);
        return ApiPageResponse<StockEvent>.From(await inventory.HistoryAsync(search, page, ct));
    }

    [HttpGet("imports/{id:int}")]
    public async Task<ApiResponse<StockReceipt>> Receipt(int id, CancellationToken ct) =>
        ApiResponse<StockReceipt>.Ok(await inventory.ReceiptAsync(id, ct));

    [HttpGet("imports")]
    public async Task<ApiPageResponse<StockReceiptSummary>> Receipts(string? search, CancellationToken ct,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        var paging = new PageQuery { Page = page, PageSize = pageSize, Search = search };
        await pages.ValidateAndThrowAsync(paging, ct);
        return ApiPageResponse<StockReceiptSummary>.From(await inventory.ReceiptsAsync(paging, ct));
    }

    [HttpPost("imports")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    public async Task<ApiResponse<int>> Import(StockImportRequest request, CancellationToken ct)
    {
        if (request.Entries is not { Length: 1 })
            throw new ValidationException("Mỗi lần nhập thủ công chỉ nhận một thiết bị. Dùng Excel để nhập nhiều thiết bị.");
        return ApiResponse<int>.Ok(await inventory.ImportAsync(request.Entries, current.UserId!.Value, ct, newType: request.NewType));
    }

    [HttpPut("devices/{id:int}/status")]
    public async Task<IActionResult> ChangeStatus(int id, StockStatusRequest request, CancellationToken ct)
    {
        await inventory.ChangeStatusAsync(id, request, current.UserId!.Value, ct);
        return NoContent();
    }
}

[ApiController]
[Route("api/consultations/rental-catalog")]
[Authorize(Policy = AccessPolicies.ReadConsultations)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ConsultationRentalCatalogController(IInventoryRepository inventory) : ControllerBase
{
    [HttpGet]
    public async Task<ApiResponse<RentalCatalogProduct[]>> List(CancellationToken ct)
    {
        var rows = await inventory.ProductsAsync(true, ct);
        return ApiResponse<RentalCatalogProduct[]>.Ok(rows.Select(x => new RentalCatalogProduct(x.Id, x.Sku, x.Title,
            x.Model, x.EstimatedMonthlyRentVnd, x.MeasurementsJson, x.Revision, x.AvailableQuantity, x.HasImage,
            x.TechnicalSpecifications, x.InventoryDeviceTypeId, x.PublicContentId)).ToArray());
    }

    [HttpGet("{id:int}/image")]
    public async Task<IActionResult> Image(int id, CancellationToken ct)
    {
        var image = await inventory.ProductImageAsync(id, ct, publicProduct: true);
        return image is null ? NotFound() : File(image.Content, image.ContentType);
    }
}
