using FarmMonitoring.Application.Features.Consultations;

namespace FarmMonitoring.Application.Interfaces;

public interface ISiteVisitMapResolver
{
    Task<SiteVisitMapReference> ResolveAsync(string? text, CancellationToken ct);
}
