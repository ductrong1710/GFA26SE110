using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Missions;
using FarmMonitoring.Application.Features.Installations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/rental-retrievals")]
[Authorize(Policy = AccessPolicies.OperationalUser)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RentalRetrievalsController(RentalRetrievalRepository retrievals, MissionService missions,
    MissionLaunchService launch, ICurrentUser current, Mf01ScheduleRepository schedules) : ControllerBase
{
    private int Actor => current.UserId ?? throw new AuthException("Vui lòng đăng nhập.");

    [HttpGet]
    public async Task<ApiResponse<RentalRetrievalRepository.Dashboard>> List(CancellationToken ct)
    {
        var page = await retrievals.ListAsync(Actor, ct);
        var views = await schedules.ForResourcesAsync(Actor, "retrieval", page.Trips.Select(x => x.Id).ToArray(), ct);
        return ApiResponse<RentalRetrievalRepository.Dashboard>.Ok(page with
        {
            Trips = page.Trips.Select(x => x with { Schedule = views.GetValueOrDefault(x.Id) }).ToArray()
        });
    }

    [HttpGet("rentals/{rental:int}")]
    public async Task<ApiResponse<RentalRetrievalRepository.ScopeView>> Preview(int rental, CancellationToken ct) =>
        ApiResponse<RentalRetrievalRepository.ScopeView>.Ok(await retrievals.PreviewAsync(rental, Actor, ct));

    [HttpGet("{id:int}")]
    public async Task<ApiResponse<RentalRetrievalRepository.Detail>> Get(int id, CancellationToken ct)
    {
        var row = await retrievals.GetAsync(id, Actor, ct);
        var schedule = (await schedules.ForResourcesAsync(Actor, "retrieval", [id], ct)).GetValueOrDefault(id);
        return ApiResponse<RentalRetrievalRepository.Detail>.Ok(row with
        {
            Schedule = schedule,
            Actions = schedule is { CanDepart: false } ? row.Actions.Where(x => x != "depart").ToArray() : row.Actions
        });
    }

    [HttpPost("rentals/{rental:int}")]
    public async Task<ApiResponse<int>> Schedule(int rental, RentalRetrievalRepository.ScheduleInput input, CancellationToken ct) =>
        ApiResponse<int>.Ok(await retrievals.ScheduleAsync(rental, null, Actor, input, ct));

    [HttpPost("rentals/{rental:int}/plan")]
    public async Task<ApiResponse<RentalRetrievalRepository.SchedulePreview>> Plan(int rental, InstallationTripRequest input, int? work, CancellationToken ct) =>
        ApiResponse<RentalRetrievalRepository.SchedulePreview>.Ok(await retrievals.PreviewScheduleAsync(rental, work, Actor, input, ct));

    [HttpPut("rentals/{rental:int}/{id:int}/schedule")]
    public async Task<ApiResponse<int>> Reschedule(int rental, int id, RentalRetrievalRepository.ScheduleInput input, CancellationToken ct) =>
        ApiResponse<int>.Ok(await retrievals.ScheduleAsync(rental, id, Actor, input, ct));

    [HttpPost("{id:int}/flight-revisit")]
    public async Task<IActionResult> Revisit(int id, RentalRetrievalRepository.RevisitInput input, CancellationToken ct)
    {
        await retrievals.ScheduleFlightRevisitAsync(id, Actor, input, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/actions/{operation}")]
    public async Task<IActionResult> Transition(int id, string operation, RentalRetrievalRepository.ActionInput input, CancellationToken ct)
    {
        await retrievals.TransitionAsync(id, Actor, operation, input, ct);
        return NoContent();
    }

    [HttpPut("{id:int}/items/{item:int}/outcome")]
    public async Task<IActionResult> Outcome(int id, int item, RentalRetrievalRepository.OutcomeInput input, CancellationToken ct)
    {
        await retrievals.RecordOutcomeAsync(id, item, Actor, input, ct);
        return NoContent();
    }

    [HttpGet("{id:int}/items/{item:int}/image")]
    public async Task<IActionResult> Image(int id, int item, CancellationToken ct)
    {
        var image = await retrievals.ImageAsync(id, item, Actor, ct);
        return image is { } data ? File(data.Content, data.Type) : NotFound();
    }

    [HttpPost("{id:int}/items/{item:int}/receive")]
    public async Task<IActionResult> Receive(int id, int item, RentalRetrievalRepository.ActionInput input, CancellationToken ct)
    {
        await retrievals.ReceiveAsync(id, item, Actor, input, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/items/{item:int}/approve-redeployment")]
    public async Task<IActionResult> ApproveRedeployment(int id, int item, RentalRetrievalRepository.ActionInput input, CancellationToken ct)
    {
        await retrievals.ApproveRedeploymentAsync(id, item, Actor, input, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/items/{item:int}/inspect")]
    public async Task<IActionResult> Inspect(int id, int item, RentalRetrievalRepository.InspectionInput input, CancellationToken ct)
    {
        await retrievals.InspectAsync(id, item, Actor, input, ct);
        return NoContent();
    }

    [HttpGet("{id:int}/flight-equipment/{zone:int}")]
    public async Task<ApiResponse<RentalRetrievalRepository.FlightEquipment[]>> FlightEquipment(int id, int zone, CancellationToken ct) =>
        ApiResponse<RentalRetrievalRepository.FlightEquipment[]>.Ok(await retrievals.FlightEquipmentAsync(id, zone, Actor, ct));

    [HttpPost("{id:int}/flights")]
    public async Task<ApiResponse<int>> CreateFlight(int id, MissionRequest input, CancellationToken ct) =>
        ApiResponse<int>.Ok(await missions.CreateRetrievalAsync(id, input, Actor,
            token => retrievals.AuthorizeFlightPlanAsync(id, Actor, input, token), ct));

    [HttpPost("{id:int}/flights/{mission:int}/cancel")]
    public async Task<IActionResult> CancelFlight(int id, int mission, RentalRetrievalRepository.ActionInput input, CancellationToken ct)
    {
        await missions.CancelRetrievalAsync(mission, id, Actor, input.Note, ct);
        return NoContent();
    }

    [HttpGet("{id:int}/flights/{mission:int}/launch")]
    public async Task<ApiResponse<MissionLaunchResponse>> Launch(int id, int mission, CancellationToken ct) =>
        ApiResponse<MissionLaunchResponse>.Ok(await launch.GetRetrievalAsync(mission, id, Actor, ct));

    [HttpPost("{id:int}/flights/{mission:int}/launch")]
    public async Task<ApiResponse<MissionLaunchResponse>> ApproveLaunch(int id, int mission, ApproveMissionLaunchRequest input, CancellationToken ct) =>
        ApiResponse<MissionLaunchResponse>.Ok(await launch.ApproveRetrievalAsync(mission, id, input, Actor, ct));
}
