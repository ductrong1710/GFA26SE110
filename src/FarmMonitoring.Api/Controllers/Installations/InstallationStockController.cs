using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Interfaces;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Authorize(Policy = AccessPolicies.OperationalUser)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InstallationStockController(IInstallationStockRepository stock, ICurrentUser current,
    TimeProvider clock, IValidator<PageQuery> pages) : ControllerBase
{
    private int Actor => current.UserId ?? throw new AuthException("Cần đăng nhập.");

    [HttpGet("/api/installation-jobs/{jobId:int}/stock-preparation")]
    public async Task<ApiResponse<StockPreparationView>> Get(int jobId, CancellationToken ct) =>
        ApiResponse<StockPreparationView>.Ok(await stock.TechnicianViewAsync(jobId, Actor, ct));

    [HttpPost("/api/installation-jobs/{jobId:int}/stock-preparation/check-serial")]
    public async Task<ApiResponse<StockSerialCheck>> Check(int jobId, CheckStockSerial request, CancellationToken ct) =>
        ApiResponse<StockSerialCheck>.Ok(await stock.CheckAsync(jobId, Actor, request, ct));

    [HttpGet("/api/installation-jobs/{jobId:int}/stock-preparation/serials")]
    public async Task<ApiResponse<IReadOnlyList<string>>> Serials(int jobId, [FromQuery] int typeId,
        [FromQuery] int? proposalLineId, [FromQuery] string? search, CancellationToken ct) =>
        ApiResponse<IReadOnlyList<string>>.Ok(await stock.ListSerialsAsync(jobId, Actor, typeId, proposalLineId, search, ct));

    [HttpPost("/api/installation-jobs/{jobId:int}/stock-preparation/quantities")]
    public async Task<ApiResponse<StockPreparationView>> Quantities(int jobId, RequestStockQuantities request, CancellationToken ct) =>
        ApiResponse<StockPreparationView>.Ok(await stock.RequestQuantitiesAsync(jobId, Actor, request, clock.GetUtcNow(), ct));

    [HttpPost("/api/installation-jobs/{jobId:int}/stock-preparation/receive")]
    public async Task<ApiResponse<StockPreparationView>> Receive(int jobId, ConfirmStockPickup request, CancellationToken ct) =>
        ApiResponse<StockPreparationView>.Ok(await stock.ReceiveAsync(jobId, Actor, request, clock.GetUtcNow(), ct));

    [HttpPost("/api/installation-jobs/{jobId:int}/stock-preparation/discrepancy")]
    public async Task<ApiResponse<StockPreparationView>> Discrepancy(int jobId, StockDiscrepancy request, CancellationToken ct) =>
        ApiResponse<StockPreparationView>.Ok(await stock.FlagAsync(jobId, Actor, request, clock.GetUtcNow(), ct));

    [HttpPut("/api/installation-jobs/{jobId:int}/stock-preparation")]
    [RequestSizeLimit(256000)]
    public async Task<ApiResponse<StockPreparationView>> Save(int jobId, SaveStockPreparation request, CancellationToken ct) =>
        ApiResponse<StockPreparationView>.Ok(await stock.SaveAsync(jobId, Actor, request, false, clock.GetUtcNow(), ct));

    [HttpPost("/api/installation-jobs/{jobId:int}/stock-preparation/submit")]
    [RequestSizeLimit(256000)]
    public async Task<ApiResponse<StockPreparationView>> Submit(int jobId, SaveStockPreparation request, CancellationToken ct) =>
        ApiResponse<StockPreparationView>.Ok(await stock.SaveAsync(jobId, Actor, request, true, clock.GetUtcNow(), ct));

    [HttpGet("/api/installation-jobs/{jobId:int}/stock-preparation/types/{typeId:int}/image")]
    public async Task<IActionResult> Image(int jobId, int typeId, CancellationToken ct)
    {
        var photo = await stock.PhotoAsync(jobId, typeId, Actor, ct);
        return File(photo.Bytes, photo.ContentType);
    }

    [HttpGet("/api/admin/inventory/stock-requests")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<ApiPageResponse<StockPreparationSummary>> List([FromQuery] PageQuery query, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(query, ct);
        return ApiPageResponse<StockPreparationSummary>.From(await stock.ListAsync(Actor, query, ct));
    }

    [HttpGet("/api/admin/inventory/stock-requests/{id:int}")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<ApiResponse<StockPreparationView>> AdminView(int id, CancellationToken ct) =>
        ApiResponse<StockPreparationView>.Ok(await stock.AdminViewAsync(id, Actor, ct));

    [HttpPost("/api/admin/inventory/stock-requests/{id:int}/review")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<IActionResult> Review(int id, ReviewStockPreparation request, CancellationToken ct)
    {
        await stock.ReviewAsync(id, Actor, request, clock.GetUtcNow(), ct);
        return NoContent();
    }
}
