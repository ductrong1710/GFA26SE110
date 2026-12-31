using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Features.Consultations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/consultations/{id:int}/site-visit")]
[Authorize]
public sealed class SiteVisitsController(SiteVisitService service, Mf01ScheduleRepository schedules,
    ICurrentUser current) : ControllerBase
{
    private int Actor => current.UserId ?? throw new AuthException("Vui lòng đăng nhập.");

    [HttpGet("/api/consultations/site-visit-calendar")]
    [Authorize(Policy = AccessPolicies.ProcessConsultations)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SiteVisitCalendarItem>>>> Calendar(int year, int month, CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<SiteVisitCalendarItem>>.Ok(await service.CalendarAsync(year, month, ct)));

    [HttpGet("/api/site-visit-offices")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SiteVisitOffice>>>> Offices(CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<SiteVisitOffice>>.Ok(await service.ListOfficesAsync(ct)));

    [HttpPost("/api/site-visit-offices")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<ActionResult<ApiResponse<SiteVisitOffice>>> CreateOffice(CreateSiteVisitOfficeRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, ApiResponse<SiteVisitOffice>.Ok(await service.AddOfficeAsync(request, ct)));

    [HttpPut("/api/site-visit-offices/{officeId:int}")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<ActionResult<ApiResponse<SiteVisitOffice>>> UpdateOffice(int officeId, CreateSiteVisitOfficeRequest request, CancellationToken ct) =>
        Ok(ApiResponse<SiteVisitOffice>.Ok(await service.SaveOfficeAsync(officeId, request, ct)));

    [HttpPut("/api/consultations/{id:int}/channel")]
    [Authorize(Policy = AccessPolicies.ProcessConsultations)]
    public async Task<ActionResult<ApiResponse<SiteVisitState>>> Channel(int id, SiteVisitChannelRequest request, CancellationToken ct) =>
        Ok(ApiResponse<SiteVisitState>.Ok(await service.ChannelAsync(id, request, ct)));

    [HttpPost("fee-preview")]
    [Authorize(Policy = AccessPolicies.ReadConsultations)]
    public async Task<ActionResult<ApiResponse<SiteVisitFeePreview>>> Preview(int id, SiteVisitPreviewRequest request, CancellationToken ct) =>
        Ok(ApiResponse<SiteVisitFeePreview>.Ok(await service.PreviewAsync(id, request, ct)));

    [HttpGet]
    [Authorize(Policy = AccessPolicies.ReadConsultations)]
    public async Task<ActionResult<ApiResponse<SiteVisitState>>> Get(int id, CancellationToken ct)
    {
        var row = await service.GetAsync(id, ct);
        var schedule = (await schedules.ForResourcesAsync(Actor, "survey", [id], ct)).GetValueOrDefault(id);
        if (schedule is { CanDepart: false } && row.Current is { CanDepart: true } snapshot)
            row = row with { Current = snapshot with { CanDepart = false, CanDepartReason = "Lịch công tác đang bị khóa. Kiểm tra cảnh báo lịch." } };
        return Ok(ApiResponse<SiteVisitState>.Ok(row with { Schedule = schedule }));
    }

    [HttpPost("proposals")]
    [Authorize(Policy = AccessPolicies.ProcessConsultations)]
    public async Task<ActionResult<ApiResponse<SiteVisitState>>> Propose(int id, SiteVisitProposeRequest request, CancellationToken ct) =>
        Ok(ApiResponse<SiteVisitState>.Ok(await service.ProposeAsync(id, request, ct)));

    [HttpPost("review")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<ActionResult<ApiResponse<SiteVisitState>>> Review(int id, SiteVisitReviewRequest request, CancellationToken ct) =>
        Ok(ApiResponse<SiteVisitState>.Ok(await service.ReviewAsync(id, request,
            HttpContext.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1", ct)));

    [HttpPost("payments/confirm")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    [RequestSizeLimit(16000000)]
    public async Task<ActionResult<ApiResponse<SiteVisitState>>> Confirm(int id, SiteVisitConfirmRequest request, CancellationToken ct) =>
        Ok(ApiResponse<SiteVisitState>.Ok(await service.ConfirmAsync(id, request, ct)));

    [HttpPost("complete")]
    [Authorize(Policy = AccessPolicies.ProcessConsultations)]
    public async Task<ActionResult<ApiResponse<SiteVisitState>>> Complete(int id, SiteVisitCompleteRequest request, CancellationToken ct) =>
        Ok(ApiResponse<SiteVisitState>.Ok(await service.CompleteAsync(id, request, ct)));

    [HttpPost("depart")]
    [Authorize(Policy = AccessPolicies.ProcessConsultations)]
    public async Task<ActionResult<ApiResponse<SiteVisitState>>> Depart(int id, SiteVisitDepartRequest request, CancellationToken ct) =>
        Ok(ApiResponse<SiteVisitState>.Ok(await service.DepartAsync(id, request, ct)));

    [HttpPost("arrive")]
    [Authorize(Policy = AccessPolicies.ProcessConsultations)]
    [RequestSizeLimit(16000000)]
    public async Task<ActionResult<ApiResponse<SiteVisitState>>> Arrive(int id, SiteVisitArriveRequest request, CancellationToken ct) =>
        Ok(ApiResponse<SiteVisitState>.Ok(await service.ArriveAsync(id, request, ct)));

    [HttpPost("start-survey")]
    [Authorize(Policy = AccessPolicies.ProcessConsultations)]
    public async Task<ActionResult<ApiResponse<SiteVisitState>>> StartSurvey(int id, SiteVisitStartSurveyRequest request, CancellationToken ct) =>
        Ok(ApiResponse<SiteVisitState>.Ok(await service.StartSurveyAsync(id, request, ct)));

    [HttpPost("start-return")]
    [Authorize(Policy = AccessPolicies.ProcessConsultations)]
    public async Task<ActionResult<ApiResponse<SiteVisitState>>> StartReturn(int id, SiteVisitCompleteRequest request, CancellationToken ct) =>
        Ok(ApiResponse<SiteVisitState>.Ok(await service.ReturnAsync(id, request, false, ct)));

    [HttpPost("finish-return")]
    [Authorize(Policy = AccessPolicies.ProcessConsultations)]
    public async Task<ActionResult<ApiResponse<SiteVisitState>>> FinishReturn(int id, SiteVisitCompleteRequest request, CancellationToken ct) =>
        Ok(ApiResponse<SiteVisitState>.Ok(await service.ReturnAsync(id, request, true, ct)));

    [HttpPost("schedule")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<ActionResult<ApiResponse<SiteVisitState>>> Schedule(int id, SiteVisitScheduleRequest request, CancellationToken ct) =>
        Ok(ApiResponse<SiteVisitState>.Ok(await service.ScheduleAsync(id, request, ct)));
}
