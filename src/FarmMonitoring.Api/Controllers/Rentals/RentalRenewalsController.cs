using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/electronic-rentals/{rental:int}/renewals")]
[Authorize(Policy = AccessPolicies.OperationalUser)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RentalRenewalsController(RentalRenewalRepository renewals, ICurrentUser current) : ControllerBase
{
    private int Actor => current.UserId ?? throw new AuthException("Authentication required.");

    [HttpGet]
    public async Task<ApiResponse<RentalRenewalRepository.View>> Get(int rental, CancellationToken ct) =>
        ApiResponse<RentalRenewalRepository.View>.Ok(await renewals.ViewAsync(Actor, rental, ct));

    [HttpPost]
    public async Task<ApiResponse<int>> Create(int rental, RentalRenewalRepository.CreateInput input, CancellationToken ct) =>
        ApiResponse<int>.Ok(await renewals.CreateAsync(Actor, rental, input, ct));

    [HttpPost("{id:int}/review")]
    public async Task<IActionResult> Review(int rental, int id, RentalRenewalRepository.DecisionInput input, CancellationToken ct)
    {
        await renewals.ReviewAsync(Actor, rental, id, input, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/confirm")]
    public async Task<IActionResult> Confirm(int rental, int id, RentalRenewalRepository.ConfirmationInput input, CancellationToken ct)
    {
        await renewals.ConfirmAsync(Actor, rental, id, input, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/checkout")]
    public async Task<IActionResult> Checkout(int rental, int id, CancellationToken ct)
    {
        await renewals.CheckoutAsync(Actor, rental, id, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/reconcile")]
    public async Task<IActionResult> Reconcile(int rental, int id, CancellationToken ct)
    {
        await renewals.ReconcileAsync(Actor, rental, id, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/cancel")]
    public async Task<IActionResult> Cancel(int rental, int id, CancellationToken ct)
    {
        await renewals.CancelAsync(Actor, rental, id, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/resolve")]
    public async Task<IActionResult> Resolve(int rental, int id, RentalRenewalRepository.ResolutionInput input, CancellationToken ct)
    {
        await renewals.ResolveAsync(Actor, rental, id, input, ct);
        return NoContent();
    }

    [HttpGet("{id:int}/appendix")]
    public async Task<IActionResult> Appendix(int rental, int id, CancellationToken ct) =>
        File(await renewals.AppendixAsync(Actor, rental, id, ct), "application/pdf", $"Gia-han-{id}.pdf");
}
