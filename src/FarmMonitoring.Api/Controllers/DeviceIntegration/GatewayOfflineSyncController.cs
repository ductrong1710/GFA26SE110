using System.Globalization;
using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Features.Sync;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/device/gateways/{gatewayId:int}")]
[Authorize(AuthenticationSchemes = DeviceAuthenticationHandler.SchemeName)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Produces("application/json")]
[ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
[ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
[ProducesResponseType<ApiError>(StatusCodes.Status422UnprocessableEntity)]
public sealed class GatewayOfflineSyncController(OfflineCollectionService offline) : ControllerBase
{
    private int AuthenticatedGateway => int.Parse(User.FindFirst("gateway_id")!.Value, CultureInfo.InvariantCulture);

    [HttpPost("time-anchor")]
    [ProducesResponseType<ApiResponse<GatewayTimeAnchorResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<GatewayTimeAnchorResponse>>> TimeAnchor(
        int gatewayId, GatewayTimeAnchorRequest request, CancellationToken ct) =>
        Ok(ApiResponse<GatewayTimeAnchorResponse>.Ok(
            await offline.CreateTimeAnchorAsync(gatewayId, AuthenticatedGateway, request, ct)));

    [HttpPost("offline-grants")]
    [RequestSizeLimit(250_000)]
    [ProducesResponseType<ApiResponse<OfflineGrantResponse>>(StatusCodes.Status201Created)]
    public async Task<ActionResult<ApiResponse<OfflineGrantResponse>>> IssueGrant(
        int gatewayId, OfflineGrantRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, ApiResponse<OfflineGrantResponse>.Ok(
            await offline.IssueGrantAsync(gatewayId, AuthenticatedGateway, request, ct)));

    [HttpGet("offline-grants/{grantId:guid}")]
    [ProducesResponseType<ApiResponse<OfflineGrantResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<OfflineGrantResponse>>> RecoverGrant(
        int gatewayId, Guid grantId, CancellationToken ct) =>
        Ok(ApiResponse<OfflineGrantResponse>.Ok(
            await offline.RecoverGrantAsync(gatewayId, AuthenticatedGateway, grantId, ct)));
}
