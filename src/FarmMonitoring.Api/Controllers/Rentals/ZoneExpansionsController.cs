using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/zone-expansions")]
[Authorize(Policy = AccessPolicies.OperationalUser)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ZoneExpansionsController(IZoneExpansionRepository source, ICurrentUser current) : ControllerBase
{
    private int Actor => current.UserId ?? throw new AuthException("Cần đăng nhập.");

    [HttpGet("farms/{farmId:int}/eligibility")]
    public async Task<ApiResponse<ZoneExpansionEligibility>> Eligibility(int farmId, CancellationToken ct) =>
        ApiResponse<ZoneExpansionEligibility>.Ok(await source.EligibilityAsync(Actor, farmId, ct));

    [HttpPost("farms/{farmId:int}")]
    public async Task<ApiResponse<int>> Create(int farmId, ZoneExpansionRequest input, CancellationToken ct) =>
        ApiResponse<int>.Ok(await source.CreateAsync(Actor, farmId, input, ct));

    [HttpGet]
    public async Task<ApiResponse<ZoneExpansionListItem[]>> List(int? farmId, int? contractId, CancellationToken ct) =>
        ApiResponse<ZoneExpansionListItem[]>.Ok(await source.ListAsync(Actor, farmId, contractId, ct));

    [HttpGet("{id:int}")]
    public async Task<ApiResponse<ZoneExpansionView>> Get(int id, CancellationToken ct) =>
        ApiResponse<ZoneExpansionView>.Ok(await source.GetAsync(id, Actor, ct));

    [HttpGet("consultations/{id:int}")]
    public async Task<ApiResponse<ZoneExpansionView?>> Consultation(int id, CancellationToken ct) =>
        ApiResponse<ZoneExpansionView?>.Ok(await source.ForConsultationAsync(id, Actor, ct));

    [HttpPost("{id:int}/estimate")]
    [Authorize(Policy = AccessPolicies.ReviewInstallations)]
    public async Task<IActionResult> Requote(int id, CancellationToken ct)
    {
        await source.RenewAsync(id, Actor, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/estimate/decision")]
    public async Task<IActionResult> Decide(int id, ZoneExpansionDecision input, CancellationToken ct)
    {
        await source.DecideAsync(id, Actor, input, false, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/final-quote")]
    public async Task<IActionResult> FinalQuote(int id, CancellationToken ct)
    {
        await source.QuoteFinalAsync(id, Actor, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/final-quote/decision")]
    public async Task<IActionResult> ConfirmFinal(int id, ZoneExpansionDecision input, CancellationToken ct)
    {
        await source.DecideAsync(id, Actor, input, true, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/checkout")]
    public async Task<ApiResponse<object>> Checkout(int id, CancellationToken ct) =>
        ApiResponse<object>.Ok(await source.CheckoutAsync(id, Actor, ct));

    [HttpGet("{id:int}/payments")]
    public async Task<ApiResponse<object[]>> Payments(int id, CancellationToken ct) =>
        ApiResponse<object[]>.Ok(await source.PaymentsAsync(id, Actor, ct));

    [HttpGet("{id:int}/exception-evidence")]
    [Authorize(Policy = AccessPolicies.ReviewInstallations)]
    public async Task<ApiResponse<RentalExceptionEvidence>> ExceptionEvidence(int id, CancellationToken ct) =>
        ApiResponse<RentalExceptionEvidence>.Ok(await source.ExceptionEvidenceAsync(id, Actor, ct));

    [HttpPost("{id:int}/payments/{order:long}/reconcile")]
    public async Task<IActionResult> Reconcile(int id, long order, CancellationToken ct)
    {
        await source.ReconcileAsync(id, order, Actor, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/retry-activation")]
    public async Task<IActionResult> Retry(int id, CancellationToken ct)
    {
        await source.RetryAsync(id, Actor, ct);
        return NoContent();
    }

    [HttpGet("{id:int}/appendices/{version:int}")]
    public async Task<IActionResult> Appendix(int id, int version, CancellationToken ct) =>
        File(await source.AppendixAsync(id, version, Actor, ct), "application/pdf", $"Phu-luc-B13-{id}-{version}.pdf");
}
