using Passage.Routing.Contracts;

namespace Passage.Routing;

// Calculates maritime routes through ordered stops.
public interface IMaritimeRouteService
{
    /// <summary>Returns one water leg per adjacent stop pair. Preserve exact stops and
    /// treat each leg's ValidationUncertain flag independently. Throws on an unavailable leg.</summary>
    CalculatedRoute CalculateRoute(IReadOnlyList<RouteStop> stops, CancellationToken cancellationToken = default);

    /// <summary>Performs CPU work synchronously and returns a completed task.
    /// Validation, cancellation and route failures may be thrown before the task is returned.
    /// A directory reference at either end identifies a selected port. Omit reference links
    /// when measuring the water line. Check ValidationUncertain before relying on a result.</summary>
    Task<MaritimeRouteResult> GetRouteAsync(IReadOnlyList<GeoPoint> stops, CancellationToken cancellationToken);
}
