using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/mf01/schedules")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Authorize(Policy = AccessPolicies.OperationalUser)]
public sealed class Mf01SchedulesController(ICurrentUser current, ConsultationRepository consultations,
    IInstallationJobRepository installations, RentalRetrievalRepository retrievals,
    Mf01ScheduleRepository schedules) : ControllerBase
{
    private int Actor => current.UserId ?? throw new AuthException("Vui lòng đăng nhập.");

    [HttpGet]
    public async Task<ApiResponse<object>> List(CancellationToken ct, string? condition = null, bool? needsAction = null,
        int page = 1, int pageSize = 25, string? kind = null, int? id = null) =>
        ApiResponse<object>.Ok(await schedules.ListAsync(Actor, condition, needsAction, page, pageSize, kind, id, ct));

    [HttpGet("{kind}/{id:int}")]
    public async Task<ApiResponse<Mf01ScheduleView>> Detail(string kind, int id, CancellationToken ct)
    {
        var rows = await schedules.ForResourcesAsync(Actor, kind, [id], ct, embedded: false);
        return ApiResponse<Mf01ScheduleView>.Ok(rows.GetValueOrDefault(id)
            ?? throw new NotFoundException("Không tìm thấy lịch trong phạm vi truy cập."));
    }

    [HttpGet("{kind}/{id:int}/history")]
    public async Task<ApiResponse<object>> History(string kind, int id, long? before, CancellationToken ct) =>
        ApiResponse<object>.Ok(await schedules.HistoryAsync(Actor, kind, id, before, ct));

    [HttpPost("{kind}/{id:int}/request")]
    public async Task<IActionResult> RequestContact(string kind, int id, Mf01ScheduleRepository.ContactRequest input, CancellationToken ct)
    {
        await schedules.RequestAsync(Actor, kind, id, input, ct);
        return NoContent();
    }

    [HttpPost("survey/{id:int}/{operation:regex(^(preview|confirm)$)}")]
    [Authorize(Policy = AccessPolicies.ProcessConsultations)]
    public async Task<ApiResponse<Mf01SchedulePlan?>> Survey(string operation, int id, Mf01ScheduleChange change, CancellationToken ct) =>
        ApiResponse<Mf01SchedulePlan?>.Ok(await consultations.ChangeSurveyTimeAsync(id, Actor, change, operation.Equals("preview", StringComparison.OrdinalIgnoreCase), ct));

    [HttpPost("installation/{id:int}/{operation:regex(^(preview|confirm)$)}")]
    public async Task<ApiResponse<Mf01SchedulePlan?>> Installation(string operation, int id, Mf01ScheduleChange change, CancellationToken ct) =>
        ApiResponse<Mf01SchedulePlan?>.Ok(await installations.ChangeTimeAsync(id, Actor, change,
            operation.Equals("preview", StringComparison.OrdinalIgnoreCase), ct));

    [HttpPost("retrieval/{id:int}/{operation:regex(^(preview|confirm)$)}")]
    public async Task<ApiResponse<Mf01SchedulePlan?>> Retrieval(string operation, int id, Mf01ScheduleChange change, CancellationToken ct) =>
        ApiResponse<Mf01SchedulePlan?>.Ok(await retrievals.ChangeTimeAsync(id, Actor, change,
            operation.Equals("preview", StringComparison.OrdinalIgnoreCase), ct));

    [HttpPost("retrieval/{id:int}/reassign")]
    public async Task<IActionResult> Reassign(int id, RentalRetrievalRepository.Replacement input, CancellationToken ct)
    {
        await retrievals.ReassignAsync(id, Actor, input, ct);
        return NoContent();
    }
}
