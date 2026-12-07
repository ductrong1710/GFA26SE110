using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/rental-supplements")]
[Authorize(Policy = AccessPolicies.OperationalUser)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RentalSupplementsController(RentalSupplementRepository requests, IPayOsClient payOs, ICurrentUser user) : ControllerBase
{
    private int Actor => user.UserId ?? throw new AuthException("Cần đăng nhập.");

    [HttpGet]
    public async Task<ApiPageResponse<RentalSupplementRepository.View>> List([FromQuery] PageQuery query, string? status,
        [FromServices] IValidator<PageQuery> validator, CancellationToken ct)
    {
        await validator.ValidateAndThrowAsync(query, ct);
        return ApiPageResponse<RentalSupplementRepository.View>.From(await requests.ListAsync(Actor, query, status, ct));
    }

    [HttpGet("zones/{zoneId:int}/eligibility")]
    public async Task<IActionResult> Eligibility(int zoneId, CancellationToken ct) =>
        Ok(ApiResponse<RentalSupplementRepository.ZoneView?>.Ok(await requests.EligibleAsync(Actor, zoneId, ct)));

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id, CancellationToken ct) =>
        Ok(ApiResponse<RentalSupplementRepository.View>.Ok(await requests.GetAsync(Actor, id, ct)));

    [HttpPost]
    public async Task<IActionResult> Submit(RentalSupplementRepository.RequestInput input, CancellationToken ct) =>
        Ok(ApiResponse<int>.Ok(await requests.SubmitAsync(Actor, null, input, ct)));

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Resubmit(int id, RentalSupplementRepository.RequestInput input, CancellationToken ct) =>
        Ok(ApiResponse<int>.Ok(await requests.SubmitAsync(Actor, id, input, ct)));

    [HttpPost("{id:int}/review")]
    public async Task<IActionResult> Review(int id, RentalSupplementRepository.ReviewInput input, CancellationToken ct)
    {
        await requests.ReviewAsync(Actor, id, input, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/quotes")]
    public async Task<IActionResult> Quote(int id, RentalSupplementRepository.QuoteInput input, CancellationToken ct)
    {
        await requests.QuoteAsync(Actor, id, input, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/confirm")]
    public async Task<IActionResult> Confirm(int id, RentalSupplementRepository.DecisionInput input, CancellationToken ct)
    {
        await requests.ConfirmAsync(Actor, id, input, ct);
        return NoContent();
    }

    [HttpGet("{id:int}/documents/{version:int}")]
    public async Task<IActionResult> Document(int id, int version, CancellationToken ct) =>
        File(await requests.DocumentAsync(Actor, id, version, ct), "application/pdf", $"thue-bo-sung-{id}-v{version}.pdf");

    [HttpPost("{id:int}/decline")]
    public async Task<IActionResult> Decline(int id, RentalSupplementRepository.DeclineInput input, CancellationToken ct)
    {
        await requests.DeclineAsync(Actor, id, input, payOs, ct);
        return NoContent();
    }

    [HttpGet("{id:int}/exception-evidence")]
    [Authorize(Policy = AccessPolicies.ReviewInstallations)]
    public async Task<ApiResponse<RentalExceptionEvidence>> ExceptionEvidence(int id, CancellationToken ct) =>
        ApiResponse<RentalExceptionEvidence>.Ok(await requests.ExceptionEvidenceAsync(id, Actor, ct));

    [HttpGet("{id:int}/payments")]
    public async Task<IActionResult> Payments(int id, CancellationToken ct) =>
        Ok(ApiResponse<object>.Ok(await requests.PaymentsAsync(Actor, id, ct)));

    [HttpPost("{id:int}/checkout")]
    public async Task<IActionResult> Checkout(int id, CancellationToken ct) =>
        Ok(ApiResponse<object>.Ok(await requests.CheckoutAsync(Actor, id, payOs, ct)));

    [HttpPost("{id:int}/payments/{order:long}/reconcile")]
    public async Task<IActionResult> Reconcile(int id, long order, CancellationToken ct) =>
        Ok(ApiResponse<object>.Ok(await requests.ReconcileAsync(Actor, id, order, payOs, ct)));


    [HttpGet("contract/{contractId:int}")]
    public async Task<IActionResult> Contract(int contractId, CancellationToken ct) =>
        Ok(ApiResponse<object>.Ok(await requests.ContractAsync(Actor, contractId, ct)));

    [HttpPost("{id:int}/final-quote")]
    public async Task<IActionResult> FinalQuote(int id, CancellationToken ct) =>
        Ok(ApiResponse<object>.Ok(await requests.PrepareFinalAsync(Actor, id, ct)));

    [HttpPost("{id:int}/confirm-final")]
    public async Task<IActionResult> ConfirmFinal(int id, RentalSupplementRepository.DecisionInput input, CancellationToken ct)
    {
        await requests.ConfirmFinalAsync(Actor, id, input, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/rent-checkout")]
    public async Task<IActionResult> RentCheckout(int id, CancellationToken ct) =>
        Ok(ApiResponse<object>.Ok(await requests.CheckoutRentAsync(Actor, id, payOs, ct)));

    [HttpPost("{id:int}/retry-activation")]
    public async Task<IActionResult> RetryActivation(int id, CancellationToken ct)
    {
        await requests.RetryAsync(Actor, id, ct);
        return NoContent();
    }
}
