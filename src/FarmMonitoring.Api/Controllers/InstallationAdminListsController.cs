using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Features.Installations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize(Policy = AccessPolicies.ReviewInstallations)]
public sealed class InstallationAdminListsController(InstallationReviewService service) : ControllerBase
{
    [HttpGet("installation-requests")]
    public async Task<ActionResult<ApiPageResponse<AdminInstallationRequestRow>>> Requests([FromQuery] InstallationAdminListQuery query, CancellationToken ct) =>
        Ok(ApiPageResponse<AdminInstallationRequestRow>.From(await service.ListAdminRequestsAsync(query, ct)));

    [HttpGet("installation-reports")]
    public async Task<ActionResult<ApiPageResponse<AdminInstallationReportRow>>> Reports([FromQuery] InstallationAdminListQuery query, CancellationToken ct) =>
        Ok(ApiPageResponse<AdminInstallationReportRow>.From(await service.ListAdminReportsAsync(query, ct)));

    [HttpGet("installation-reports/{jobId:int}/{reportId:int}")]
    public async Task<ActionResult<ApiResponse<AdminInstallationReportRow>>> Report(int jobId, int reportId, CancellationToken ct) =>
        Ok(ApiResponse<AdminInstallationReportRow>.Ok(await service.GetAdminReportAsync(jobId, reportId, ct)));

    [HttpGet("installation-acceptances")]
    public async Task<ActionResult<ApiPageResponse<AdminInstallationAcceptanceRow>>> Acceptances([FromQuery] InstallationAdminListQuery query, CancellationToken ct) =>
        Ok(ApiPageResponse<AdminInstallationAcceptanceRow>.From(await service.ListAdminAcceptancesAsync(query, ct)));
}
