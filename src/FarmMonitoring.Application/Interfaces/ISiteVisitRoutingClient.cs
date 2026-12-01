using FarmMonitoring.Application.Features.Consultations;

namespace FarmMonitoring.Application.Interfaces;

public sealed record SiteVisitWaypoint(SiteVisitCoordinates Location, decimal SnapDistanceMeters);
public sealed record SiteVisitRoute(decimal DistanceMeters, decimal DurationSeconds,
    decimal[][]? Geometry = null, SiteVisitWaypoint[]? Waypoints = null);

public interface ISiteVisitRoutingClient
{
    Task<SiteVisitRoute> FindAsync(SiteVisitCoordinates origin, SiteVisitCoordinates destination, CancellationToken ct);
}
