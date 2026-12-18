using System.Globalization;
using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace FarmMonitoring.Api.Controllers;

[AttributeUsage(AttributeTargets.Class)]
internal sealed class GroundTestPreviewAttribute : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        if (!context.HttpContext.RequestServices.GetRequiredService<IHostEnvironment>().AllowsInstallationGroundTests())
            context.Result = new NotFoundResult();
    }

    public void OnResourceExecuted(ResourceExecutedContext context) { }
}

[ApiController, GroundTestPreview]
[Route("api/installation-jobs/{jobId:int}/field-work/ground-tests")]
[Authorize(Policy = AccessPolicies.OperationalUser)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InstallationGroundTestsController(IInstallationGroundTests tests, ICurrentUser user) : ControllerBase
{
    private int Actor => user.UserId ?? throw new AuthException("Cần đăng nhập.");

    [HttpGet]
    public async Task<ApiResponse<GroundSessionView[]>> List(int jobId, CancellationToken ct) =>
        ApiResponse<GroundSessionView[]>.Ok(await tests.GroundHistoryAsync(jobId, Actor, null, null, ct));

    [HttpGet("history")]
    public async Task<ApiResponse<GroundHistoryItem[]>> History(int jobId, CancellationToken ct) =>
        ApiResponse<GroundHistoryItem[]>.Ok(await tests.GroundIndexAsync(jobId, Actor, ct));

    [HttpGet("readiness")]
    public async Task<ApiResponse<GroundReadiness>> Readiness(int jobId, [FromQuery] int[] sensorGatewaySerialIds, CancellationToken ct) =>
        ApiResponse<GroundReadiness>.Ok(await tests.ReadinessAsync(jobId, Actor, sensorGatewaySerialIds, ct));

    [HttpGet("{sessionId:guid}")]
    public async Task<ApiResponse<GroundSessionView>> Detail(int jobId, Guid sessionId, CancellationToken ct) =>
        ApiResponse<GroundSessionView>.Ok((await tests.GroundHistoryAsync(jobId, Actor, sessionId, null, ct)).Single());

    [HttpPost]
    public async Task<ApiResponse<GroundSessionView>> Prepare(int jobId, PrepareGroundTest input, CancellationToken ct) =>
        ApiResponse<GroundSessionView>.Ok(await tests.PrepareGroundAsync(jobId, Actor, input, null, ct));

    [HttpPost("{sessionId:guid}/cancel")]
    public async Task<ApiResponse<GroundSessionView>> Cancel(int jobId, Guid sessionId, GroundVersion input, CancellationToken ct) =>
        ApiResponse<GroundSessionView>.Ok((await tests.GroundHistoryAsync(jobId, Actor, sessionId, input, ct)).Single());

    [HttpPost("{sessionId:guid}/retry")]
    public async Task<ApiResponse<GroundSessionView>> Retry(int jobId, Guid sessionId, PrepareGroundTest input, CancellationToken ct) =>
        ApiResponse<GroundSessionView>.Ok(await tests.PrepareGroundAsync(jobId, Actor, input, sessionId, ct));
}

[ApiController, GroundTestPreview]
[Route("api/device/gateways/{gatewayId:int}/installation-ground-tests")]
[Authorize(AuthenticationSchemes = DeviceAuthenticationHandler.SchemeName)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(262144)]
public sealed class DeviceGroundTestsController(IInstallationGroundTests tests) : ControllerBase
{
    private int Gateway(int id) => id > 0 && id.ToString(CultureInfo.InvariantCulture) == User.FindFirst("gateway_id")?.Value
        ? id : throw AccessDeniedException.OutsideScope();

    [HttpGet("next")]
    public async Task<ApiResponse<GroundSessionView?>> Next(int gatewayId, CancellationToken ct) =>
        ApiResponse<GroundSessionView?>.Ok(await tests.PollGroundAsync(Gateway(gatewayId), null, ct));

    [HttpGet("{sessionId:guid}")]
    public async Task<ApiResponse<GroundSessionView>> Detail(int gatewayId, Guid sessionId, CancellationToken ct) =>
        ApiResponse<GroundSessionView>.Ok(await tests.PollGroundAsync(Gateway(gatewayId), sessionId, ct)
            ?? throw new NotFoundException("Không tìm thấy phiên kiểm thử."));

    [HttpPost("{sessionId:guid}/start")]
    public Task<ApiResponse<GroundResponse>> Start(int gatewayId, Guid sessionId, GroundCommand input, CancellationToken ct) =>
        Event(gatewayId, sessionId, "start", input, ct);

    [HttpPost("{sessionId:guid}/records")]
    public Task<ApiResponse<GroundResponse>> Records(int gatewayId, Guid sessionId, GroundCommand input, CancellationToken ct) =>
        Event(gatewayId, sessionId, "records", input, ct);

    [HttpPost("{sessionId:guid}/complete")]
    public Task<ApiResponse<GroundResponse>> Complete(int gatewayId, Guid sessionId, GroundCommand input, CancellationToken ct) =>
        Event(gatewayId, sessionId, "complete", input, ct);

    [HttpPost("{sessionId:guid}/failure")]
    public Task<ApiResponse<GroundResponse>> Failure(int gatewayId, Guid sessionId, GroundCommand input, CancellationToken ct) =>
        Event(gatewayId, sessionId, "failure", input, ct);

    private async Task<ApiResponse<GroundResponse>> Event(int gatewayId, Guid sessionId, string operation, GroundCommand input, CancellationToken ct) =>
        ApiResponse<GroundResponse>.Ok(await tests.GroundEventAsync(Gateway(gatewayId), sessionId, operation, input, ct));
}
