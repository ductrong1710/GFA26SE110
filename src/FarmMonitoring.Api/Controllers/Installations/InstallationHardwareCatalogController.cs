using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Features.Equipment;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/installations/hardware-catalog")]
[Authorize(Policy = AccessPolicies.OperationalUser)]
public sealed class InstallationHardwareCatalogController : ControllerBase
{
    [HttpGet]
    public ApiResponse<InstallationHardwareOptions> Get() =>
        ApiResponse<InstallationHardwareOptions>.Ok(InstallationHardwareCatalog.Options);
}
