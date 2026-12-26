using System.Globalization;
using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Features.Sensors;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DeviceBootstrapController(DeviceBootstrapService bootstrap, InstallationBootstrapService installation,
    IInstallationFieldRepository field, ICurrentUser current, TimeProvider clock) : ControllerBase
{
    [HttpGet("api/installation-jobs/{jobId:int}/field-work/sensor-gateways/{serialId:int}/bootstrap")]
    [Authorize(Policy = AccessPolicies.OperationalUser)]
    public async Task<ApiResponse<DeviceBootstrap>> Installation(int jobId, int serialId, CancellationToken ct) =>
        ApiResponse<DeviceBootstrap>.Ok(await installation.ReadAsync(jobId, serialId,
            current.UserId ?? throw new AuthException("Cần đăng nhập."), ct));

    [HttpGet("api/installation-jobs/{jobId:int}/device-setup/{serialId:int}")]
    [Authorize(Policy = AccessPolicies.OperationalUser)]
    public async Task<ApiResponse<DeviceSetupView>> Setup(int jobId, int serialId, CancellationToken ct)
    {
        var actor = current.UserId ?? throw new AuthException("Cần đăng nhập.");
        return ApiResponse<DeviceSetupView>.Ok(await installation.SetupAsync(jobId, serialId, actor, ct));
    }

    [HttpPost("api/installation-jobs/{jobId:int}/device-setup/{serialId:int}/prepare")]
    [Authorize(Policy = AccessPolicies.OperationalUser)]
    [RequestSizeLimit(73728)]
    public async Task<ApiResponse<FieldConfigurationVersion>> Prepare(int jobId, int serialId, FieldClusterInput input, CancellationToken ct)
    {
        if (input.SetupSensors is null) throw new FluentValidation.ValidationException("Cần xác nhận cảm biến và GPIO.");
        return ApiResponse<FieldConfigurationVersion>.Ok(await field.SaveClusterAsync(jobId, serialId,
            current.UserId ?? throw new AuthException("Cần đăng nhập."), input, clock.GetUtcNow(), ct));
    }

    [HttpPost("api/installation-jobs/{jobId:int}/device-setup/{serialId:int}/wireless")]
    [Authorize(Policy = AccessPolicies.OperationalUser)]
    [RequestSizeLimit(1024)]
    public async Task<ApiResponse<EspPairingView>> Wireless(int jobId, int serialId, EspPairingCommand input,
        [FromServices] EspPairingService pairing, CancellationToken ct) =>
        ApiResponse<EspPairingView>.Ok(await pairing.TechnicianAsync(jobId, serialId,
            current.UserId ?? throw new AuthException("Cần đăng nhập."), input, ct));

    [HttpPost("api/device/gateways/{gatewayId:int}/wireless-setup")]
    [Authorize(AuthenticationSchemes = DeviceAuthenticationHandler.SchemeName)]
    [RequestSizeLimit(1024)]
    public async Task<ApiResponse<EspPairingView>> WirelessDevice(int gatewayId, EspPairingCommand input,
        [FromServices] EspPairingService pairing, CancellationToken ct)
    {
        RequireGateway(gatewayId);
        return ApiResponse<EspPairingView>.Ok(await pairing.PiAsync(gatewayId, input, ct));
    }

    [HttpGet("api/device/gateways/{gatewayId:int}/installation-setup-targets")]
    [Authorize(AuthenticationSchemes = DeviceAuthenticationHandler.SchemeName)]
    public async Task<ApiResponse<InstallationBootstrapTarget[]>> ManagedTargets(int gatewayId, CancellationToken ct)
    {
        RequireGateway(gatewayId);
        return ApiResponse<InstallationBootstrapTarget[]>.Ok(await field.ManagedSetupTargetsAsync(gatewayId, clock.GetUtcNow(), ct));
    }

    [HttpPost("api/device/gateways/{gatewayId:int}/installation-jobs/{jobId:int}/sensor-bootstrap/{serialId:int}/reconcile")]
    [Authorize(AuthenticationSchemes = DeviceAuthenticationHandler.SchemeName)]
    public async Task<ApiResponse<DynamicSensorRevision>> Reconcile(int gatewayId, int jobId, int serialId, CancellationToken ct)
    {
        RequireGateway(gatewayId);
        return ApiResponse<DynamicSensorRevision>.Ok(await field.ReconcileSetupAsync(gatewayId, jobId, serialId, clock.GetUtcNow(), ct));
    }

    private void RequireGateway(int gatewayId)
    {
        if (gatewayId != int.Parse(User.FindFirst("gateway_id")!.Value, CultureInfo.InvariantCulture))
            throw AccessDeniedException.OutsideScope();
    }

    [HttpGet("api/device/gateways/{gatewayId:int}/installation-jobs/{jobId:int}/bootstrap-targets")]
    [Authorize(AuthenticationSchemes = DeviceAuthenticationHandler.SchemeName)]
    public async Task<ApiResponse<InstallationBootstrapTarget[]>> Targets(int gatewayId, int jobId, CancellationToken ct)
    {
        RequireGateway(gatewayId);
        return ApiResponse<InstallationBootstrapTarget[]>.Ok(await field.InstallationBootstrapTargetsAsync(jobId, gatewayId, clock.GetUtcNow(), ct));
    }

    [HttpPut("api/device/gateways/{gatewayId:int}/installation-jobs/{jobId:int}/sensor-bootstrap/{sensorGatewayId:int}")]
    [Authorize(AuthenticationSchemes = DeviceAuthenticationHandler.SchemeName)]
    [RequestSizeLimit(2048)]
    public async Task<ApiResponse<bool>> PublishInstallation(int gatewayId, int jobId, int sensorGatewayId, DeviceBootstrap input, CancellationToken ct)
    {
        RequireGateway(gatewayId);
        await installation.PublishAsync(jobId, gatewayId, sensorGatewayId, input, ct);
        return ApiResponse<bool>.Ok(true);
    }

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
