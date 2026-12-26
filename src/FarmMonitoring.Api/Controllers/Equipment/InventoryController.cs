using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Domain.Entities;
using System.Security.Cryptography;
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
    [HttpGet("registration-candidates")]
    public async Task<ApiPageResponse<RegistrationCandidate>> RegistrationCandidates([FromServices] EquipmentService equipment,
        [FromQuery] string deploymentRole, [FromQuery] PageQuery query, CancellationToken ct) =>
        ApiPageResponse<RegistrationCandidate>.From(await equipment.RegistrationCandidatesAsync(deploymentRole, query, ct));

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

    [HttpDelete("products/{id:int}")]
    public async Task<IActionResult> DeleteType(int id, CancellationToken ct)
    {
        await inventory.DeleteTypeAsync(id, current.UserId!.Value, ct);
        return NoContent();
    }

    [HttpPut("devices/{id:int}")]
    public async Task<IActionResult> UpdateDevice(int id, UpdateInventoryDeviceRequest request, CancellationToken ct)
    {
        await inventory.UpdateDeviceAsync(id, request, ct);
        return NoContent();
    }

    [HttpGet("products/{id:int}/devices")]
    public async Task<ApiPageResponse<InventoryDevice>> Devices(int id, string? search, InventoryDeviceStatus? status,
        string? batch, DateOnly? date, CancellationToken ct, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? batchKey = null, [FromQuery] bool unbatched = false)
    {
        var paging = new PageQuery { Page = page, PageSize = pageSize, Search = search };
        await pages.ValidateAndThrowAsync(paging, ct);
        return ApiPageResponse<InventoryDevice>.From(await inventory.DevicesAsync(id, search, status, batch, date, paging, ct, batchKey, unbatched));
    }

    [HttpGet("categories")]
    public async Task<ApiResponse<StockCategory[]>> Categories(CancellationToken ct) =>
        ApiResponse<StockCategory[]>.Ok(await inventory.CategoriesAsync(ct));

    [HttpPost("categories")]
    public async Task<ApiResponse<StockCategory>> CreateCategory(SaveCategoryRequest request, CancellationToken ct) =>
        ApiResponse<StockCategory>.Ok(await inventory.SaveCategoryAsync(null, request, ct));

    [HttpPut("categories/{id:int}")]
    public async Task<ApiResponse<StockCategory>> RenameCategory(int id, SaveCategoryRequest request, CancellationToken ct) =>
        ApiResponse<StockCategory>.Ok(await inventory.SaveCategoryAsync(id, request, ct));

    [HttpGet("batches")]
    public async Task<ApiPageResponse<StockBatch>> Batches(string? search, CancellationToken ct,
        [FromQuery] int? productId = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        var paging = new PageQuery { Page = page, PageSize = pageSize, Search = search };
        await pages.ValidateAndThrowAsync(paging, ct);
        return ApiPageResponse<StockBatch>.From(await inventory.BatchesAsync(productId, paging, ct));
    }

    [HttpGet("history")]
    public async Task<ApiPageResponse<StockEvent>> History(string? search, [FromQuery] PageQuery page, CancellationToken ct,
        [FromQuery] int? movementId = null)
    {
        await pages.ValidateAndThrowAsync(page, ct);
        return ApiPageResponse<StockEvent>.From(await inventory.HistoryAsync(search, page, ct, movementId));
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
            throw new ValidationException([new("entries", "Mỗi phiếu nhập thủ công nhận một SKU. Dùng Quantity để nhập nhiều thiết bị cùng lô.")]);
        return ApiResponse<int>.Ok(await inventory.ImportAsync(request.Entries, current.UserId!.Value, ct,
            newType: request.NewType, quantity: request.Quantity, serials: request.Serials, requestId: request.RequestId));
    }

    [HttpGet("imports/template")]
    public async Task<IActionResult> Template(CancellationToken ct) => File(
        InventoryThreeSheetWorkbook.Template(await inventory.CategoriesAsync(ct), await inventory.ProductsAsync(false, ct)),
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "NhapKho.xlsx");

    [HttpPost("imports/excel/preview")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    public async Task<ApiResponse<InventoryWorkbookPreview>> PreviewExcel(IFormFile file, CancellationToken ct)
    {
        using var stream = await ReadExcelAsync(file, ct);
        return ApiResponse<InventoryWorkbookPreview>.Ok(await inventory.PreviewWorkbookAsync(InventoryThreeSheetWorkbook.Read(stream), ct));
    }

    [HttpPost("imports/excel")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    public async Task<ApiResponse<InventoryWorkbookResult>> ConfirmExcel(IFormFile file, CancellationToken ct)
    {
        using var stream = await ReadExcelAsync(file, ct);
        var hash = Convert.ToHexString(SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length))));
        return ApiResponse<InventoryWorkbookResult>.Ok(await inventory.ImportWorkbookAsync(InventoryThreeSheetWorkbook.Read(stream),
            current.UserId!.Value, Path.GetFileName(file.FileName), hash, ct));
    }

    private static async Task<MemoryStream> ReadExcelAsync(IFormFile file, CancellationToken ct)
    {
        if (file.Length is <= 0 or > 1_500_000 || file.FileName.Length > 255 ||
            !string.Equals(Path.GetExtension(file.FileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new FluentValidation.ValidationException("Chọn một tệp .xlsx nhỏ hơn 1,5 MB.");
        var input = new MemoryStream((int)file.Length);
        try
        {
            await file.CopyToAsync(input, ct);
            input.Position = 0;
            return input;
        }
        catch
        {
            await input.DisposeAsync();
            throw;
        }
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
            x.TechnicalSpecifications, x.InventoryDeviceTypeId, x.PublicContentId, x.DeploymentRole,
            x.DriverCode, x.SensorBoardCode)).ToArray());
    }

    [HttpGet("{id:int}/image")]
    public async Task<IActionResult> Image(int id, CancellationToken ct)
    {
        var image = await inventory.ProductImageAsync(id, ct, publicProduct: true);
        return image is null ? NotFound() : File(image.Content, image.ContentType);
    }
}
