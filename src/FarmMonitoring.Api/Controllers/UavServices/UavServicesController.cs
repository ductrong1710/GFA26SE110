using System.Security.Cryptography;
using System.Text.Json;
using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.UavServices;
using FarmMonitoring.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/uav-services")]
[Authorize(Policy = AccessPolicies.OperationalUser)]
[ResponseCache(NoStore = true,Location = ResponseCacheLocation.None)]
public sealed class UavServicesController(UavServiceService service,IDataProtectionProvider protection,ICurrentUser current,TimeProvider clock) : ControllerBase
{
    [HttpGet] public async Task<IActionResult> List([FromQuery] PageQuery query,CancellationToken ct) => Ok(ApiPageResponse<UavServiceSummary>.From(await service.ListAsync(query,ct)));
    [HttpGet("operators")] public async Task<IActionResult> Operators(CancellationToken ct) => Ok(ApiResponse<UavOperator[]>.Ok(await service.OperatorsAsync(ct)));
    [HttpGet("{id:int}")] public async Task<IActionResult> Get(int id,CancellationToken ct) => Ok(ApiResponse<UavServiceDetail>.Ok(await service.GetAsync(id,ct)));
    [HttpPost] public async Task<IActionResult> Create(UavServiceCreate request,CancellationToken ct)
    {
        var result = await service.CreateAsync(request,ct); return CreatedAtAction(nameof(Get),new { id = result.Id },ApiResponse<UavServiceDetail>.Ok(result));
    }
    [HttpPost("{id:int}/quotes")] public async Task<IActionResult> Quote(int id,UavQuoteRequest request,CancellationToken ct) => Ok(ApiResponse<UavServiceDetail>.Ok(await service.QuoteAsync(id,request,ct)));
    [HttpPost("{id:int}/accept-quote")] public async Task<IActionResult> AcceptQuote(int id,UavQuoteAcceptance request,CancellationToken ct) => Ok(ApiResponse<UavServiceDetail>.Ok(await service.AcceptQuoteAsync(id,request,ct)));
    [HttpPost("{id:int}/payments/confirm")] public async Task<IActionResult> Payment(int id,UavPaymentRequest request,CancellationToken ct) => Ok(ApiResponse<UavServiceDetail>.Ok(await service.ConfirmPaymentAsync(id,request,ct)));
    [HttpPost("{id:int}/schedule")] public async Task<IActionResult> Schedule(int id,UavScheduleRequest request,CancellationToken ct) => Ok(ApiResponse<UavServiceDetail>.Ok(await service.ScheduleAsync(id,request,ct)));
    [HttpPost("{id:int}/flight")] public async Task<IActionResult> Flight(int id,UavFlightRequest request,CancellationToken ct) => Ok(ApiResponse<UavServiceDetail>.Ok(await service.FlightAsync(id,request,ct)));
    [HttpPost("{id:int}/acceptance")] public async Task<IActionResult> Acceptance(int id,UavAcceptanceRequest request,CancellationToken ct) => Ok(ApiResponse<UavServiceDetail>.Ok(await service.AcceptAsync(id,request,ct)));
    [HttpPost("{id:int}/videos")]
    [RequestSizeLimit(106_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 105_000_000)]
    public async Task<IActionResult> Upload(int id,[FromForm] UavVideoUpload request,CancellationToken ct)
    {
        if (request.File == null) throw new FluentValidation.ValidationException("Vui lòng chọn tệp MP4.");
        await using var input = request.File.OpenReadStream();
        return Ok(ApiResponse<UavServiceDetail>.Ok(await service.UploadAsync(id,request.ExpectedRevision,request.File.FileName,input,request.File.Length,ct)));
    }
    [HttpPost("{id:int}/videos/{videoId:int}/playback-token")]
    public async Task<IActionResult> Playback(int id,int videoId,CancellationToken ct)
    {
        var actor = current.UserId ?? throw new AuthException("Vui lòng đăng nhập.");
        await using var video = await service.OpenVideoAsync(actor,id,videoId,ct);
        var expires = clock.GetUtcNow().AddMinutes(5);
        var token = protection.CreateProtector("MF02.VideoPlayback.v1").Protect(JsonSerializer.Serialize(new PlaybackGrant(actor,id,videoId,expires)));
        return Ok(ApiResponse<UavPlayback>.Ok(new($"/api/uav-services/{id}/videos/{videoId}/content?token={Uri.EscapeDataString(token)}",expires)));
    }
    [AllowAnonymous]
    [HttpGet("{id:int}/videos/{videoId:int}/content")]
    public async Task<IActionResult> Content(int id,int videoId,[FromQuery] string token,CancellationToken ct)
    {
        PlaybackGrant? grant;
        try { grant = JsonSerializer.Deserialize<PlaybackGrant>(protection.CreateProtector("MF02.VideoPlayback.v1").Unprotect(token)); }
        catch (Exception e) when (e is CryptographicException or JsonException or ArgumentException) { throw new AccessDeniedException("Liên kết video không hợp lệ."); }
        if (grant == null || grant.Id != id || grant.VideoId != videoId || grant.ExpiresAt <= clock.GetUtcNow()) throw new AccessDeniedException("Liên kết video đã hết hạn hoặc không hợp lệ.");
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        return File(await service.OpenVideoAsync(grant.Actor,id,videoId,ct),"video/mp4",enableRangeProcessing:true);
    }
    private sealed record PlaybackGrant(int Actor,int Id,int VideoId,DateTimeOffset ExpiresAt);
}
public sealed class UavVideoUpload
{
    public int ExpectedRevision { get; set; }
    public IFormFile? File { get; set; }
}
