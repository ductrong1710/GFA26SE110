using System.ComponentModel.DataAnnotations;
using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/consultation-location")]
[Authorize(Policy = AccessPolicies.ProcessConsultations)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ConsultationLocationController(
    ISiteVisitMapResolver maps, IReverseGeocoder geocoder, IConsultationAddressSearch addressSearch) : ControllerBase
{
    [HttpGet("search")]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(StatusCodes.Status504GatewayTimeout)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ConsultationAddressMatch>>>> Search(
        [FromQuery, Required, StringLength(200, MinimumLength = 3)] string q, CancellationToken ct)
    {
        q = q.Trim();
        if (q.Length < 3) return BadRequest();
        try
        {
            return ApiResponse<IReadOnlyList<ConsultationAddressMatch>>.Ok(await addressSearch.SearchAsync(q, ct));
        }
        catch (AddressSearchException exception)
        {
            return StatusCode(exception.Failure switch
            {
                AddressSearchFailure.Busy => StatusCodes.Status429TooManyRequests,
                AddressSearchFailure.Timeout => StatusCodes.Status504GatewayTimeout,
                AddressSearchFailure.Unavailable => StatusCodes.Status503ServiceUnavailable,
                _ => StatusCodes.Status502BadGateway
            });
        }
    }

    [HttpPost("reverse")]
    public async Task<ActionResult<ApiResponse<ConsultationAddress>>> Reverse(ReverseLocationRequest selection, CancellationToken ct)
    {
        var point = new SiteVisitCoordinates(selection.Latitude, selection.Longitude);
        if (!point.IsValid) return BadRequest();
        return ApiResponse<ConsultationAddress>.Ok(await geocoder.ResolveAsync(point, ct));
    }

    [HttpPost("google-maps")]
    [RequestSizeLimit(16384)]
    public async Task<ActionResult<ApiResponse<SiteVisitCoordinates>>> Resolve(GoogleMapsLocationRequest request, CancellationToken ct)
    {
        try
        {
            var result = await maps.ResolveAsync(request.Link, ct);
            return ApiResponse<SiteVisitCoordinates>.Ok(result.Destination!);
        }
        catch (SiteVisitMapLinkException exception)
        {
            var status = exception.Failure switch
            {
                MapLinkFailure.MissingPin => StatusCodes.Status422UnprocessableEntity,
                MapLinkFailure.Timeout => StatusCodes.Status504GatewayTimeout,
                MapLinkFailure.Connection => StatusCodes.Status502BadGateway,
                _ => StatusCodes.Status400BadRequest
            };
            return StatusCode(status);
        }
    }
}

public sealed record GoogleMapsLocationRequest([Required, MaxLength(2048)] string Link);
public sealed record ReverseLocationRequest(decimal Latitude, decimal Longitude);
