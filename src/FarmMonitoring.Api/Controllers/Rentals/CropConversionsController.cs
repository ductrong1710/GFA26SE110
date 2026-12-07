using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/crop-conversions")]
[Authorize(Policy = AccessPolicies.OperationalUser)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CropConversionsController(ICropConversionRepository source, ICurrentUser current) : ControllerBase
{
    private int Actor => current.UserId ?? throw new AuthException("Cần đăng nhập.");

    [HttpGet("zones/{zoneId:int}/eligibility")]
    public async Task<ApiResponse<CropConversionEligibility?>> Eligibility(int zoneId, CancellationToken ct) =>
        ApiResponse<CropConversionEligibility?>.Ok(await source.EligibilityAsync(Actor, zoneId, ct));

    [HttpPost("zones/{zoneId:int}")]
    public async Task<ApiResponse<int>> Create(int zoneId, CropConversionInput input, CancellationToken ct) =>
        ApiResponse<int>.Ok(await source.CreateAsync(Actor, zoneId, input, ct));

    [HttpGet]
    public async Task<ApiResponse<CropConversionView[]>> List(int? consultationId, int? electronicRentalId, CancellationToken ct) =>
        ApiResponse<CropConversionView[]>.Ok(await source.ListAsync(Actor, consultationId, ct, electronicRentalId));

    [HttpGet("{id:int}")]
    public async Task<ApiResponse<CropConversionDetail>> Get(int id, CancellationToken ct) =>
        ApiResponse<CropConversionDetail>.Ok(await source.GetAsync(Actor, id, ct));

    [HttpPost("{id:int}/preview")]
    public async Task<ApiResponse<CropConversionPrice>> Preview(int id, CropConversionPreviewInput input, CancellationToken ct) =>
        ApiResponse<CropConversionPrice>.Ok(await source.PreviewAsync(Actor, id, input, ct));

    [HttpPut("{id:int}/plan")]
    public async Task<ApiResponse<CropConversionPlanView>> SavePlan(int id, CropConversionPlanSave input, CancellationToken ct) =>
        ApiResponse<CropConversionPlanView>.Ok(await source.SavePlanAsync(Actor, id, input, ct));

    [HttpPost("{id:int}/plan/{version:int}/submit")]
    public async Task<IActionResult> SubmitPlan(int id, int version, CancellationToken ct)
    {
        await source.SubmitPlanAsync(Actor, id, version, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/plan/review")]
    public async Task<IActionResult> ReviewPlan(int id, CropConversionPlanDecision input, CancellationToken ct)
    {
        await source.ReviewPlanAsync(Actor, id, input, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/estimate/confirm")]
    public async Task<IActionResult> ConfirmEstimate(int id, CropConversionEstimateConsent input, CancellationToken ct)
    {
        await source.ConfirmEstimateAsync(Actor, id, input, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/cancel")]
    public async Task<IActionResult> Cancel(int id, CropConversionCancellation input, CancellationToken ct)
    {
        await source.CancelAsync(Actor, id, input, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/estimate/decline")]
    public async Task<IActionResult> DeclineEstimate(int id, CropConversionEstimateDecline input, CancellationToken ct)
    {
        await source.DeclineEstimateAsync(Actor, id, input, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/estimate/reconsult")]
    public async Task<IActionResult> Reconsult(int id, CropConversionReconsultation input, CancellationToken ct)
    {
        await source.RequestReconsultationAsync(Actor, id, input, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/estimate/reissue-preview")]
    public async Task<ApiResponse<CropConversionPrice>> PreviewReissue(int id, CropConversionPlanDecision input, CancellationToken ct) =>
        ApiResponse<CropConversionPrice>.Ok(await source.PreviewReissueAsync(Actor, id, input, ct));

    [HttpPost("{id:int}/result")]
    public async Task<IActionResult> PublishResult(int id, CropConversionResultInput input, CancellationToken ct)
    {
        await source.PublishResultAsync(Actor, id, input, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/result/confirm")]
    public async Task<IActionResult> ConfirmResult(int id, CropConversionEstimateConsent input, CancellationToken ct)
    {
        await source.ConfirmResultAsync(Actor, id, input, ct);
        return NoContent();
    }

    [HttpGet("{id:int}/payments")]
    public async Task<ApiResponse<object[]>> Payments(int id, CancellationToken ct) =>
        ApiResponse<object[]>.Ok(await source.PaymentsAsync(Actor, id, ct));

    [HttpPost("{id:int}/payments/checkout")]
    public async Task<ApiResponse<object>> Checkout(int id, CancellationToken ct) =>
        ApiResponse<object>.Ok(await source.CheckoutAsync(Actor, id, ct));

    [HttpPost("{id:int}/payments/{orderCode:long}/reconcile")]
    public async Task<IActionResult> Reconcile(int id, long orderCode, CancellationToken ct)
    {
        await source.ReconcileAsync(Actor, id, orderCode, ct);
        return NoContent();
    }

    [HttpGet("{id:int}/settlements/{version:int}/pdf")]
    public async Task<IActionResult> SettlementPdf(int id, int version, CancellationToken ct) =>
        File(await source.SettlementPdfAsync(Actor, id, version, ct), "application/pdf", $"chuyen-cay-{id}-v{version}.pdf");

    [HttpPost("{id:int}/execution/resume")]
    public async Task<IActionResult> ResumeExecution(int id, CropConversionResumption input, CancellationToken ct)
    {
        await source.ResumeExecutionAsync(Actor, id, input, ct);
        return NoContent();
    }
}
