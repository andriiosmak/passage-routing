using Passage.Routing.Contracts;

namespace Passage.Routing;

// Calculates maritime routes through ordered stops.
public interface IMaritimeRouteService
{
    CalculatedRoute CalculateRoute(IReadOnlyList<RouteStop> stops, CancellationToken cancellationToken = default);

    Task<MaritimeRouteResult> GetRouteAsync(IReadOnlyList<GeoPoint> stops, CancellationToken cancellationToken);
}
