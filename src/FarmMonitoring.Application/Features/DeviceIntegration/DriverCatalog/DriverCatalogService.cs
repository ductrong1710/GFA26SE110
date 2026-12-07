using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FluentValidation;
using FluentValidation.Results;

namespace FarmMonitoring.Application.Features.DeviceIntegration.DriverCatalog;

public sealed class DriverCatalogService(IDriverCatalogRepository repository, ICurrentUser user, TimeProvider clock)
{
    public Task<DriverManifestResponse> PublishAsync(PublishDriverManifestRequest request, CancellationToken ct) =>
        repository.PublishAsync(DriverManifestRules.Parse(request.Manifest), DriverManifestRules.Text(request.Source, 256),
            user.UserId ?? throw new AuthException("Authentication required."), clock.GetUtcNow(), ct);

    public Task<GatewayDriverReportResponse> ReportAsync(int gatewayId, int authenticatedGatewayId, ReportDriverManifestRequest request, CancellationToken ct)
    {
        if (gatewayId != authenticatedGatewayId) throw new AccessDeniedException("Gateway identity does not match the route.");
        if (request.SourceGatewayId <= 0) throw new ValidationException([new ValidationFailure("sourceGatewayId", "A source gateway is required.")]);
        return repository.ReportAsync(gatewayId, request.SourceGatewayId, DriverManifestRules.Parse(request.Manifest), clock.GetUtcNow(), ct);
    }
    public Task<SensorDriverResponse> SetStatusAsync(string code, DriverStatusRequest request, CancellationToken ct)
    {
        DriverManifestRules.Code(code); DriverManifestRules.Code(request.BoardType); DriverManifestRules.Version(request.FirmwareVersion);
        DriverManifestRules.Text(request.Reason, 500);
        if (request.ExpectedRevision < 1 || request.Status is not ("ACTIVE" or "DEPRECATED"))
            throw new ValidationException([new ValidationFailure("status", "Use ACTIVE or DEPRECATED and a positive expectedRevision.")]);
        return repository.SetStatusAsync(code, request, user.UserId ?? throw new AuthException("Authentication required."), clock.GetUtcNow(), ct);
    }
    public async Task<PagedResult<SensorDriverResponse>> ListAsync(PageQuery page, string? code, CancellationToken ct)
    {
        await new PageQueryValidator().ValidateAndThrowAsync(page, ct);
        if (code is not null) DriverManifestRules.Code(code);
        var result = await repository.ListAsync(page, code, ct);
        if (code is not null && result.TotalItems == 0) throw new NotFoundException("Published driver not found.");
        return result;
    }
    public async Task<PagedResult<GatewayDriverReportResponse>> ReportsAsync(PageQuery page, CancellationToken ct)
    {
        await new PageQueryValidator().ValidateAndThrowAsync(page, ct); return await repository.ReportsAsync(page, ct);
    }
    public async Task<PagedResult<DriverCatalogAuditResponse>> AuditAsync(PageQuery page, CancellationToken ct)
    {
        await new PageQueryValidator().ValidateAndThrowAsync(page, ct); return await repository.AuditAsync(page, ct);
    }
}
