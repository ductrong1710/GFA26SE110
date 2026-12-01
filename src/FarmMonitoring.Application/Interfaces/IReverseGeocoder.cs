using FarmMonitoring.Application.Features.Consultations;

namespace FarmMonitoring.Application.Interfaces;

public interface IReverseGeocoder
{
    Task<ConsultationAddress> ResolveAsync(SiteVisitCoordinates point, CancellationToken ct);
}

public sealed record ConsultationAddress(string? Address = null, string? ApproximateAddress = null);
