using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Features.TechnicalFees;
using FarmMonitoring.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Authorize(Policy = AccessPolicies.ManageUsers)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/admin/technical-fee-policies")]
public sealed class TechnicalFeePoliciesController(ITechnicalFeePolicies policies, ICurrentUser current) : ControllerBase
{
    [HttpGet]
    public async Task<ApiResponse<IReadOnlyList<TechnicalFeePolicy>>> History(CancellationToken ct) =>
        ApiResponse<IReadOnlyList<TechnicalFeePolicy>>.Ok(await policies.HistoryAsync(ct));

    [HttpGet("current")]
    public async Task<ApiResponse<TechnicalFeePolicy>> Current(CancellationToken ct) =>
        ApiResponse<TechnicalFeePolicy>.Ok(await policies.CurrentAsync(ct));

    [HttpPut("current")]
    public async Task<ApiResponse<TechnicalFeePolicy>> Update(UpdateTechnicalFeePolicy request, CancellationToken ct) =>
        ApiResponse<TechnicalFeePolicy>.Ok(await policies.UpdateAsync(request, current.UserId!.Value, ct));
}
