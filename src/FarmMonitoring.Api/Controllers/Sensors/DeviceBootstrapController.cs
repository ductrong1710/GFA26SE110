using System.Globalization;
using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Features.Sensors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DeviceBootstrapController(DeviceBootstrapService bootstrap) : ControllerBase
{
    [HttpGet("api/sensor-nodes/{nodeId:int}/bootstrap")]
    [Authorize(Policy = AccessPolicies.ManageDevices)]
    public async Task<ApiResponse<DeviceBootstrap>> Get(int nodeId, CancellationToken ct) =>
        ApiResponse<DeviceBootstrap>.Ok(await bootstrap.ReadAsync(nodeId, ct));

    [HttpPut("api/device/gateways/{gatewayId:int}/sensor-bootstrap/{sensorGatewayId:int}")]
    [Authorize(AuthenticationSchemes = DeviceAuthenticationHandler.SchemeName)]
    [RequestSizeLimit(2048)]
    public async Task<ApiResponse<bool>> Publish(int gatewayId, int sensorGatewayId, DeviceBootstrap input, CancellationToken ct)
    {
        await bootstrap.PublishAsync(gatewayId, int.Parse(User.FindFirst("gateway_id")!.Value, CultureInfo.InvariantCulture), sensorGatewayId, input, ct);
        return ApiResponse<bool>.Ok(true);
    }
}
