using System.Globalization;
using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.DeviceIntegration.DriverCatalog;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/admin/sensor-drivers")]
[Authorize(Policy = AccessPolicies.ManageDevices)]
[Produces("application/json")]
[ProducesResponseType<ApiError>(400)]
[ProducesResponseType<ApiError>(401)]
[ProducesResponseType<ApiError>(403)]
[ProducesResponseType<ApiError>(409)]
public sealed class DriverCatalogController(DriverCatalogService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiPageResponse<SensorDriverResponse>>> List([FromQuery] PageQuery page, CancellationToken ct) =>
        Ok(ApiPageResponse<SensorDriverResponse>.From(await service.ListAsync(page, null, ct)));
    [HttpGet("{driverCode}")]
    public async Task<ActionResult<ApiPageResponse<SensorDriverResponse>>> Get(string driverCode, [FromQuery] PageQuery page, CancellationToken ct) =>
        Ok(ApiPageResponse<SensorDriverResponse>.From(await service.ListAsync(page, driverCode, ct)));
    [HttpGet("reports/latest")]
    public async Task<ActionResult<ApiPageResponse<GatewayDriverReportResponse>>> Reports([FromQuery] PageQuery page, CancellationToken ct) =>
        Ok(ApiPageResponse<GatewayDriverReportResponse>.From(await service.ReportsAsync(page, ct)));
    [HttpGet("audit/events")]
    public async Task<ActionResult<ApiPageResponse<DriverCatalogAuditResponse>>> Audit([FromQuery] PageQuery page, CancellationToken ct) =>
        Ok(ApiPageResponse<DriverCatalogAuditResponse>.From(await service.AuditAsync(page, ct)));
    [HttpPost("manifests")]
    [RequestSizeLimit(73728)]
    public async Task<ActionResult<ApiResponse<DriverManifestResponse>>> Publish(PublishDriverManifestRequest request, CancellationToken ct) =>
        Ok(ApiResponse<DriverManifestResponse>.Ok(await service.PublishAsync(request, ct)));
    [HttpPatch("{driverCode}/status")]
    [RequestSizeLimit(2048)]
    public async Task<ActionResult<ApiResponse<SensorDriverResponse>>> SetStatus(string driverCode, DriverStatusRequest request, CancellationToken ct) =>
        Ok(ApiResponse<SensorDriverResponse>.Ok(await service.SetStatusAsync(driverCode, request, ct)));
}

[ApiController]
[Route("api/device/gateways/{gatewayId:int}/driver-catalog")]
[Authorize(AuthenticationSchemes = DeviceAuthenticationHandler.SchemeName)]
[Produces("application/json")]
public sealed class DeviceDriverCatalogController(DriverCatalogService service) : ControllerBase
{
    [HttpPut]
    [RequestSizeLimit(73728)]
    [ProducesResponseType<ApiResponse<GatewayDriverReportResponse>>(200)]
    [ProducesResponseType<ApiError>(400)]
    [ProducesResponseType<ApiError>(401)]
    [ProducesResponseType<ApiError>(403)]
    [ProducesResponseType<ApiError>(409)]
    public async Task<ActionResult<ApiResponse<GatewayDriverReportResponse>>> Report(int gatewayId, ReportDriverManifestRequest request, CancellationToken ct) =>
        Ok(ApiResponse<GatewayDriverReportResponse>.Ok(await service.ReportAsync(gatewayId,
            int.Parse(User.FindFirst("gateway_id")!.Value, CultureInfo.InvariantCulture), request, ct)));
}
