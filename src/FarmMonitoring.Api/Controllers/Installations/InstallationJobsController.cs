using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/installation-jobs")]
[Authorize(Policy = AccessPolicies.OperationalUser)]
public sealed class InstallationJobsController(InstallationJobService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiPageResponse<JobSummary>>> List([FromQuery] InstallationJobListQuery query, CancellationToken ct) => Ok(ApiPageResponse<JobSummary>.From(await service.ListAsync(query, ct)));
    [HttpGet("{id:int}")]
    public async Task<ActionResult<ApiResponse<JobDetail>>> Get(int id, CancellationToken ct) => Ok(ApiResponse<JobDetail>.Ok(await service.GetAsync(id, ct)));
    [HttpGet("pending-tasks")]
    [Authorize(Policy = AccessPolicies.ReviewInstallations)]
    public async Task<ActionResult<ApiPageResponse<InstallationTaskRow>>> Tasks([FromQuery] PageQuery query, CancellationToken ct) =>
        Ok(ApiPageResponse<InstallationTaskRow>.From(await service.TasksAsync(query, ct)));
    [HttpGet("technicians")]
    [Authorize(Policy = AccessPolicies.ReviewInstallations)]
    public async Task<ActionResult<ApiPageResponse<TechnicianOption>>> Technicians([FromQuery] PageQuery query, CancellationToken ct) => Ok(ApiPageResponse<TechnicianOption>.From(await service.TechniciansAsync(query, ct)));
    [HttpPost("/api/installation-requests/{id:int}/jobs")]
    [Authorize(Policy = AccessPolicies.ReviewInstallations)]
    public async Task<ActionResult<ApiResponse<JobDetail>>> Create(int id, JobAssignmentRequest request, CancellationToken ct)
    {
        var row = await service.AssignAsync(id, true, request, ct);
        return CreatedAtAction(nameof(Get), new { id = row.Id }, ApiResponse<JobDetail>.Ok(row));
    }
    [HttpPost("/api/installation-requests/{id:int}/trip-preview")]
    [Authorize(Policy = AccessPolicies.ReviewInstallations)]
    public async Task<ApiResponse<InstallationTripPlan>> PreviewTrip(int id, InstallationTripRequest request, CancellationToken ct) =>
        ApiResponse<InstallationTripPlan>.Ok(await service.PreviewTripAsync(id, request, ct));
    [HttpGet("/api/installation-requests/{id:int}/route-preview")]
    [Authorize(Policy = AccessPolicies.ReviewInstallations)]
    public async Task<ApiResponse<InstallationRoutePreview>> PreviewRoute(int id, [FromQuery] string? officeCode, CancellationToken ct) =>
        ApiResponse<InstallationRoutePreview>.Ok(await service.PreviewRouteAsync(id, officeCode, ct));
    [HttpPost("{id:int}/assignment")]
    [Authorize(Policy = AccessPolicies.ReviewInstallations)]
    public async Task<ActionResult<ApiResponse<JobDetail>>> Assign(int id, JobAssignmentRequest request, CancellationToken ct) => Ok(ApiResponse<JobDetail>.Ok(await service.AssignAsync(id, false, request, ct)));
    [HttpPost("{id:int}/start")]
    public async Task<ActionResult<ApiResponse<JobDetail>>> Start(int id, JobStartRequest request, CancellationToken ct) => Ok(ApiResponse<JobDetail>.Ok(await service.StartAsync(id, request, ct)));
    [HttpPost("{id:int}/assignment-response")]
    public async Task<IActionResult> Respond(int id, JobResponseRequest request, CancellationToken ct)
    {
        await service.RespondAsync(id, request, ct);
        return NoContent();
    }
}
