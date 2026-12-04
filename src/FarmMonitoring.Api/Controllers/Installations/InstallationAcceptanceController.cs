using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/installation-acceptances")]
[Authorize(Policy = AccessPolicies.OperationalUser)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InstallationAcceptanceController(IInstallationFieldRepository field, ICurrentUser user, TimeProvider clock) : ControllerBase
{
    private int Actor => user.UserId ?? throw new AuthException("Cần đăng nhập.");

    [HttpGet]
    public async Task<ApiResponse<IReadOnlyList<AcceptanceSummary>>> List(int? farmId, CancellationToken ct) =>
        ApiResponse<IReadOnlyList<AcceptanceSummary>>.Ok(await field.ListAcceptancesAsync(Actor, farmId, ct));

    [HttpGet("{jobId:int}")]
    public async Task<ApiResponse<AcceptanceView>> Get(int jobId, int? roundId, CancellationToken ct) =>
        ApiResponse<AcceptanceView>.Ok(await field.GetAcceptanceAsync(jobId, Actor, roundId, ct));

    [HttpPost("{jobId:int}/decision")]
    public async Task<IActionResult> Decide(int jobId, AcceptanceDecision request, CancellationToken ct)
    {
        await field.DecideAcceptanceAsync(jobId, Actor, request, clock.GetUtcNow(), ct);
        return NoContent();
    }

    [HttpPost("{jobId:int}/resolution")]
    [Authorize(Policy = AccessPolicies.ReviewInstallations)]
    public async Task<IActionResult> Resolve(int jobId, AcceptanceResolution request, CancellationToken ct)
    {
        await field.ResolveAcceptanceAsync(jobId, Actor, request, clock.GetUtcNow(), ct);
        return NoContent();
    }
}
