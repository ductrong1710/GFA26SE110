using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;
[ApiController]
[Route("api/device-incidents")]
[Authorize(Policy = AccessPolicies.ReadFarmData)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DeviceIncidentsController(DeviceIncidentService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiPageResponse<DeviceIncidentSummary>>> List([FromQuery] PageQuery query, CancellationToken ct)
        => Ok(ApiPageResponse<DeviceIncidentSummary>.From(await service.ListAsync(query, ct)));
    [HttpGet("{id:int}")]
    public async Task<ActionResult<ApiResponse<DeviceIncidentDetail>>> Get(int id, CancellationToken ct)
        => Ok(ApiResponse<DeviceIncidentDetail>.Ok(await service.GetAsync(id, ct)));
    [HttpGet("{id:int}/eligible-assignments")]
    [ProducesResponseType<ApiPageResponse<EligibleIncidentAssignment>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiPageResponse<EligibleIncidentAssignment>>> EligibleAssignments(int id, [FromQuery] PageQuery query, CancellationToken ct)
        => Ok(ApiPageResponse<EligibleIncidentAssignment>.From(await service.EligibleAssignmentsAsync(id, query, ct)));
    [HttpGet("reportable-contracts")]
    [Authorize(Policy = AccessPolicies.SubmitDeviceIncidents)]
    public async Task<ActionResult<ApiPageResponse<ReportableContract>>> ReportableContracts([FromQuery] PageQuery query, CancellationToken ct)
        => Ok(ApiPageResponse<ReportableContract>.From(await service.ReportableContractsAsync(query, ct)));
    [HttpGet("reportable-contracts/{id:int}/devices")]
    [Authorize(Policy = AccessPolicies.SubmitDeviceIncidents)]
    public async Task<ActionResult<ApiResponse<ReportableContractDevices>>> ReportableDevices(int id, CancellationToken ct)
        => Ok(ApiResponse<ReportableContractDevices>.Ok(await service.ReportableDevicesAsync(id, ct)));
    [HttpPost]
    [Authorize(Policy = AccessPolicies.SubmitDeviceIncidents)]
    [RequestSizeLimit(20 * 1024 * 1024)]
    [ProducesResponseType<ApiResponse<DeviceIncidentDetail>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse<DeviceIncidentDetail>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<DeviceIncidentDetail>>> Create(CreateDeviceIncidentRequest request, CancellationToken ct)
    {
        var (incident, created) = await service.CreateAsync(request, ct);
        var response = ApiResponse<DeviceIncidentDetail>.Ok(incident);
        return created ? CreatedAtAction(nameof(Get), new { id = incident.Id }, response) : Ok(response);
    }
}
