using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/consultations/{id:int}/online-report")]
[Authorize(Policy = AccessPolicies.ReadConsultations)]
public sealed class OnlineConsultationReportsController(OnlineReportService service, PayOsService payOs, ProposalService proposals) : ControllerBase
{
    [HttpGet]
    public async Task<ApiResponse<OnlineReportResponse[]>> List(int id, [FromQuery] int? focusReportId, CancellationToken ct) =>
        ApiResponse<OnlineReportResponse[]>.Ok(await service.ListAsync(id, ct, focusReportId));

    [HttpGet("/api/consultations/{id:int}/crop-flex-policy")]
    [Authorize(Policy = AccessPolicies.ProcessConsultations)]
    public async Task<ApiResponse<ReportCropFlexPolicy>> CropFlexPolicy(int id, CancellationToken ct) =>
        ApiResponse<ReportCropFlexPolicy>.Ok(await service.CropFlexPolicyAsync(id, ct));

    [HttpPut("draft")]
    [Authorize(Policy = AccessPolicies.ProcessConsultations)]
    [RequestSizeLimit(20971520)]
    public async Task<ApiResponse<OnlineReportResponse>> Save(int id, SaveOnlineReport request, CancellationToken ct) =>
        ApiResponse<OnlineReportResponse>.Ok(await service.SaveAsync(id, request, ct));

    [HttpPost("submit")]
    [Authorize(Policy = AccessPolicies.ProcessConsultations)]
    public async Task<ApiResponse<OnlineReportResponse>> Submit(int id, OnlineReportVersion request, CancellationToken ct) =>
        ApiResponse<OnlineReportResponse>.Ok(await service.SubmitAsync(id, request, ct));

    [HttpPost("{reportId:int}/materialize-rental")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<IActionResult> MaterializeRental(int id, int reportId, CancellationToken ct)
    {
        await service.MaterializeExistingApprovedRentalAsync(id, reportId, ct);
        return NoContent();
    }

    [HttpPost("/api/consultations/{id:int}/proposals/{proposalId:int}/stock-hold")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<IActionResult> InitializeStockHold(int id, int proposalId, CancellationToken ct)
    {
        await service.InitializeRentalHoldAsync(id, proposalId, ct);
        await payOs.TryCheckoutRentalDepositAsync(id, proposalId, ct);
        return NoContent();
    }

    [HttpPost("/api/consultations/{id:int}/proposals/{proposalId:int}/deposit-payment")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<ApiResponse<PayOsCheckout>> RetryRentalDepositPayment(int id, int proposalId, CancellationToken ct) =>
        ApiResponse<PayOsCheckout>.Ok(await payOs.CheckoutRentalDepositAsync(id, proposalId, ct)
            ?? throw new InvalidOperationException("Chưa tạo được yêu cầu thanh toán tiền thuê."));

    [HttpGet("/api/consultations/{id:int}/proposals/{proposalId:int}/deposit-payment")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<ApiResponse<PayOsCheckout>> RentalDepositPayment(int id, int proposalId, CancellationToken ct) =>
        ApiResponse<PayOsCheckout>.Ok(await payOs.RentalDepositCheckoutViewAsync(id, proposalId, ct));

    [HttpGet("/api/consultations/{id:int}/proposals/{proposalId:int}/deposit-payment/details")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<ApiResponse<RentalPaymentDetails>> RentalPaymentDetails(int id, int proposalId,
        [FromServices] IRentalPaymentEmailService email, [FromServices] IConsultationRepository consultations, CancellationToken ct)
    {
        var details = await proposals.GetRentalPaymentDetailsAsync(id, proposalId, ct);
        return ApiResponse<RentalPaymentDetails>.Ok(details with { Email = await email.GetAsync(id, proposalId, ct),
            Adjustment = await consultations.GetRentalAdjustmentAsync(id, ct),
            CanRequestAdjustment = await payOs.CanRequestAdjustmentAsync(id, proposalId, ct) });
    }

    [HttpPost("/api/consultations/{id:int}/proposals/{proposalId:int}/deposit-payment/email")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<ApiResponse<RentalEmailAttempt>> SendPaymentEmail(int id, int proposalId, SendRentalPaymentEmail request,
        [FromServices] IRentalPaymentEmailService email, [FromServices] ICurrentUser actor, CancellationToken ct)
    {
        if (actor.UserId is not int adminId)
            throw new AuthException("Vui lòng đăng nhập.");
        return ApiResponse<RentalEmailAttempt>.Ok(await email.SendAsync(id, proposalId, adminId, request, ct));
    }



    [HttpPost("/api/consultations/{id:int}/proposals/{proposalId:int}/request-adjustment")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<IActionResult> RequestAdjustment(int id, int proposalId, RequestRentalAdjustment request, CancellationToken ct)
    {
        await payOs.RequestAdjustmentAsync(id, proposalId, request, ct);
        return NoContent();
    }

    [HttpPost("/api/consultations/{id:int}/proposals/{proposalId:int}/resume-rental")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<ActionResult<ApiResponse<PayOsCheckout>>> ResumeRental(int id, int proposalId, CancellationToken ct)
    {
        var checkout = await payOs.ResumeRentalAsync(id, proposalId, ct);
        return checkout is null ? Accepted(ApiResponse<object>.Ok(new { linkCreated = false })) : Ok(ApiResponse<PayOsCheckout>.Ok(checkout));
    }

    [HttpPost("/api/consultations/{id:int}/proposals/{proposalId:int}/cancel-rental")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<IActionResult> CancelRental(int id, int proposalId, CancelRentalRequest request, CancellationToken ct)
    {
        await payOs.CancelRentalAsync(id, proposalId, request, ct);
        return NoContent();
    }

    [HttpPost("review")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<ApiResponse<OnlineReportResponse>> Review(int id, ReviewOnlineReport request, CancellationToken ct)
    {
        var result = await service.ReviewAsync(id, request, ct);
        if (request.Approve) await payOs.TryCheckoutApprovedRentalAsync(id, ct);
        return ApiResponse<OnlineReportResponse>.Ok(result);
    }
}
