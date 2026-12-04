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
public sealed class InstallationGatewayConfigurationsController(IInstallationFieldRepository field, TimeProvider clock, IConfiguration configuration) : ControllerBase
{
    private int GatewayId => int.Parse(User.FindFirst("gateway_id")!.Value, CultureInfo.InvariantCulture);

    [HttpGet("/api/device/installation-tests")]
    public async Task<ApiResponse<InstallationTestView[]>> Tests(CancellationToken ct) =>
        ApiResponse<InstallationTestView[]>.Ok(await field.PollTestsAsync(GatewayId, clock.GetUtcNow(), ct));

    [HttpPost("/api/device/installation-tests/{attemptId:int}/events")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    public async Task<ApiResponse<InstallationTestDeviceResponse>> TestEvent(int attemptId, InstallationTestDeviceEvent input, CancellationToken ct)
    {
        var seconds = configuration.GetValue<int?>("InstallationTest:SyncTimeoutSeconds") ?? 120;
        return ApiResponse<InstallationTestDeviceResponse>.Ok(await field.TestDeviceEventAsync(GatewayId, attemptId, input,
            TimeSpan.FromSeconds(seconds > 0 ? seconds : 120), clock.GetUtcNow(), ct));
    }

    [HttpGet]
    public async Task<ApiResponse<FieldConfigurationVersion[]>> Get(CancellationToken ct) =>
        ApiResponse<FieldConfigurationVersion[]>.Ok(await field.DeviceConfigurationsAsync(GatewayId, clock.GetUtcNow(), ct));

    [HttpPost("{configurationId:int}/acknowledge")]
    public async Task<ApiResponse<FieldConfigurationVersion>> Acknowledge(int configurationId,
        FieldConfigurationAcknowledgement request, CancellationToken ct) =>
        ApiResponse<FieldConfigurationVersion>.Ok(await field.AcknowledgeConfigurationAsync(GatewayId, configurationId,
            request, clock.GetUtcNow(), ct));
}
