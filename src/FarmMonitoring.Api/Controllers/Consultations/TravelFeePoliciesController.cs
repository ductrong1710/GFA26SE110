using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Authorize(Policy = AccessPolicies.ManageUsers)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/admin/travel-fee-policies")]
public sealed class TravelFeePoliciesController(ITravelFeePolicies policies, ICurrentUser current) : ControllerBase
{
    [HttpGet]
    public async Task<ApiResponse<IReadOnlyList<TravelFeePolicy>>> History(CancellationToken ct) =>
        ApiResponse<IReadOnlyList<TravelFeePolicy>>.Ok(await policies.HistoryAsync(ct));

    [HttpGet("current")]
    public async Task<ApiResponse<TravelFeePolicy>> Current(CancellationToken ct) =>
        ApiResponse<TravelFeePolicy>.Ok((await policies.HistoryAsync(ct))[0]);

    [HttpPut("current")]
    public async Task<ApiResponse<TravelFeePolicy>> Update(UpdateTravelFeePolicy request, CancellationToken ct) =>
        ApiResponse<TravelFeePolicy>.Ok(await policies.UpdateAsync(request, current.UserId!.Value, ct));
}
