using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.PublicInformation;
using FarmMonitoring.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[AllowAnonymous]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PublicContentController(PublicContentService service) : ControllerBase
{
    public sealed record DeviceDetail(int Id, string Title, string Body, string? ImageUrl, string[] Measurements,
        decimal? EstimatedMonthlyRentVnd, int? AvailableQuantity, string? SupplyStatus, string? TechnicalSpecifications);

    [HttpGet("/api/public-devices")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PublicEntry>>>> Devices(CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<PublicEntry>>.Ok(await service.PublishedAsync(PublicContentKind.DEVICE, ct)));

    [HttpGet("/api/public-devices/{id:int}")]
    public async Task<ActionResult<ApiResponse<DeviceDetail>>> Device(int id, CancellationToken ct)
    {
        var entry = await service.PublishedDeviceAsync(id, ct);
        if (entry is null) return NotFound();

        string[] measurements;
        try { measurements = JsonSerializer.Deserialize<string[]>(entry.MeasurementsJson ?? "[]") ?? []; }
        catch (JsonException) { measurements = []; }

        return Ok(ApiResponse<DeviceDetail>.Ok(new(entry.Id, entry.Title, entry.Body,
            entry.HasImage ? $"/api/public-devices/{id}/image" : null, measurements,
            entry.AllowRental ? entry.EstimatedMonthlyRentVnd : null, entry.AvailableQuantity, entry.SupplyStatus, entry.TechnicalSpecifications)));
    }

    [HttpGet("/api/public-contacts")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PublicEntry>>>> Contacts(CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<PublicEntry>>.Ok(await service.PublishedAsync(PublicContentKind.CONTACT, ct)));

    [HttpGet("/api/public-components")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PublicEntry>>>> Components(CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<PublicEntry>>.Ok(await service.PublishedAsync(PublicContentKind.COMPONENT, ct)));

    [HttpGet("/api/public-devices/{id:int}/image")]
    public async Task<IActionResult> Image(int id, CancellationToken ct)
    {
        var image = await service.ImageAsync(id, ct);
        return File(image.Content, image.ContentType);
    }
}
