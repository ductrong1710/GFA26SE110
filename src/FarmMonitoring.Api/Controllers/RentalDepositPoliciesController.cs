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
[Route("api/admin/rental-deposit-policies")]
public sealed class RentalDepositPoliciesController(IRentalDepositPolicies policies, ICurrentUser current) : ControllerBase
{
    [HttpGet]
    public async Task<ApiResponse<IReadOnlyList<RentalDepositPolicy>>> History(CancellationToken ct) =>
        ApiResponse<IReadOnlyList<RentalDepositPolicy>>.Ok(await policies.HistoryAsync(ct));

    [HttpGet("current")]
    public async Task<ApiResponse<RentalDepositPolicy>> Current(CancellationToken ct) =>
        ApiResponse<RentalDepositPolicy>.Ok(await policies.CurrentAsync(ct));

    [HttpPut("current")]
    public async Task<ApiResponse<RentalDepositPolicy>> Update(UpdateRentalDepositPolicy request, CancellationToken ct) =>
        ApiResponse<RentalDepositPolicy>.Ok(await policies.UpdateAsync(request, current.UserId!.Value, ct));
}
