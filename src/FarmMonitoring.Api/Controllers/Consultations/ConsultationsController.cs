using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/consultations")]
[Authorize]
public sealed class ConsultationsController(ConsultationService service, Mf01ScheduleRepository schedules,
    ICurrentUser current) : ControllerBase
{
    private int Actor => current.UserId ?? throw new AuthException("Vui lòng đăng nhập.");

    [HttpPost]
    [AllowAnonymous]
    [RequestSizeLimit(32768)]
    public async Task<ActionResult<ApiResponse<ConsultationReceipt>>> Submit(SubmitConsultationRequest request, CancellationToken ct)
    {
        var receipt = await service.SubmitAsync(request, ct);
        return StatusCode(StatusCodes.Status201Created, ApiResponse<ConsultationReceipt>.Ok(receipt));
    }

    [HttpGet]
    [Authorize(Policy = AccessPolicies.ReadConsultations)]
    public async Task<ActionResult<ApiPageResponse<ConsultationSummary>>> List([FromQuery] ConsultationQuery query, CancellationToken ct)
    {
        var page = await service.ListAsync(query, ct);
        var views = await schedules.ForResourcesAsync(Actor, "survey", page.Items.Select(x => x.Id).ToArray(), ct);
        return Ok(ApiPageResponse<ConsultationSummary>.From(page with
        {
            Items = page.Items.Select(x => x with { Schedule = views.GetValueOrDefault(x.Id) }).ToArray()
        }));
    }

    [HttpPost("my/new-garden")]
    [RequestSizeLimit(32768)]
    public async Task<ActionResult<ApiResponse<ConsultationReceipt>>> SubmitNewGarden(SubmitNewGardenConsultationRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, ApiResponse<ConsultationReceipt>.Ok(await service.SubmitNewGardenAsync(request, ct)));

    [HttpGet("my/new-garden/contact")]
    public async Task<ActionResult<ApiResponse<OwnerConsultationContact>>> GetNewGardenContact(CancellationToken ct) =>
        Ok(ApiResponse<OwnerConsultationContact>.Ok(await service.GetNewGardenContactAsync(ct)));

    [HttpGet("my")]
    public async Task<ActionResult<ApiPageResponse<OwnerConsultation>>> ListOwn([FromQuery] PageQuery query, CancellationToken ct) =>
        Ok(ApiPageResponse<OwnerConsultation>.From(await service.ListOwnAsync(query, ct)));

    [HttpGet("my/{id:int}")]
    public async Task<ActionResult<ApiResponse<OwnerConsultation>>> GetOwn(int id, CancellationToken ct) =>
        Ok(ApiResponse<OwnerConsultation>.Ok(await service.GetOwnAsync(id, ct)));

    [HttpGet("{id:int}")]
    [Authorize(Policy = AccessPolicies.ReadConsultations)]
    public async Task<ActionResult<ApiResponse<ConsultationResponse>>> Get(int id, CancellationToken ct)
    {
        var row = await service.GetAsync(id, ct);
        var schedule = (await schedules.ForResourcesAsync(Actor, "survey", [id], ct)).GetValueOrDefault(id);
        return Ok(ApiResponse<ConsultationResponse>.Ok(row with { Schedule = schedule }));
    }

    [HttpGet("{id:int}/assignment-candidates")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ConsultationAssignmentCandidate>>>> AssignmentCandidates(int id, CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<ConsultationAssignmentCandidate>>.Ok(await service.AssignmentCandidatesAsync(id, ct)));

    [HttpPost("{id:int}/return-requests")]
    [Authorize(Policy = AccessPolicies.ProcessConsultations)]
    public async Task<ActionResult<ApiResponse<ConsultationResponse>>> RequestReturn(int id, ConsultationReturnRequest request, CancellationToken ct) =>
        Ok(ApiResponse<ConsultationResponse>.Ok(await service.RequestReturnAsync(id, request, ct)));

    [HttpPost("{id:int}/return-requests/review")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<ActionResult<ApiResponse<ConsultationResponse>>> ReviewReturn(int id, ConsultationReturnDecision request, CancellationToken ct) =>
        Ok(ApiResponse<ConsultationResponse>.Ok(await service.ReviewReturnAsync(id, request, ct)));

    [HttpPost("{id:int}/assign")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<ActionResult<ApiResponse<ConsultationResponse>>> Assign(int id, AssignConsultationRequest request, CancellationToken ct) =>
        Ok(ApiResponse<ConsultationResponse>.Ok(await service.AssignAsync(id, request, ct)));

    [HttpPost("{id:int}/assignment-response")]
    [Authorize(Policy = AccessPolicies.ProcessConsultations)]
    public async Task<IActionResult> RespondToAssignment(int id, RespondToConsultationAssignment request, CancellationToken ct)
    {
        await service.RespondToAssignmentAsync(id, request, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/follow-ups")]
    [Authorize(Policy = AccessPolicies.ProcessConsultations)]
    public async Task<ActionResult<ApiResponse<ConsultationResponse>>> FollowUp(int id, FollowUpRequest request, CancellationToken ct) =>
        Ok(ApiResponse<ConsultationResponse>.Ok(await service.FollowUpAsync(id, request, ct)));

    [HttpPost("{id:int}/surveys")]
    [Authorize(Policy = AccessPolicies.ProcessConsultations)]
    [RequestSizeLimit(20971520)]
    public async Task<ActionResult<ApiResponse<SurveyResponse>>> RecordSurvey(int id, SurveyRequest request, CancellationToken ct)
    {
        var survey = await service.RecordSurveyAsync(id, request, ct);
        return CreatedAtAction(nameof(Survey), new { id, surveyId = survey.Id }, ApiResponse<SurveyResponse>.Ok(survey));
    }

    [HttpGet("{id:int}/surveys")]
    [Authorize(Policy = AccessPolicies.OperationalUser)]
    public async Task<ActionResult<ApiPageResponse<SurveySummary>>> Surveys(int id, [FromQuery] PageQuery query, CancellationToken ct) =>
        Ok(ApiPageResponse<SurveySummary>.From(await service.ListSurveysAsync(id, query, ct)));

    [HttpGet("{id:int}/surveys/{surveyId:int}")]
    [Authorize(Policy = AccessPolicies.OperationalUser)]
    public async Task<ActionResult<ApiResponse<SurveyResponse>>> Survey(int id, int surveyId, CancellationToken ct) =>
        Ok(ApiResponse<SurveyResponse>.Ok(await service.GetSurveyAsync(id, surveyId, ct)));

    [HttpPut("{id:int}/customer-farm")]
    [Authorize(Policy = AccessPolicies.ManageUsers)]
    public async Task<ActionResult<ApiResponse<ConsultationResponse>>> BindCustomer(int id, CustomerFarmRequest request, CancellationToken ct) =>
        Ok(ApiResponse<ConsultationResponse>.Ok(await service.BindCustomerAsync(id, request, ct)));

    [HttpGet("/api/farms/{farmId:int}/survey-consultations")]
    [Authorize(Policy = AccessPolicies.ReadFarmData)]
    public async Task<ActionResult<ApiPageResponse<ConsultationSummary>>> FarmConsultations(int farmId, [FromQuery] PageQuery query, CancellationToken ct) =>
        Ok(ApiPageResponse<ConsultationSummary>.From(await service.FarmConsultationsAsync(farmId, query, ct)));
}
