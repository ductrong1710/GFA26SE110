using System.Globalization;
using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/device/gateways/{gatewayId:int}/sensor-configurations")]
[Authorize(AuthenticationSchemes = DeviceAuthenticationHandler.SchemeName)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SensorProvisioningController(IInstallationFieldRepository field, TimeProvider clock) : ControllerBase
{
    private void RequireGateway(int id)
    {
        if (id != int.Parse(User.FindFirst("gateway_id")!.Value, CultureInfo.InvariantCulture))
            throw AccessDeniedException.OutsideScope();
    }
    [HttpGet]
    public async Task<ApiResponse<SensorProvisioningOffer[]>> Get(int gatewayId, CancellationToken ct, [FromQuery] int afterId = 0)
    {
        RequireGateway(gatewayId);
        return ApiResponse<SensorProvisioningOffer[]>.Ok(await field.SensorProvisioningAsync(gatewayId, afterId, clock.GetUtcNow(), ct));
    }
    [HttpPost("{configurationId:int}/ack")]
    [RequestSizeLimit(2048)]
    public async Task<ApiResponse<SensorProvisioningOffer>> Ack(int gatewayId, int configurationId, SensorProvisioningAck input, CancellationToken ct)
    {
        RequireGateway(gatewayId);
        return ApiResponse<SensorProvisioningOffer>.Ok(await field.AcknowledgeSensorProvisioningAsync(gatewayId, configurationId, input, clock.GetUtcNow(), ct));
    }
}
