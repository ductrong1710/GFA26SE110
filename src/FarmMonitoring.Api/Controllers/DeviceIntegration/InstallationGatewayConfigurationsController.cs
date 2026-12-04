using System.Globalization;
using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Features.Installations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/device/installation-configurations")]
[Authorize(AuthenticationSchemes = DeviceAuthenticationHandler.SchemeName)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InstallationGatewayConfigurationsController(IInstallationFieldRepository field, TimeProvider clock) : ControllerBase
{
    private int GatewayId => int.Parse(User.FindFirst("gateway_id")!.Value, CultureInfo.InvariantCulture);

    [HttpGet]
    public async Task<ApiResponse<FieldConfigurationVersion[]>> Get(CancellationToken ct) =>
        ApiResponse<FieldConfigurationVersion[]>.Ok(await field.DeviceConfigurationsAsync(GatewayId, clock.GetUtcNow(), ct));

    [HttpPost("{configurationId:int}/acknowledge")]
    public async Task<ApiResponse<FieldConfigurationVersion>> Acknowledge(int configurationId,
        FieldConfigurationAcknowledgement request, CancellationToken ct) =>
        ApiResponse<FieldConfigurationVersion>.Ok(await field.AcknowledgeConfigurationAsync(GatewayId, configurationId,
            request, clock.GetUtcNow(), ct));
}
