using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/service-jobs/{jobId:int}/material-requests")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Authorize(Policy = AccessPolicies.OperationalUser)]
[ProducesResponseType(typeof(ApiError), StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
public sealed class ServiceMaterialsController(ServiceMaterialService service) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<ServiceMaterialDetail>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<ServiceMaterialDetail>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ServiceMaterialDetail>>> Submit(int jobId, CreateServiceMaterialRequest request, CancellationToken ct)
    {
        var (detail, created) = await service.SubmitAsync(jobId, request, ct);
        var response = ApiResponse<ServiceMaterialDetail>.Ok(detail);
        return created ? CreatedAtAction(nameof(Get), new { jobId, id = detail.Id }, response) : Ok(response);
    }

    [HttpPost("{id:int}/quantity-review")]
    [ProducesResponseType(typeof(ApiResponse<ServiceMaterialDetail>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<ServiceMaterialDetail>>> Review(int jobId, int id, ReviewMaterialQuantity review, CancellationToken ct) =>
        Ok(ApiResponse<ServiceMaterialDetail>.Ok(await service.ReviewAsync(jobId, id, review, ct)));

    [HttpPost("{id:int}/versions")]
    [ProducesResponseType(typeof(ApiResponse<ServiceMaterialDetail>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ServiceMaterialDetail>>> Revise(int jobId, int id, ReviseServiceMaterialRequest request, CancellationToken ct) =>
        Ok(ApiResponse<ServiceMaterialDetail>.Ok(await service.ReviseAsync(jobId, id, request, ct)));

    [HttpPost("{id:int}/serials")]
    [ProducesResponseType(typeof(ApiResponse<ServiceMaterialDetail>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<ServiceMaterialDetail>>> SelectSerials(int jobId, int id, SelectMaterialSerials request, CancellationToken ct) =>
        Ok(ApiResponse<ServiceMaterialDetail>.Ok(await service.SelectSerialsAsync(jobId, id, request, ct)));

    [HttpPost("{id:int}/issue-review")]
    [ProducesResponseType(typeof(ApiResponse<ServiceMaterialDetail>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<ServiceMaterialDetail>>> ReviewIssue(int jobId, int id, ReviewMaterialQuantity review, CancellationToken ct) =>
        Ok(ApiResponse<ServiceMaterialDetail>.Ok(await service.ReviewIssueAsync(jobId, id, review, ct)));

    [HttpPost("{id:int}/cancel")]
    [ProducesResponseType(typeof(ApiResponse<ServiceMaterialDetail>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<ServiceMaterialDetail>>> Cancel(int jobId, int id, CancelServiceMaterial request, CancellationToken ct) =>
        Ok(ApiResponse<ServiceMaterialDetail>.Ok(await service.CancelAsync(jobId, id, request, ct)));

    [HttpGet("products")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ServiceMaterialProduct>>>> Products(int jobId, CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<ServiceMaterialProduct>>.Ok(await service.ProductsAsync(jobId, ct)));

    [HttpGet]
    [ProducesResponseType(typeof(ApiPageResponse<ServiceMaterialSummary>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiPageResponse<ServiceMaterialSummary>>> List(int jobId, [FromQuery] PageQuery query, CancellationToken ct) =>
        Ok(ApiPageResponse<ServiceMaterialSummary>.From(await service.ListAsync(jobId, query, ct)));

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(ApiResponse<ServiceMaterialDetail>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<ServiceMaterialDetail>>> Get(int jobId, int id, CancellationToken ct) =>
        Ok(ApiResponse<ServiceMaterialDetail>.Ok(await service.GetAsync(jobId, id, ct)));
}
