using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Features.CropFlex;
using FarmMonitoring.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Authorize(Policy = AccessPolicies.ManageUsers)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/admin/crop-flex-policies")]
public sealed class CropFlexPoliciesController(ICropFlexPolicies policies, ICurrentUser current) : ControllerBase
{
    [HttpGet]
    public async Task<ApiResponse<IReadOnlyList<CropFlexPolicy>>> History(CancellationToken ct) =>
        ApiResponse<IReadOnlyList<CropFlexPolicy>>.Ok(await policies.HistoryAsync(ct));

    [HttpGet("current")]
    public async Task<ApiResponse<CropFlexPolicy>> Current(CancellationToken ct) =>
        ApiResponse<CropFlexPolicy>.Ok(await policies.CurrentAsync(ct));

    [HttpPut("current")]
    public async Task<ApiResponse<CropFlexPolicy>> Update(UpdateCropFlexPolicy request, CancellationToken ct) =>
        ApiResponse<CropFlexPolicy>.Ok(await policies.UpdateAsync(request, current.UserId!.Value, ct));
}
