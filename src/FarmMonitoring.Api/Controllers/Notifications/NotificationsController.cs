using System.Globalization;
using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Features.Alerts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/notifications")]
[Authorize(Policy = AccessPolicies.OperationalUser)]
[Produces("application/json")]
[ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
public sealed class NotificationsController(AlertService alerts) : ControllerBase
{
    private int Actor => int.Parse(User.FindFirst("sub")!.Value, CultureInfo.InvariantCulture);
    [HttpGet]
    public async Task<ActionResult<ApiPageResponse<NotificationResponse>>> List([FromQuery] NotificationQuery query,
        [FromQuery] bool feed, [FromQuery] NotificationFeedQuery feedQuery, CancellationToken ct)
    {
        if (feed) return Ok(ApiResponse<NotificationFeed>.Ok(await alerts.NotificationFeedAsync(Actor, feedQuery, ct)));
        return Ok(ApiPageResponse<NotificationResponse>.From(await alerts.NotificationsAsync(Actor, query, ct)));
    }

    [HttpPatch("read")]
    public async Task<ActionResult<ApiResponse<int>>> ReadAll(CancellationToken ct) =>
        Ok(ApiResponse<int>.Ok(await alerts.ReadAllNotificationsAsync(Actor, ct)));
    [HttpPatch("{id:int}/read")]
    public async Task<ActionResult<ApiResponse<NotificationResponse>>> Read(int id, CancellationToken ct) =>
        Ok(ApiResponse<NotificationResponse>.Ok(await alerts.ReadAsync(Actor, id, true, ct)));

    [HttpPatch("{id:int}/unread")]
    public async Task<ActionResult<ApiResponse<NotificationResponse>>> Unread(int id, CancellationToken ct) =>
        Ok(ApiResponse<NotificationResponse>.Ok(await alerts.ReadAsync(Actor, id, false, ct)));
}
