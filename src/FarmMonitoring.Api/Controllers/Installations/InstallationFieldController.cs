using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/installation-jobs/{jobId:int}/field-work")]
[Authorize(Policy = AccessPolicies.OperationalUser)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InstallationFieldController(IInstallationFieldRepository field, ICurrentUser user, TimeProvider clock) : ControllerBase
{
    private int Actor => user.UserId ?? throw new AuthException("Cần đăng nhập.");

    [HttpGet("devices/{serialId:int}/sensor-gateway-options")]
    public async Task<ApiResponse<SensorGatewayOption[]>> SensorGatewayOptions(int jobId, int serialId, CancellationToken ct) =>
        ApiResponse<SensorGatewayOption[]>.Ok(await field.SensorGatewayOptionsAsync(jobId, serialId, Actor, ct));

    [HttpGet("tests")]
    public async Task<ApiResponse<InstallationTestView[]>> Tests(int jobId, CancellationToken ct) =>
        ApiResponse<InstallationTestView[]>.Ok(await field.TestsAsync(jobId, Actor, clock.GetUtcNow(), ct));

    [HttpPost("tests/sample")]
    public async Task<ApiResponse<InstallationTestView>> CreateSample(int jobId, PrepareInstallationTest input, CancellationToken ct) =>
        ApiResponse<InstallationTestView>.Ok(await field.CreateSampleAsync(jobId, Actor, input, clock.GetUtcNow(), ct));

    [HttpPost("tests")]
    public async Task<ApiResponse<InstallationTestView>> PrepareTest(int jobId, PrepareInstallationTest input, CancellationToken ct) =>
        ApiResponse<InstallationTestView>.Ok(await field.PrepareTestAsync(jobId, Actor, input, clock.GetUtcNow(), ct));

    [HttpPost("tests/{attemptId:int}/retry")]
    public async Task<ApiResponse<InstallationTestView>> RetryTest(int jobId, int attemptId, RetryInstallationTest input, CancellationToken ct) =>
        ApiResponse<InstallationTestView>.Ok(await field.RetryTestAsync(jobId, attemptId, Actor, input.RequestId, clock.GetUtcNow(), ct));

    [HttpPost("tests/{attemptId:int}/sensors/{serialId:int}/remediations")]
    public async Task<ApiResponse<InstallationTestRemediation>> RemediateTest(int jobId, int attemptId, int serialId,
        InstallationTestRemediationInput input, CancellationToken ct) =>
        ApiResponse<InstallationTestRemediation>.Ok(
            await field.RemediateTestAsync(jobId, attemptId, serialId, Actor, input, clock.GetUtcNow(), ct));

    [HttpGet("tests/{attemptId:int}/remediations/{requestId:guid}")]
    public async Task<ApiResponse<InstallationTestRemediation>> RemediationDetail(int jobId, int attemptId, Guid requestId, CancellationToken ct) =>
        ApiResponse<InstallationTestRemediation>.Ok(await field.RemediationDetailAsync(jobId, attemptId, requestId, Actor, ct));

    [HttpGet("connections")]
    public async Task<ApiResponse<FieldConnectionView>> Connections(int jobId, CancellationToken ct) =>
        ApiResponse<FieldConnectionView>.Ok(await field.ConnectionsAsync(jobId, Actor, clock.GetUtcNow(), ct));

    [HttpGet("sensor-configurations/{serialId:int}")]
    public async Task<ApiResponse<DynamicSensorView>> DynamicSensors(int jobId, int serialId, CancellationToken ct) =>
        ApiResponse<DynamicSensorView>.Ok(await field.DynamicSensorsAsync(jobId, serialId, Actor, clock.GetUtcNow(), ct));

    [HttpPut("sensor-configurations/{serialId:int}")]
    [RequestSizeLimit(73728)]
    public async Task<ApiResponse<DynamicSensorRevision>> SaveDynamicSensors(int jobId, int serialId, SaveDynamicSensors request, CancellationToken ct) =>
        ApiResponse<DynamicSensorRevision>.Ok(await field.SaveDynamicSensorsAsync(jobId, serialId, Actor, request, clock.GetUtcNow(), ct));

    [HttpPut("connections/assign-uav")]
    public async Task<IActionResult> AssignUav(int jobId, FieldUavAssignment request, CancellationToken ct)
    {
        await field.AssignFieldUavAsync(jobId, Actor, request, clock.GetUtcNow(), ct);
        return NoContent();
    }

    [HttpPut("connections/sensor-gateways/{serialId:int}")]
    public async Task<ApiResponse<FieldConfigurationVersion>> SaveCluster(int jobId, int serialId, FieldClusterInput request, CancellationToken ct) =>
        ApiResponse<FieldConfigurationVersion>.Ok(await field.SaveClusterAsync(jobId, serialId, Actor, request, clock.GetUtcNow(), ct));

    [HttpGet]
    public async Task<ApiResponse<FieldWorkView>> Get(int jobId, CancellationToken ct) =>
        ApiResponse<FieldWorkView>.Ok(await field.GetAsync(jobId, Actor, clock.GetUtcNow(), ct));

    [HttpPost("return-visit-preview")]
    public async Task<ApiResponse<InstallationTripPlan>> PreviewReturnVisit(int jobId, FieldReturnPlanInput input, CancellationToken ct) =>
        ApiResponse<InstallationTripPlan>.Ok(await field.PreviewReturnPlanAsync(jobId, Actor, input, clock.GetUtcNow(), ct));

    [HttpGet("return-visit-suggestion")]
    public async Task<ApiResponse<FieldReturnVisitSuggestion>> ReturnVisitSuggestion(int jobId, CancellationToken ct) =>
        ApiResponse<FieldReturnVisitSuggestion>.Ok(await field.ReturnVisitSuggestionAsync(jobId, Actor, clock.GetUtcNow(), ct));

    [HttpGet("trips/{tripId:int}/arrival-images")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ApiResponse<EvidenceImageData[]>> ArrivalImages(int jobId, int tripId, CancellationToken ct) =>
        ApiResponse<EvidenceImageData[]>.Ok(await field.ArrivalImagesAsync(jobId, tripId, Actor, ct));

    [HttpGet("reports/{reportId:int}")]
    public async Task<ApiResponse<FieldReportDetail>> Report(int jobId, int reportId, CancellationToken ct) =>
        ApiResponse<FieldReportDetail>.Ok(await field.ReportAsync(jobId, reportId, Actor, ct));

    [HttpPost("trip/{step}")]
    public async Task<IActionResult> Transition(int jobId, string step, FieldVersion request, CancellationToken ct)
    {
        await field.TransitionAsync(jobId, Actor, step, request, clock.GetUtcNow(), ct);
        return NoContent();
    }

    [HttpPut("devices/{serialId:int}")]
    public async Task<IActionResult> Configure(int jobId, int serialId, FieldSetup request, CancellationToken ct)
    {
        await field.ConfigureAsync(jobId, serialId, Actor, request, clock.GetUtcNow(), ct);
        return NoContent();
    }

    [HttpPost("devices/{serialId:int}/faults")]
    public async Task<IActionResult> Fault(int jobId, int serialId, FieldFault request, CancellationToken ct)
    {
        await field.FaultAsync(jobId, serialId, Actor, request, clock.GetUtcNow(), ct);
        return NoContent();
    }

    [HttpGet("devices/{serialId:int}/image")]
    public async Task<IActionResult> DeviceImage(int jobId, int serialId, CancellationToken ct)
    {
        var image = await field.DevicePhotoAsync(jobId, serialId, Actor, ct);
        return File(image.Bytes, image.ContentType);
    }

    [HttpPost("devices/receive-batch")]
    public async Task<IActionResult> ReceiveBatch(int jobId, FieldVersion request, CancellationToken ct)
    {
        await field.ReceiveBatchAsync(jobId, Actor, request, clock.GetUtcNow(), ct);
        return NoContent();
    }

    [HttpPost("devices/{serialId:int}/receive")]
    public async Task<IActionResult> Receive(int jobId, int serialId, FieldVersion request, CancellationToken ct)
    {
        await field.ReceiveStockAsync(jobId, serialId, Actor, request, clock.GetUtcNow(), ct);
        return NoContent();
    }

    [HttpPut("reports/draft")]
    public async Task<IActionResult> SaveDraft(int jobId, FieldReportInput request, CancellationToken ct)
    {
        await field.SaveReportAsync(jobId, Actor, request, false, clock.GetUtcNow(), ct);
        return NoContent();
    }

    [HttpPost("reports")]
    public async Task<IActionResult> Submit(int jobId, FieldReportInput request, CancellationToken ct)
    {
        await field.SaveReportAsync(jobId, Actor, request, true, clock.GetUtcNow(), ct);
        return NoContent();
    }

    [HttpPost("reports/review")]
    public async Task<IActionResult> Review(int jobId, FieldDecision request, CancellationToken ct)
    {
        await field.ReviewAsync(jobId, Actor, request, clock.GetUtcNow(), ct);
        return NoContent();
    }

    [HttpPost("trip/schedule")]
    public async Task<IActionResult> Schedule(int jobId, FieldSchedule request, CancellationToken ct)
    {
        await field.ScheduleAsync(jobId, Actor, request, clock.GetUtcNow(), ct);
        return NoContent();
    }

    [HttpPost("trip/revise-schedule")]
    public async Task<IActionResult> ReviseSchedule(int jobId, FieldDecision request, CancellationToken ct)
    {
        await field.ReturnSupplementScheduleAsync(jobId, Actor, request, clock.GetUtcNow(), ct);
        return NoContent();
    }
}
