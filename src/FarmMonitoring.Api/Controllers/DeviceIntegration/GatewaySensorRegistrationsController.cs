using System.Globalization;
using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Features.Equipment;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/gateways/{uavGatewayId:int}/sensor-gateways")]
[Authorize(Policy = AccessPolicies.ManageDevices)]
[Produces("application/json")]
public sealed class GatewaySensorRegistrationsController(GatewaySensorRegistrationService registrations) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<GatewaySensorRegistrationResponse>>>> List(
        int uavGatewayId, [FromQuery] bool includeHistory = false, CancellationToken ct = default) =>
        Ok(ApiResponse<IReadOnlyList<GatewaySensorRegistrationResponse>>.Ok(
            await registrations.ListAsync(uavGatewayId, includeHistory, ct)));

    [HttpGet("esp8266")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ApiResponse<IReadOnlyList<EspRegistration>>> Esp(int uavGatewayId,
        [FromQuery] bool history = false, CancellationToken ct = default) =>
        ApiResponse<IReadOnlyList<EspRegistration>>.Ok(await registrations.ListEspAsync(uavGatewayId, history, ct));

    [HttpPost]
    [ProducesResponseType<ApiResponse<GatewaySensorRegistrationResponse>>(StatusCodes.Status201Created)]
    public async Task<ActionResult<ApiResponse<GatewaySensorRegistrationResponse>>> Register(
        int uavGatewayId, RegisterSensorGatewayRequest request, CancellationToken ct)
    {
        var result = await registrations.RegisterAsync(uavGatewayId, request, ct);
        return StatusCode(StatusCodes.Status201Created, ApiResponse<GatewaySensorRegistrationResponse>.Ok(result));
    }

    [HttpDelete("{sensorGatewayId:int}")]
    public async Task<ActionResult<ApiResponse<GatewaySensorRegistrationResponse>>> Revoke(
        int uavGatewayId, int sensorGatewayId, CancellationToken ct) =>
        Ok(ApiResponse<GatewaySensorRegistrationResponse>.Ok(
            await registrations.RevokeAsync(uavGatewayId, sensorGatewayId, ct)));
}

[ApiController]
[Route("api/device/gateways/{gatewayId:int}/collection-targets")]
[Authorize(AuthenticationSchemes = DeviceAuthenticationHandler.SchemeName)]
[Produces("application/json")]
public sealed class DeviceCollectionTargetsController(GatewaySensorRegistrationService registrations) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CollectionTargetResponse>>>> Get(int gatewayId, CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<CollectionTargetResponse>>.Ok(await registrations.AuthorizedTargetsAsync(
            gatewayId, int.Parse(User.FindFirst("gateway_id")!.Value, CultureInfo.InvariantCulture), ct)));
}
