using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/electronic-rentals")]
[Authorize(Policy = AccessPolicies.OperationalUser)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ElectronicRentalsController(ElectronicRentalRepository rentals, ICurrentUser user, IPayOsClient payOs) : ControllerBase
{
    private int Actor => user.UserId ?? throw new AuthException("Cần đăng nhập.");

    [HttpGet]
    public async Task<ApiResponse<IReadOnlyList<ElectronicRentalRepository.View>>> List(CancellationToken ct) =>
        ApiResponse<IReadOnlyList<ElectronicRentalRepository.View>>.Ok(await rentals.ListAsync(Actor, ct));

    [HttpGet("{id:int}")]
    public async Task<ApiResponse<ElectronicRentalRepository.View>> Detail(int id, CancellationToken ct) =>
        ApiResponse<ElectronicRentalRepository.View>.Ok(await rentals.GetAsync(Actor, id, ct));

    [HttpGet("assignment/{requestId:int}")]
    public async Task<ApiResponse<object>> Assignment(int requestId, CancellationToken ct) =>
        ApiResponse<object>.Ok(await rentals.AssignmentAsync(Actor, requestId, ct));

    [HttpGet("terms")]
    public async Task<ApiResponse<RentalTermsVersion?>> Terms(CancellationToken ct) =>
        ApiResponse<RentalTermsVersion?>.Ok(await rentals.TermsAsync(Actor, ct));

    [HttpPost("terms")]
    public async Task<ApiResponse<int>> SaveTerms(ElectronicRentalRepository.TermsInput input, CancellationToken ct) =>
        ApiResponse<int>.Ok(await rentals.SaveTermsAsync(Actor, input, ct));

    [HttpPost("terms/initialize")]
    public async Task<ApiResponse<int>> InitializeTerms(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ElectronicRentalRepository.CompanyInput? input, CancellationToken ct) =>
        ApiResponse<int>.Ok(await rentals.InitializeTermsAsync(Actor, input, ct));

    [HttpGet("terms/import/template")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<FileContentResult> DownloadTermsTemplate(CancellationToken ct) =>
        File(await rentals.ExportTemplateAsync(Actor, ct),
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            "Mau_hop_dong_SmartFarm.docx");

    // Include multipart headers in the request budget and keep the upload in memory.
    private const int MaxTemplateRequest = ElectronicRentalRepository.MaxTemplateBytes + 65536;

    [HttpPost("terms/import/preview")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxTemplateRequest)]
    [RequestFormLimits(MemoryBufferThreshold = MaxTemplateRequest, MultipartBodyLengthLimit = MaxTemplateRequest)]
    public async Task<ApiResponse<ElectronicRentalRepository.TemplatePreview>> PreviewTermsImport(
        IFormFile? file, CancellationToken ct)
    {
        await using var source = OpenTemplate(file);
        return ApiResponse<ElectronicRentalRepository.TemplatePreview>.Ok(
            await rentals.ReadTemplateAsync(Actor, file!.FileName, source, ct));
    }

    [HttpPost("terms/import/publish")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxTemplateRequest)]
    [RequestFormLimits(MemoryBufferThreshold = MaxTemplateRequest, MultipartBodyLengthLimit = MaxTemplateRequest)]
    public async Task<ApiResponse<ElectronicRentalRepository.TemplatePublication>> PublishTermsImport(
        IFormFile? file, [FromForm] string? sourceSha256, [FromForm] int expectedTermsVersionId,
        [FromForm] int expectedDepositPolicyVersionId, [FromForm] string? changeReason, CancellationToken ct)
    {
        await using var source = OpenTemplate(file);
        return ApiResponse<ElectronicRentalRepository.TemplatePublication>.Ok(
            await rentals.PublishTemplateAsync(Actor, file!.FileName, source, sourceSha256,
                expectedTermsVersionId, expectedDepositPolicyVersionId, changeReason, ct));
    }

    private Stream OpenTemplate(IFormFile? file)
    {
        if (file is null || file.Length == 0 || Request.Form.Files.Count != 1)
            throw new FluentValidation.ValidationException("Hãy chọn đúng một tệp Word .docx có nội dung.");
        if (file.Length > ElectronicRentalRepository.MaxTemplateBytes)
            throw new FluentValidation.ValidationException("Tệp Word vượt quá 2 MB.");
        return file.OpenReadStream();
    }

    [HttpGet("terms/template")]
    public async Task<ApiResponse<string>> TermsTemplate(CancellationToken ct) =>
        ApiResponse<string>.Ok(await rentals.TermsTemplateAsync(Actor, ct));

    [HttpGet("terms/history")]
    public async Task<ApiResponse<ElectronicRentalRepository.TermsHistoryItem[]>> TermsHistory(CancellationToken ct) =>
        ApiResponse<ElectronicRentalRepository.TermsHistoryItem[]>.Ok(await rentals.TermsHistoryAsync(Actor, ct));

    [HttpGet("terms/{version:int}")]
    public async Task<ApiResponse<RentalTermsVersion>> TermsVersion(int version, CancellationToken ct) =>
        ApiResponse<RentalTermsVersion>.Ok(await rentals.TermsVersionAsync(Actor, version, ct));

    [HttpPost("{id:int}/publish")]
    public async Task<IActionResult> Publish(int id, CancellationToken ct)
    {
        await rentals.PublishAsync(Actor, id, ct);
        return NoContent();
    }

    [HttpGet("{id:int}/tenant")]
    public async Task<ApiResponse<ElectronicRentalRepository.TenantProfile?>> Tenant(int id, CancellationToken ct) =>
        ApiResponse<ElectronicRentalRepository.TenantProfile?>.Ok(await rentals.TenantAsync(Actor, id, ct));

    [HttpPost("{id:int}/tenant")]
    public async Task<IActionResult> SaveTenant(int id, ElectronicRentalRepository.TenantInput input, CancellationToken ct)
    {
        await rentals.SaveTenantAsync(Actor, id, input, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/tenant/review")]
    public async Task<IActionResult> ReviewTenant(int id, ElectronicRentalRepository.TenantReview input, CancellationToken ct)
    {
        await rentals.ReviewTenantAsync(Actor, id, input, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/revoke")]
    public async Task<IActionResult> Revoke(int id, ElectronicRentalRepository.DocumentRevocation input, CancellationToken ct)
    {
        await rentals.RevokeAsync(Actor, id, input, ct);
        return NoContent();
    }

    [HttpGet("{id:int}/document-history")]
    public async Task<ApiResponse<ElectronicRentalRepository.DocumentHistory[]>> DocumentHistory(int id, CancellationToken ct) =>
        ApiResponse<ElectronicRentalRepository.DocumentHistory[]>.Ok(await rentals.DocumentHistoryAsync(Actor, id, ct));

    [HttpPost("{id:int}/confirm")]
    public async Task<IActionResult> Confirm(int id, ElectronicRentalRepository.Confirmation input, CancellationToken ct)
    {
        await rentals.ConfirmAsync(Actor, id, input, ct);
        return NoContent();
    }

    [HttpGet("{id:int}/documents/{version:int}")]
    public async Task<IActionResult> Document(int id, int version, bool confirmation, bool download, CancellationToken ct)
    {
        var pdf = await rentals.DocumentAsync(Actor, id, version, confirmation, ct);
        return download ? File(pdf, "application/pdf", $"hop-dong-{id}-v{version}.pdf") : File(pdf, "application/pdf");
    }

    [HttpGet("{id:int}/payments")]
    public async Task<IActionResult> Payments(int id, CancellationToken ct) =>
        Ok(ApiResponse<object>.Ok(await rentals.PaymentsAsync(Actor, id, ct)));

    [HttpPost("{id:int}/checkout")]
    public async Task<IActionResult> Checkout(int id, CancellationToken ct) =>
        Ok(ApiResponse<object>.Ok(await rentals.CheckoutAsync(Actor, id, payOs, ct)));

    [HttpPost("{id:int}/payments/{orderCode:long}/reconcile")]
    public async Task<IActionResult> Reconcile(int id, long orderCode, CancellationToken ct) =>
        Ok(ApiResponse<object>.Ok(await rentals.ReconcileAsync(Actor, id, orderCode, payOs, ct)));

    [HttpPost("{id:int}/cancel")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<IActionResult> Cancel(int id, ElectronicRentalRepository.CancelInput input, CancellationToken ct) =>
        Ok(ApiResponse<object>.Ok(await rentals.CancelAsync(Actor, id, input, payOs, ct)));

    [HttpPost("{id:int}/activate")]
    public async Task<IActionResult> Activate(int id, CancellationToken ct)
    {
        await rentals.RetryActivationAsync(Actor, id, ct);
        return NoContent();
    }

    [HttpGet("{id:int}/activation-document")]
    public async Task<IActionResult> ActivationDocument(int id, CancellationToken ct) =>
        File(await rentals.ActivationDocumentAsync(Actor, id, ct), "application/pdf");
}
