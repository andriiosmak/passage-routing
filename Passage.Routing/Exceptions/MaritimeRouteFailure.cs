namespace Passage.Routing.Exceptions;


// Identifies expected failures without coupling the routing engine to HTTP or voyages.
public enum MaritimeRouteFailure
{
    InsufficientStops,
    CannotSnap,
    SameNetworkVertex,
    NoPath,
    EndpointOnLand,
    PointOnLand,
    ValidationUncertain,
    CalculationUnavailable
}
