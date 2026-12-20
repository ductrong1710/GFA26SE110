using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Features.Equipment;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Authorize(Policy = AccessPolicies.ManageDevices)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/gateways")]
public sealed class GatewayPairingsController(GatewayPairingService service) : ControllerBase
{
    [HttpGet("discoveries")]
    public async Task<ApiResponse<PiCandidate[]>> Discoveries(CancellationToken ct) =>
        ApiResponse<PiCandidate[]>.Ok(await service.DiscoveriesAsync(ct));

    [HttpPost("{gatewayId:int}/discoveries/{fingerprint:length(64)}/identify")]
    public async Task<IActionResult> Identify(int gatewayId, string fingerprint, PiIdentification input, CancellationToken ct)
    {
        await service.IdentifyAsync(gatewayId, fingerprint, input, ct);
        return NoContent();
    }

    [HttpPost("{gatewayId:int}/discoveries/{fingerprint:length(64)}/confirm")]
    public async Task<IActionResult> Confirm(int gatewayId, string fingerprint, PiConfirmation input, CancellationToken ct)
    {
        await service.ConfirmAsync(gatewayId, fingerprint, input, ct);
        return NoContent();
    }

    [AllowAnonymous, EnableRateLimiting("pi-discovery"), RequestSizeLimit(1024)]
    [HttpPost("/api/device/pi-discovery/challenge")]
    public async Task<ActionResult<ApiResponse<PiChallenge>>> Challenge(PiHello input, CancellationToken ct)
    {
        if (!Request.IsHttps) return StatusCode(StatusCodes.Status403Forbidden);
        return ApiResponse<PiChallenge>.Ok(await service.ChallengeAsync(input, ct));
    }

    [AllowAnonymous, EnableRateLimiting("pi-discovery"), RequestSizeLimit(2048)]
    [HttpPost("/api/device/pi-discovery/announce")]
    public async Task<ActionResult<ApiResponse<PiInstruction>>> Announce(PiAnnouncement input, CancellationToken ct)
    {
        if (!Request.IsHttps) return StatusCode(StatusCodes.Status403Forbidden);
        return ApiResponse<PiInstruction>.Ok(await service.AnnounceAsync(input, ct));
    }

    [HttpGet("pairings")]
    public async Task<ApiResponse<PairingStatus[]>> List(CancellationToken ct) =>
        ApiResponse<PairingStatus[]>.Ok(await service.ListAsync(ct));

    [HttpPost("{gatewayId:int}/pairings")]
    public async Task<ApiResponse<PairingInvitation>> Prepare(int gatewayId, PairingDevice input, CancellationToken ct) =>
        ApiResponse<PairingInvitation>.Ok(await service.CreateAsync(gatewayId, input, ct));

    [HttpPost("{gatewayId:int}/pairings/{id:guid}/approve")]
    public async Task<IActionResult> Approve(int gatewayId, Guid id, PairingApproval input, CancellationToken ct)
    {
        await service.ReviewAsync(gatewayId, id, input, ct);
        return NoContent();
    }

    [HttpDelete("{gatewayId:int}/pairings/{id:guid}")]
    public async Task<IActionResult> Cancel(int gatewayId, Guid id, CancellationToken ct)
    {
        await service.ReviewAsync(gatewayId, id, null, ct);
        return NoContent();
    }

    // Both discovery and file enrollment must prove the pinned secret before delivery.
    [AllowAnonymous]
    [EnableRateLimiting("pi-pairing")]
    [RequestSizeLimit(2048)]
    [HttpPost("/api/device/pi-pairings/{id:guid}/poll")]
    public async Task<ActionResult<ApiResponse<PairingDelivery>>> Poll(Guid id, PairingPoll input, CancellationToken ct)
    {
        if (!Request.IsHttps) return StatusCode(StatusCodes.Status403Forbidden);
        return ApiResponse<PairingDelivery>.Ok(await service.PollAsync(id, input, ct));
    }
}
